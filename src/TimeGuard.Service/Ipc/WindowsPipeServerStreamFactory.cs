using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using TimeGuard.Ipc;

namespace TimeGuard.Service.Ipc;

/// <summary>
/// Создание экземпляров серверного именованного канала с явным ACL:
/// SYSTEM и Administrators — полный доступ, встроенные пользователи — чтение/запись
/// для запросов (изменения дополнительно проверяются по SID в маршрутизаторе).
/// Объект <see cref="PipeSecurity"/> строится один раз и переиспользуется для
/// всех экземпляров канала. Требует проверки на Windows VM (Get-Acl \\.\pipe\TimeGuard.Service).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsPipeServerStreamFactory
{
    private PipeSecurity? _security;

    internal PipeSecurity Security => _security ??= CreatePipeSecurity();

    public NamedPipeServerStream Create(string pipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);

        // additionalAccessRights не передаём: права серверного обработчика уже заданы ACL
        // (SYSTEM — FullControl), а лишние права в этом параметре CreateNamedPipe
        // отклоняет с ошибкой «The parameter is incorrect» (проверено на Windows VM).
        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            IpcProtocol.MaxServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            pipeSecurity: Security,
            inheritability: HandleInheritability.None);
    }

    internal static PipeSecurity CreatePipeSecurity()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));
        return security;
    }
}
