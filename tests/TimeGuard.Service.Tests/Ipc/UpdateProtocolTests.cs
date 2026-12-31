using System.Text;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Serialization;
using TimeGuard.Service.Ipc;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class UpdateProtocolTests
{
    private const string Sha256 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void Update_requests_roundtrip_with_command_names()
    {
        var requests = new IpcRequest[]
        {
            new UpdateStatusRequest(),
            new CheckForUpdatesRequest(),
            new SetUpdateAutoCheckRequest { Enabled = false },
        };
        var commands = new[] { "update-status", "check-for-updates", "set-update-auto-check" };

        for (var index = 0; index < requests.Length; index++)
        {
            var bytes = IpcMessageSerializer.SerializeRequest(requests[index]);
            var json = Encoding.UTF8.GetString(bytes);

            Assert.Contains($"\"command\": \"{commands[index]}\"", json);
            Assert.DoesNotContain("accessLevel", json);
            Assert.Equal(requests[index], IpcMessageSerializer.DeserializeRequest(bytes));
        }
    }

    [Fact]
    public void Set_update_auto_check_requires_enabled_property()
    {
        const string json = """{"command":"set-update-auto-check"}""";

        Assert.ThrowsAny<System.Text.Json.JsonException>(
            () => IpcMessageSerializer.DeserializeRequest(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Update_requests_require_administrator()
    {
        var requests = new IpcRequest[]
        {
            new UpdateStatusRequest(),
            new CheckForUpdatesRequest(),
            new SetUpdateAutoCheckRequest { Enabled = true },
        };

        Assert.All(
            requests,
            request => Assert.Equal(IpcAccessLevel.Administrator, request.AccessLevel));
        Assert.False(new UpdateStatusRequest().LogSuccessfulExecution);
        Assert.True(new CheckForUpdatesRequest().LogSuccessfulExecution);
        Assert.True(new SetUpdateAutoCheckRequest { Enabled = true }.LogSuccessfulExecution);

        foreach (var request in requests)
        {
            Assert.False(IpcAuthorization.CanExecute(FakeClientIdentityProvider.Child, request));
            Assert.False(IpcAuthorization.CanExecute(
                FakeClientIdentityProvider.Child,
                request,
                pinVerified: true));
            Assert.True(IpcAuthorization.CanExecute(FakeClientIdentityProvider.Admin, request));
            Assert.False(IpcAuthorization.CanExecute(
                FakeClientIdentityProvider.Admin with { Sid = null },
                request));
        }
    }

    [Fact]
    public void Update_status_snapshot_roundtrips()
    {
        var checkedAt = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);
        var snapshot = new IpcUpdateStatusSnapshot
        {
            CurrentVersion = "3.0.0",
            LatestVersion = "3.1.0",
            Status = UpdateCheckStatus.Available,
            AutoCheckEnabled = true,
            LastCheckedAtUtc = checkedAt,
            LastError = null,
            InstallerUrl = "https://github.com/TimeGuardOSS/TimeGuard/releases/download/v3.1.0/TimeGuard-Setup-3.1.0-win-x64.exe",
            InstallerSizeBytes = 123456,
            InstallerSha256 = Sha256,
            ReleasePageUrl = "https://github.com/TimeGuardOSS/TimeGuard/releases/tag/v3.1.0",
        };

        var bytes = IpcMessageSerializer.SerializeResponse(IpcResponse.OkUpdateStatus(snapshot));
        var json = Encoding.UTF8.GetString(bytes);
        var response = IpcMessageSerializer.DeserializeResponse(bytes);

        Assert.Contains("\"status\": \"Available\"", json);
        Assert.Contains("\"updateStatus\":", json);
        Assert.True(response.Success);
        Assert.Null(response.Status);
        var actual = Assert.IsType<IpcUpdateStatusSnapshot>(response.UpdateStatus);
        Assert.Equal("3.0.0", actual.CurrentVersion);
        Assert.Equal("3.1.0", actual.LatestVersion);
        Assert.Equal(UpdateCheckStatus.Available, actual.Status);
        Assert.True(actual.AutoCheckEnabled);
        Assert.Equal(checkedAt, actual.LastCheckedAtUtc);
        Assert.Null(actual.LastError);
        Assert.Equal(snapshot.InstallerUrl, actual.InstallerUrl);
        Assert.Equal(123456, actual.InstallerSizeBytes);
        Assert.Equal(Sha256, actual.InstallerSha256);
        Assert.Equal(snapshot.ReleasePageUrl, actual.ReleasePageUrl);
    }

    [Fact]
    public void Update_status_response_omits_optional_fields_when_not_set()
    {
        var snapshot = new IpcUpdateStatusSnapshot
        {
            CurrentVersion = "3.0.0",
            Status = UpdateCheckStatus.Idle,
        };

        var json = Encoding.UTF8.GetString(
            IpcMessageSerializer.SerializeResponse(IpcResponse.OkUpdateStatus(snapshot)));

        Assert.Contains("\"currentVersion\": \"3.0.0\"", json);
        Assert.Contains("\"autoCheckEnabled\": true", json);
        Assert.DoesNotContain("\"latestVersion\"", json);
        Assert.DoesNotContain("\"installerUrl\"", json);
        Assert.DoesNotContain("\"lastError\"", json);
        Assert.DoesNotContain("\"lastCheckedAtUtc\"", json);
    }

    [Fact]
    public void OkUpdateStatus_rejects_null_snapshot()
    {
        Assert.Throws<ArgumentNullException>(() => IpcResponse.OkUpdateStatus(null!));
    }
}
