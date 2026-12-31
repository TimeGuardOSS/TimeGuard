using TimeGuard.Cli;
using TimeGuard.Cli.Ipc;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Cli.Tests;

internal sealed class FakeIpcClient : IIpcClient
{
    public List<IpcRequest> Requests { get; } = [];

    public Func<IpcRequest, IpcResponse>? Responder { get; set; }

    public Exception? ExceptionToThrow { get; set; }

    public Task<IpcResponse> SendAsync(
        IpcRequest request,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        if (ExceptionToThrow is not null)
        {
            return Task.FromException<IpcResponse>(ExceptionToThrow);
        }

        var response = Responder is null
            ? IpcResponse.Ok(CliTestData.CreateStatus())
            : Responder(request);
        return Task.FromResult(response);
    }
}

internal sealed record CliRunResult(int ExitCode, string Output, string Error);

internal static class CliTestHarness
{
    public static async Task<CliRunResult> RunAsync(
        IIpcClient client,
        params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var application = new CliApplication(client, output, error);
        var exitCode = await application.RunAsync(args);
        return new CliRunResult(exitCode, output.ToString(), error.ToString());
    }
}

internal static class CliTestData
{
    public static IpcStatusSnapshot CreateStatus(
        bool hasPin = false,
        IReadOnlyList<IpcRuleSnapshot>? rules = null,
        IReadOnlyDictionary<string, long>? spentByAppMs = null) =>
        new()
        {
            Settings = new IpcSettingsSnapshot
            {
                ResetHour = 4,
                SystemRoot = @"C:\Windows",
                DailyLimitMinutes = new Dictionary<DayOfWeek, int>
                {
                    [DayOfWeek.Monday] = 180,
                    [DayOfWeek.Tuesday] = 120,
                    [DayOfWeek.Wednesday] = 180,
                    [DayOfWeek.Thursday] = 180,
                    [DayOfWeek.Friday] = 180,
                    [DayOfWeek.Saturday] = 240,
                    [DayOfWeek.Sunday] = 300,
                },
                AppRules = rules is null
                    ? [
                        new IpcRuleSnapshot
                        {
                            Path = @"C:\WINDOWS\EXPLORER.EXE",
                            Status = AppStatus.Unlimited,
                        },
                        new IpcRuleSnapshot
                        {
                            Path = @"C:\GAMES\BAD.EXE",
                            Status = AppStatus.Forbidden,
                        },
                    ]
                    : rules.ToList(),
                HasPin = hasPin,
            },
            Accounting = new IpcAccountingSnapshot
            {
                LogicalDay = "2026-12-21",
                LimitMs = 11_700_000,
                BonusMs = 900_000,
                SpentMs = 3_600_000,
                RemainingMs = 8_100_000,
                IsExhausted = false,
                ClockRollbackDetected = false,
                SpentByAppMs = spentByAppMs is null
                    ? new Dictionary<string, long> { [@"C:\Games\game.exe"] = 3_600_000 }
                    : spentByAppMs.ToDictionary(pair => pair.Key, pair => pair.Value),
            },
        };
}
