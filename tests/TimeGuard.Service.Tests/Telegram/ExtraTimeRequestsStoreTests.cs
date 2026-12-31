using System.Text.Json;
using TimeGuard.Core;
using TimeGuard.Service.Paths;
using TimeGuard.Service.Storage;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class ExtraTimeRequestsStoreTests
{
    private const string ChildSid = "S-1-5-21-1000-2000-3000-1001";
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    private static ExtraTimeRequestEntry NewEntry(
        string id = "req-1",
        DateTimeOffset? now = null,
        long? messageId = 101)
    {
        return new ExtraTimeRequestEntry
        {
            Request = ExtraTimeRequestRules.Create(id, ChildSid, 15, now ?? T0),
            TelegramMessageId = messageId,
        };
    }

    [Fact]
    public void LoadOrCreate_CreatesEmptyRequestsFileWithoutBom()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new ExtraTimeRequestsStore(paths);

        var result = store.LoadOrCreate();

        Assert.True(result.WasCreated);
        Assert.True(File.Exists(paths.ExtraTimeRequestsFilePath));
        Assert.Equal(ExtraTimeRequestsData.CurrentVersion, result.Value.Version);
        Assert.Empty(result.Value.Requests);
        Assert.False(HasUtf8Bom(File.ReadAllBytes(paths.ExtraTimeRequestsFilePath)));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsActiveAndCompletedRequestsWithMessageIds()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new ExtraTimeRequestsStore(paths);
        store.LoadOrCreate();

        var pending = NewEntry("req-pending", messageId: 555);
        var approved = NewEntry("req-approved", now: T0.AddMinutes(-20), messageId: 556);
        ExtraTimeRequestRules.Transition(approved.Request, ExtraTimeRequestStatus.Approved, T0.AddMinutes(-19));
        var data = new ExtraTimeRequestsData { Requests = [pending, approved] };

        store.Save(data);
        var loaded = new ExtraTimeRequestsStore(paths).LoadOrCreate();

        Assert.False(loaded.WasCreated);
        Assert.Equal(2, loaded.Value.Requests.Count);
        var loadedPending = loaded.Value.Requests[0];
        Assert.Equal("req-pending", loadedPending.Request.Id);
        Assert.Equal(ChildSid, loadedPending.Request.RequesterSid);
        Assert.Equal(15, loadedPending.Request.Minutes);
        Assert.Equal(ExtraTimeRequestStatus.Pending, loadedPending.Request.Status);
        Assert.Equal(T0, loadedPending.Request.CreatedAtUtc);
        Assert.Equal(T0.AddMinutes(10), loadedPending.Request.ExpiresAtUtc);
        Assert.Null(loadedPending.Request.DecidedAtUtc);
        Assert.Equal(555, loadedPending.TelegramMessageId);

        var loadedApproved = loaded.Value.Requests[1];
        Assert.Equal("req-approved", loadedApproved.Request.Id);
        Assert.Equal(ExtraTimeRequestStatus.Approved, loadedApproved.Request.Status);
        Assert.Equal(T0.AddMinutes(-19), loadedApproved.Request.DecidedAtUtc);
        Assert.Equal(556, loadedApproved.TelegramMessageId);

        var json = File.ReadAllText(paths.ExtraTimeRequestsFilePath);
        Assert.Contains("\"requests\":", json);
        Assert.Contains("\"status\": \"Pending\"", json);
        Assert.Contains("\"status\": \"Approved\"", json);
        Assert.Contains("\"telegramMessageId\": 555", json);
    }

    [Fact]
    public void Clone_CreatesIndependentCopy()
    {
        var data = new ExtraTimeRequestsData { Requests = [NewEntry()] };

        var clone = data.Clone();
        clone.Requests[0].Request.Minutes = 30;
        clone.Requests[0].TelegramMessageId = null;

        Assert.Equal(15, data.Requests[0].Request.Minutes);
        Assert.Equal(101, data.Requests[0].TelegramMessageId);
    }

    [Fact]
    public void Save_InvalidData_DoesNotOverwriteExistingFile()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        var store = new ExtraTimeRequestsStore(paths);
        store.LoadOrCreate();
        var before = File.ReadAllText(paths.ExtraTimeRequestsFilePath);

        var duplicate = new ExtraTimeRequestsData
        {
            Requests = [NewEntry("same"), NewEntry("same")],
        };
        var badMessageId = new ExtraTimeRequestsData { Requests = [NewEntry(messageId: 0)] };
        var badRequest = new ExtraTimeRequestsData
        {
            Requests =
            [
                new ExtraTimeRequestEntry
                {
                    Request = new ExtraTimeRequest { Id = "bad", RequesterSid = ChildSid, Minutes = 0 },
                },
            ],
        };

        Assert.Throws<InvalidDataException>(() => store.Save(duplicate));
        Assert.Throws<InvalidDataException>(() => store.Save(badMessageId));
        Assert.Throws<InvalidDataException>(() => store.Save(badRequest));
        Assert.Equal(before, File.ReadAllText(paths.ExtraTimeRequestsFilePath));
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{"version":2,"requests":[]}""")]
    [InlineData("""{"version":1,"requests":null}""")]
    public void LoadOrCreate_InvalidJsonOrVersion_BacksUpAndResetsRequests(string content)
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);
        File.WriteAllText(paths.ExtraTimeRequestsFilePath, content);

        var result = new ExtraTimeRequestsStore(paths).LoadOrCreate();

        Assert.False(result.WasCreated);
        Assert.True(result.WasRecovered);
        Assert.Equal(ExtraTimeRequestsData.CurrentVersion, result.Value.Version);
        Assert.Empty(result.Value.Requests);
        var recovery = Assert.IsType<StorageRecovery>(result.Recovery);
        Assert.NotNull(recovery.BackupPath);
        Assert.True(File.Exists(recovery.BackupPath));
        Assert.Equal(content, File.ReadAllText(recovery.BackupPath!));
        Assert.True(recovery.DefaultPersisted);
        Assert.Matches(
            @"^extra-time-requests\.corrupt-\d{8}-\d{6}(-\d+)?\.json$",
            Path.GetFileName(recovery.BackupPath!));

        var reloaded = new ExtraTimeRequestsStore(paths).LoadOrCreate();
        Assert.False(reloaded.WasRecovered);
        Assert.Empty(reloaded.Value.Requests);
    }

    [Fact]
    public void LoadOrCreate_DuplicateRequestIdOrInvalidEntry_BacksUpAndResetsRequests()
    {
        using var temp = new TempDirectory();
        var paths = new TimeGuardPaths(temp.GetPath("data"));
        Directory.CreateDirectory(paths.DataDirectory);

        var duplicateJson = JsonSerializer.Serialize(
            new ExtraTimeRequestsData { Requests = [NewEntry("same"), NewEntry("same")] },
            TimeGuardJson.Options);
        File.WriteAllText(paths.ExtraTimeRequestsFilePath, duplicateJson);
        var store = new ExtraTimeRequestsStore(paths);
        var duplicateResult = store.LoadOrCreate();
        Assert.True(duplicateResult.WasRecovered);
        Assert.Empty(duplicateResult.Value.Requests);
        Assert.NotNull(duplicateResult.Recovery?.BackupPath);
        Assert.True(File.Exists(duplicateResult.Recovery!.BackupPath));

        var badMessageJson = JsonSerializer.Serialize(
            new ExtraTimeRequestsData { Requests = [NewEntry(messageId: 0)] },
            TimeGuardJson.Options);
        File.WriteAllText(paths.ExtraTimeRequestsFilePath, badMessageJson);
        var badMessageResult = store.LoadOrCreate();
        Assert.True(badMessageResult.WasRecovered);
        Assert.Empty(badMessageResult.Value.Requests);
        Assert.NotNull(badMessageResult.Recovery?.BackupPath);
        Assert.True(File.Exists(badMessageResult.Recovery!.BackupPath));
    }

    [Fact]
    public void Prune_RemovesExpiredAndOldCompletedRequestsButKeepsRecentOnes()
    {
        var now = T0;
        var stalePending = NewEntry("stale-pending", now: T0.AddHours(-30), messageId: 1);
        var recentPending = NewEntry("recent-pending", now: T0.AddMinutes(-5), messageId: 2);

        var oldApproved = NewEntry("old-approved", now: T0.AddHours(-30), messageId: 3);
        ExtraTimeRequestRules.Transition(oldApproved.Request, ExtraTimeRequestStatus.Approved, T0.AddHours(-29));

        var recentDenied = NewEntry("recent-denied", now: T0.AddHours(-2), messageId: 4);
        ExtraTimeRequestRules.Transition(recentDenied.Request, ExtraTimeRequestStatus.Denied, T0.AddHours(-1));

        var mediumDenied = NewEntry("medium-denied", now: T0.AddHours(-3), messageId: 5);
        ExtraTimeRequestRules.Transition(mediumDenied.Request, ExtraTimeRequestStatus.Denied, T0.AddHours(-2));

        var boundary = NewEntry("boundary", now: T0.AddHours(-25), messageId: 6);
        ExtraTimeRequestRules.Transition(boundary.Request, ExtraTimeRequestStatus.Denied, T0.AddHours(-24));

        var data = new ExtraTimeRequestsData
        {
            Requests = [stalePending, recentPending, oldApproved, recentDenied, mediumDenied, boundary],
        };

        var removed = data.Prune(now);

        Assert.Equal(3, removed);
        Assert.Equal(
            ["recent-pending", "recent-denied", "medium-denied"],
            data.Requests.Select(entry => entry.Request.Id));
        data.Validate();

        Assert.Equal(1, data.Prune(now, TimeSpan.FromMinutes(90)));
        Assert.Equal(
            ["recent-pending", "recent-denied"],
            data.Requests.Select(entry => entry.Request.Id));
        Assert.Throws<ArgumentOutOfRangeException>(() => data.Prune(now, TimeSpan.Zero));
    }

    [Fact]
    public void Validate_RejectsNullListAndDuplicateIdsIgnoringCase()
    {
        Assert.Throws<InvalidDataException>(() =>
            new ExtraTimeRequestsData { Requests = null! }.Validate());
        Assert.Throws<InvalidDataException>(() =>
            new ExtraTimeRequestsData { Requests = [null!] }.Validate());
        Assert.Throws<InvalidDataException>(() =>
            new ExtraTimeRequestsData { Requests = [NewEntry("Req"), NewEntry("req")] }.Validate());
    }

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
}
