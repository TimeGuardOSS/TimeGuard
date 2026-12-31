using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Core;
using TimeGuard.Service.Configuration;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Configuration;

public sealed class SettingsServiceTests
{
    private sealed class RecordingSubscriber : ISettingsSubscriber
    {
        public List<TimeGuardSettings> Received { get; } = [];

        public bool ThrowOnChange { get; set; }

        public void OnSettingsChanged(TimeGuardSettings settings)
        {
            Received.Add(settings);
            if (ThrowOnChange)
            {
                throw new InvalidOperationException("subscriber failure");
            }
        }
    }

    private sealed class ThrowingSettingsStore : ISettingsStore
    {
        public string FilePath => "memory-settings.json";

        public StorageLoadResult<TimeGuardSettings> LoadOrCreate() =>
            throw new NotSupportedException();

        public void Save(TimeGuardSettings settings) =>
            throw new IOException("disk failure");
    }

    private static SettingsService CreateService(
        out RecordingSubscriber subscriber,
        ISettingsStore? store = null,
        params ISettingsSubscriber[] extraSubscribers)
    {
        subscriber = new RecordingSubscriber();
        var subscribers = new List<ISettingsSubscriber> { subscriber };
        subscribers.AddRange(extraSubscribers);
        return new SettingsService(
            store ?? new InMemorySettingsStore(),
            subscribers,
            NullLogger<SettingsService>.Instance);
    }

    private sealed class InMemorySettingsStore : ISettingsStore
    {
        public string? SavedJson { get; private set; }

        public string FilePath => "memory-settings.json";

        public StorageLoadResult<TimeGuardSettings> LoadOrCreate() =>
            throw new NotSupportedException();

        public void Save(TimeGuardSettings settings)
        {
            SavedJson = TimeGuardJson.SerializeSettings(settings);
        }
    }

    [Fact]
    public void GetSnapshot_ReturnsIndependentCopy()
    {
        var service = CreateService(out _);
        var settings = TimeGuardSettings.CreateDefault();
        settings.ResetHour = 5;
        service.Initialize(settings);

        var first = service.GetSnapshot();
        first.ResetHour = 9;
        first.SetLimit(DayOfWeek.Monday, 15);
        first.AppRules.Clear();

        var second = service.GetSnapshot();
        Assert.Equal(5, second.ResetHour);
        Assert.Equal(TimeGuardSettings.DefaultDailyLimitMinutes, second.GetLimitMinutes(DayOfWeek.Monday));
        Assert.NotEmpty(second.AppRules);
    }

    [Fact]
    public void Update_ValidatesSavesNotifiesAndReturnsSnapshot()
    {
        var store = new InMemorySettingsStore();
        var service = CreateService(out var subscriber, store);
        service.Initialize(TimeGuardSettings.CreateDefault());

        var result = service.Update(settings =>
        {
            settings.ResetHour = 6;
            settings.SetLimit(DayOfWeek.Monday, 90);
        });

        Assert.Equal(6, result.ResetHour);
        Assert.Equal(90, result.GetLimitMinutes(DayOfWeek.Monday));
        var saved = TimeGuardJson.DeserializeSettings(store.SavedJson!);
        Assert.Equal(6, saved.ResetHour);
        Assert.Equal(90, saved.GetLimitMinutes(DayOfWeek.Monday));
        var notified = Assert.Single(subscriber.Received);
        Assert.Equal(6, notified.ResetHour);
        Assert.Equal(90, notified.GetLimitMinutes(DayOfWeek.Monday));
        Assert.Equal(6, service.GetSnapshot().ResetHour);
    }

    [Fact]
    public void Update_InvalidChange_DoesNotSaveOrNotifyAndKeepsCurrentSettings()
    {
        var store = new InMemorySettingsStore();
        var service = CreateService(out var subscriber, store);
        service.Initialize(TimeGuardSettings.CreateDefault());
        service.Update(settings => settings.ResetHour = 5);
        var savedBefore = store.SavedJson;
        var notificationsBefore = subscriber.Received.Count;

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.Update(settings => settings.ResetHour = 99));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.Update(settings => settings.SetLimit(DayOfWeek.Monday, -1)));
        Assert.Throws<ArgumentException>(() =>
            service.Update(settings => settings.AppRules.Add(new AppRule { Status = AppStatus.Forbidden })));

        Assert.Equal(savedBefore, store.SavedJson);
        Assert.Equal(notificationsBefore, subscriber.Received.Count);
        Assert.Equal(5, service.GetSnapshot().ResetHour);
    }

    [Fact]
    public void Update_WhenSaveFails_DoesNotChangeCurrentOrNotify()
    {
        var service = CreateService(out var subscriber, new ThrowingSettingsStore());
        service.Initialize(TimeGuardSettings.CreateDefault());

        Assert.Throws<IOException>(() => service.Update(settings => settings.ResetHour = 6));

        Assert.Equal(TimeGuardSettings.DefaultResetHour, service.GetSnapshot().ResetHour);
        Assert.Empty(subscriber.Received);
    }

    [Fact]
    public void Subscribers_ReceiveIndependentCopiesAndFailuresAreIsolated()
    {
        var first = new RecordingSubscriber();
        var second = new RecordingSubscriber();
        var service = new SettingsService(
            new InMemorySettingsStore(),
            [first, second],
            NullLogger<SettingsService>.Instance);
        service.Initialize(TimeGuardSettings.CreateDefault());

        service.Update(settings => settings.ResetHour = 7);
        Assert.Single(first.Received);
        Assert.Single(second.Received);

        first.Received[0].ResetHour = 23;
        first.Received[0].AppRules.Clear();
        Assert.Equal(7, second.Received[0].ResetHour);
        Assert.NotEmpty(second.Received[0].AppRules);
        Assert.Equal(7, service.GetSnapshot().ResetHour);

        first.ThrowOnChange = true;
        service.Update(settings => settings.ResetHour = 8);
        Assert.Equal(2, first.Received.Count);
        Assert.Equal(2, second.Received.Count);
        Assert.Equal(8, second.Received[1].ResetHour);
        Assert.Equal(8, service.GetSnapshot().ResetHour);
    }

    [Fact]
    public void Revision_IncrementsOnInitializeAndSuccessfulUpdateOnly()
    {
        var service = CreateService(out _);
        Assert.Equal(0, service.Revision);

        service.Initialize(TimeGuardSettings.CreateDefault());
        var afterInitialize = service.Revision;
        Assert.True(afterInitialize > 0);

        service.Update(settings => settings.ResetHour = 5);
        var afterUpdate = service.Revision;
        Assert.True(afterUpdate > afterInitialize);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.Update(settings => settings.ResetHour = 99));
        Assert.Equal(afterUpdate, service.Revision);
    }

    [Fact]
    public void Service_RequiresSingleInitializationAndRejectsUseBeforeIt()
    {
        var service = CreateService(out _);

        Assert.Throws<InvalidOperationException>(() => service.GetSnapshot());
        Assert.Throws<InvalidOperationException>(() => service.Update(settings => settings.ResetHour = 5));

        service.Initialize(TimeGuardSettings.CreateDefault());
        Assert.Throws<InvalidOperationException>(() =>
            service.Initialize(TimeGuardSettings.CreateDefault()));
    }
}
