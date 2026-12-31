using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Enforcement;

namespace TimeGuard.Service.Tests.Enforcement;

internal sealed class FakeWindowCloser : IWindowCloser
{
    public Func<int, WindowCloseResult>? Handler { get; set; }

    public List<int> Requests { get; } = [];

    public WindowCloseResult CloseWindows(int processId)
    {
        Requests.Add(processId);
        return Handler?.Invoke(processId) ?? new WindowCloseResult(1, 1, 0);
    }
}

internal sealed class FakeProcessTerminator : IProcessTerminator
{
    public Func<RunningProcess, ProcessTerminationResult>? Handler { get; set; }

    public List<RunningProcess> Requests { get; } = [];

    public ProcessTerminationResult Terminate(RunningProcess expectedProcess)
    {
        Requests.Add(expectedProcess);
        return Handler?.Invoke(expectedProcess)
               ?? new ProcessTerminationResult(ProcessTerminationOutcome.Terminated);
    }
}

internal sealed class FakeWindowsWindowApi : IWindowsWindowApi
{
    public List<IntPtr> Windows { get; set; } = [];

    public Dictionary<IntPtr, int> ProcessIds { get; } = new();

    public HashSet<IntPtr> FailedWindows { get; } = new();

    public Dictionary<IntPtr, int> ErrorCodes { get; } = new();

    public Func<IntPtr, int>? ProcessIdHandler { get; set; }

    public bool ThrowOnEnumerate { get; set; }

    public List<IntPtr> PostRequests { get; } = [];

    public int? CurrentSessionId { get; set; } = 0;

    public int? DefaultProcessSession { get; set; } = 0;

    public Dictionary<int, int?> ProcessSessions { get; } = new();

    public bool HelperSucceeds { get; set; } = true;

    public int HelperErrorCode { get; set; }

    public List<(int SessionId, int ProcessId)> HelperRequests { get; } = [];

    public IReadOnlyList<IntPtr> EnumerateTopLevelWindows()
    {
        if (ThrowOnEnumerate)
        {
            throw new InvalidOperationException("enumeration failed");
        }

        return Windows;
    }

    public int GetWindowProcessId(IntPtr window)
    {
        return ProcessIdHandler?.Invoke(window) ?? ProcessIds.GetValueOrDefault(window);
    }

    public bool TryPostCloseMessage(IntPtr window, out int errorCode)
    {
        PostRequests.Add(window);
        if (FailedWindows.Contains(window))
        {
            errorCode = ErrorCodes.GetValueOrDefault(window, 5);
            return false;
        }

        errorCode = 0;
        return true;
    }

    public int? GetCurrentSessionId() => CurrentSessionId;

    public int? GetProcessSessionId(int processId) =>
        ProcessSessions.TryGetValue(processId, out var sessionId)
            ? sessionId
            : DefaultProcessSession;

    public bool TryLaunchCloseHelper(int sessionId, int processId, out int errorCode)
    {
        HelperRequests.Add((sessionId, processId));
        if (!HelperSucceeds)
        {
            errorCode = HelperErrorCode;
            return false;
        }

        errorCode = 0;
        return true;
    }
}

internal sealed class FakeWindowsProcessTerminationApi : IWindowsProcessTerminationApi
{
    public List<RunningProcess> Requests { get; } = [];

    public Func<RunningProcess, ProcessTerminationResult>? Handler { get; set; }

    public ProcessTerminationResult Terminate(RunningProcess expectedProcess)
    {
        Requests.Add(expectedProcess);
        return Handler?.Invoke(expectedProcess)
               ?? new ProcessTerminationResult(ProcessTerminationOutcome.Terminated);
    }
}

internal sealed record RecordedLog(LogLevel Level, string Message, Exception? Exception);

internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<RecordedLog> Entries { get; } = [];

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Entries.Add(new RecordedLog(logLevel, formatter(state, exception), exception));
    }

    private sealed class NullScope : IDisposable
    {
        public static NullScope Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
