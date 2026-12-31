using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TimeGuard.Service.Monitoring;

/// <summary>Идентификатор, родитель и сессия процесса из снимка Toolhelp.</summary>
internal readonly record struct WindowsProcessDescriptor(
    int ProcessId,
    int ParentProcessId,
    int SessionId);

/// <summary>Дополнительные сведения о процессе, получаемые по его дескриптору.</summary>
internal readonly record struct WindowsProcessDetails(
    string? ExecutablePath,
    DateTimeOffset? StartTime,
    string? Owner);

/// <summary>Снимок процесса до фильтрации по сессиям и приведения к модели Core.</summary>
internal sealed record WindowsProcessRecord(
    int ProcessId,
    int ParentProcessId,
    int SessionId,
    string? ExecutablePath,
    DateTimeOffset? StartTime,
    string? Owner);
