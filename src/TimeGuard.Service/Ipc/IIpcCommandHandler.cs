using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Service.Ipc;

/// <summary>Обработчик одной IPC-команды. Авторизация и проверка версии выполняются роутером.</summary>
public interface IIpcCommandHandler
{
    /// <summary>Тип запроса, который обслуживает обработчик.</summary>
    Type RequestType { get; }

    /// <summary>Выполняет команду и возвращает ответ службы.</summary>
    IpcResponse Handle(IpcRequest request, ClientIdentity identity);
}
