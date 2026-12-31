using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Core;
using TimeGuard.Service.Security;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Security;

public sealed class PinServiceTests
{
    private sealed class MutableTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => UtcNow;

        public void Advance(TimeSpan delta) => UtcNow += delta;
    }

    private sealed class InMemoryPinStore : IPinStore
    {
        public PinData Stored { get; private set; } = new();

        public bool ThrowOnSave { get; set; }

        public string FilePath => "memory-pin.json";

        public StorageLoadResult<PinData> LoadOrCreate() => new(Stored.Clone(), WasCreated: false);

        public void Save(PinData data)
        {
            if (ThrowOnSave)
            {
                throw new IOException("disk failure");
            }

            data.Validate();
            Stored = data.Clone();
        }
    }

    private static PinOptions TestOptions(int maxAttempts = 3, int lockoutMinutes = 2) => new()
    {
        Iterations = PinOptions.MinSupportedIterations,
        MaxFailedAttempts = maxAttempts,
        LockoutDuration = TimeSpan.FromMinutes(lockoutMinutes),
    };

    private static PinService CreateService(
        InMemoryPinStore store,
        MutableTimeProvider? time = null,
        PinOptions? options = null)
    {
        var service = new PinService(
            store,
            time ?? new MutableTimeProvider(),
            options ?? TestOptions(),
            NullLogger<PinService>.Instance);
        service.Initialize(store.Stored);
        return service;
    }

    [Fact]
    public void InitialChangePin_StoresOnlyPbkdf2CredentialAndVerifies()
    {
        var store = new InMemoryPinStore();
        var service = CreateService(store);
        Assert.False(service.IsPinSet);
        Assert.Equal(PinVerificationStatus.NotConfigured, service.Verify("1234").Status);

        var result = service.ChangePin(currentPin: null, "4826");

        Assert.True(result.Succeeded);
        Assert.Equal(PinChangeStatus.Changed, result.Status);
        Assert.True(service.IsPinSet);

        var credential = Assert.IsType<PinCredential>(store.Stored.Pin);
        Assert.Equal("PBKDF2-HMAC-SHA256", credential.Algorithm);
        Assert.Equal(PinOptions.MinSupportedIterations, credential.Iterations);
        Assert.Equal(16, Convert.FromBase64String(credential.Salt).Length);
        Assert.Equal(32, Convert.FromBase64String(credential.Hash).Length);
        Assert.NotEqual("4826", credential.Hash);
        Assert.NotEqual("4826", credential.Salt);

        var json = System.Text.Json.JsonSerializer.Serialize(store.Stored, TimeGuardJson.Options);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal([ "failedAttempts", "pin", "version" ], document.RootElement
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name)
            .ToArray());
        Assert.Equal([ "algorithm", "hash", "iterations", "salt" ], document.RootElement
            .GetProperty("pin")
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name)
            .ToArray());
        Assert.DoesNotContain(document.RootElement
            .GetProperty("pin")
            .EnumerateObject()
            .Where(property => property.Value.ValueKind == System.Text.Json.JsonValueKind.String)
            .Select(property => property.Value.GetString()),
            value => value == "4826");

        Assert.True(service.Verify("4826").Succeeded);
        var wrong = service.Verify("0000");
        Assert.Equal(PinVerificationStatus.Invalid, wrong.Status);
        Assert.Equal(2, wrong.RemainingAttempts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("123456789")]
    [InlineData("12ab")]
    [InlineData("12 34")]
    [InlineData("１２３４")]
    public void ChangePin_RejectsPinOutsideDigitPolicy(string? newPin)
    {
        var store = new InMemoryPinStore();
        var service = CreateService(store);

        Assert.Throws<ArgumentException>(() => service.ChangePin(currentPin: null, newPin!));
        Assert.False(service.IsPinSet);
        Assert.Null(store.Stored.Pin);
    }

    [Fact]
    public void WrongPin_LocksAfterMaxAttempts_AndLockoutPersistsAndExpires()
    {
        var store = new InMemoryPinStore();
        var time = new MutableTimeProvider();
        var options = TestOptions(maxAttempts: 3, lockoutMinutes: 2);
        var service = CreateService(store, time, options);
        Assert.True(service.ChangePin(null, "1234").Succeeded);

        var first = service.Verify("0000");
        Assert.Equal(PinVerificationStatus.Invalid, first.Status);
        Assert.Equal(2, first.RemainingAttempts);

        var second = service.Verify("0000");
        Assert.Equal(PinVerificationStatus.Invalid, second.Status);
        Assert.Equal(1, second.RemainingAttempts);

        var third = service.Verify("0000");
        Assert.Equal(PinVerificationStatus.LockedOut, third.Status);
        Assert.Equal(0, third.RemainingAttempts);
        Assert.Equal(TimeSpan.FromMinutes(2), third.RetryAfter);
        Assert.Equal(3, store.Stored.FailedAttempts);
        Assert.Equal(time.UtcNow + TimeSpan.FromMinutes(2), store.Stored.LockedUntilUtc);

        // Даже верный PIN не проверяется во время блокировки.
        var whileLocked = service.Verify("1234");
        Assert.Equal(PinVerificationStatus.LockedOut, whileLocked.Status);
        Assert.True(whileLocked.RetryAfter > TimeSpan.Zero);

        // Перезапуск службы не сбрасывает блокировку.
        var restarted = CreateService(store, time, options);
        var afterRestart = restarted.Verify("1234");
        Assert.Equal(PinVerificationStatus.LockedOut, afterRestart.Status);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(PinVerificationStatus.LockedOut, restarted.Verify("1234").Status);

        time.Advance(TimeSpan.FromMinutes(1));
        var unlocked = restarted.Verify("1234");
        Assert.True(unlocked.Succeeded);
        Assert.Equal(0, store.Stored.FailedAttempts);
        Assert.Null(store.Stored.LockedUntilUtc);

        var freshWrong = restarted.Verify("0000");
        Assert.Equal(PinVerificationStatus.Invalid, freshWrong.Status);
        Assert.Equal(2, freshWrong.RemainingAttempts);
    }

    [Fact]
    public void CorrectPin_ResetsFailedAttempts()
    {
        var store = new InMemoryPinStore();
        var service = CreateService(store);
        service.ChangePin(null, "1234");

        Assert.Equal(PinVerificationStatus.Invalid, service.Verify("0000").Status);
        Assert.Equal(1, store.Stored.FailedAttempts);

        Assert.True(service.Verify("1234").Succeeded);
        Assert.Equal(0, store.Stored.FailedAttempts);
        Assert.Null(store.Stored.LockedUntilUtc);

        var wrong = service.Verify("0000");
        Assert.Equal(PinVerificationStatus.Invalid, wrong.Status);
        Assert.Equal(2, wrong.RemainingAttempts);
    }

    [Fact]
    public void ChangePin_ExistingRequiresCurrentPinAndReplacesCredential()
    {
        var store = new InMemoryPinStore();
        var service = CreateService(store);
        service.ChangePin(null, "1234");
        var originalSalt = store.Stored.Pin!.Salt;

        var invalid = service.ChangePin("0000", "5678");
        Assert.Equal(PinChangeStatus.InvalidCurrentPin, invalid.Status);
        Assert.Equal(2, invalid.RemainingAttempts);
        Assert.Equal(1, store.Stored.FailedAttempts);
        Assert.Equal(originalSalt, store.Stored.Pin!.Salt);

        var changed = service.ChangePin("1234", "5678");
        Assert.Equal(PinChangeStatus.Changed, changed.Status);
        Assert.Equal(0, store.Stored.FailedAttempts);
        Assert.Null(store.Stored.LockedUntilUtc);
        Assert.NotEqual(originalSalt, store.Stored.Pin!.Salt);

        Assert.Equal(PinVerificationStatus.Invalid, service.Verify("1234").Status);
        Assert.True(service.Verify("5678").Succeeded);
    }

    [Fact]
    public void ChangePin_WhileLockedOut_IsRejectedUntilLockoutExpires()
    {
        var store = new InMemoryPinStore();
        var time = new MutableTimeProvider();
        var options = TestOptions(maxAttempts: 2, lockoutMinutes: 1);
        var service = CreateService(store, time, options);
        service.ChangePin(null, "1234");
        service.Verify("0000");
        Assert.Equal(PinVerificationStatus.LockedOut, service.Verify("0000").Status);

        var locked = service.ChangePin("1234", "5678");
        Assert.Equal(PinChangeStatus.LockedOut, locked.Status);
        Assert.Equal(TimeSpan.FromMinutes(1), locked.RetryAfter);
        Assert.Equal(PinVerificationStatus.LockedOut, service.Verify("1234").Status);

        time.Advance(TimeSpan.FromMinutes(1));
        var changed = service.ChangePin("1234", "5678");
        Assert.Equal(PinChangeStatus.Changed, changed.Status);
        Assert.True(service.Verify("5678").Succeeded);
    }

    [Fact]
    public void InvalidNewPin_DoesNotConsumeAttemptsOrChangeExistingPin()
    {
        var store = new InMemoryPinStore();
        var service = CreateService(store);
        service.ChangePin(null, "1234");
        var salt = store.Stored.Pin!.Salt;

        Assert.Throws<ArgumentException>(() => service.ChangePin("1234", "abc"));
        Assert.Equal(0, store.Stored.FailedAttempts);
        Assert.Equal(salt, store.Stored.Pin!.Salt);
        Assert.True(service.Verify("1234").Succeeded);
    }

    [Fact]
    public void StoreFailure_DoesNotApplyAttemptsOrChangedPinInMemory()
    {
        var store = new InMemoryPinStore();
        var service = CreateService(store);
        service.ChangePin(null, "1234");

        store.ThrowOnSave = true;
        Assert.Throws<IOException>(() => service.Verify("0000"));
        Assert.Throws<IOException>(() => service.ChangePin("1234", "5678"));

        store.ThrowOnSave = false;
        // Счётчик не изменился из-за ошибки записи, старый PIN по-прежнему действует.
        Assert.True(service.Verify("1234").Succeeded);
        Assert.Equal(0, store.Stored.FailedAttempts);
        Assert.Equal(PinVerificationStatus.Invalid, service.Verify("5678").Status);
    }

    [Fact]
    public async Task ConcurrentWrongAttempts_RespectAttemptLimit()
    {
        var store = new InMemoryPinStore();
        var options = TestOptions(maxAttempts: 3, lockoutMinutes: 2);
        var service = CreateService(store, options: options);
        service.ChangePin(null, "1234");

        var results = await Task.WhenAll(Enumerable.Range(0, 12)
            .Select(_ => Task.Run(() => service.Verify("0000"))));

        Assert.Equal(2, results.Count(result => result.Status == PinVerificationStatus.Invalid));
        Assert.Equal(10, results.Count(result => result.Status == PinVerificationStatus.LockedOut));
        Assert.Equal(3, store.Stored.FailedAttempts);
        Assert.NotNull(store.Stored.LockedUntilUtc);
    }

    [Fact]
    public void InvalidOptions_AreRejected()
    {
        var store = new InMemoryPinStore();
        var time = new MutableTimeProvider();

        Assert.Throws<ArgumentOutOfRangeException>(() => new PinService(
            store, time, new PinOptions { Iterations = 1 }, NullLogger<PinService>.Instance));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PinService(
            store, time, new PinOptions { MaxFailedAttempts = 0 }, NullLogger<PinService>.Instance));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PinService(
            store, time, new PinOptions { LockoutDuration = TimeSpan.Zero }, NullLogger<PinService>.Instance));
    }
}
