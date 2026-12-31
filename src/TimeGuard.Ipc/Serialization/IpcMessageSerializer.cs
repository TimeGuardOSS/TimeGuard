using System.Text.Json;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.Ipc.Serialization;

/// <summary>Сериализация запросов и ответов IPC в JSON (UTF-8, camelCase, строковые enum).</summary>
public static class IpcMessageSerializer
{
    public static byte[] SerializeRequest(IpcRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Явно сериализуем как базовый тип, чтобы всегда попадал дискриминатор command.
        return JsonSerializer.SerializeToUtf8Bytes(request, typeof(IpcRequest), TimeGuardJson.Options);
    }

    public static IpcRequest DeserializeRequest(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            throw new JsonException("Пустое IPC-сообщение запроса.");
        }

        try
        {
            return JsonSerializer.Deserialize(payload, typeof(IpcRequest), TimeGuardJson.Options) as IpcRequest
                   ?? throw new JsonException("Не удалось прочитать IPC-запрос.");
        }
        catch (NotSupportedException ex)
        {
            throw new JsonException("Неизвестная команда IPC-запроса.", ex);
        }
    }

    public static byte[] SerializeResponse(IpcResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return JsonSerializer.SerializeToUtf8Bytes(response, typeof(IpcResponse), TimeGuardJson.Options);
    }

    public static IpcResponse DeserializeResponse(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            throw new JsonException("Пустое IPC-сообщение ответа.");
        }

        return JsonSerializer.Deserialize(payload, typeof(IpcResponse), TimeGuardJson.Options) as IpcResponse
               ?? throw new JsonException("Не удалось прочитать IPC-ответ.");
    }
}
