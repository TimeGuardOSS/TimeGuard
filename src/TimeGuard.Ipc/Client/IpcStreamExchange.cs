using TimeGuard.Ipc.Contracts;
using TimeGuard.Ipc.Framing;
using TimeGuard.Ipc.Serialization;

namespace TimeGuard.Ipc.Client;

/// <summary>Обмен одним кадрированным запросом и ответом поверх открытого потока канала.</summary>
internal static class IpcStreamExchange
{
    public static async Task<IpcResponse> ExchangeAsync(
        Stream stream,
        IpcRequest request,
        CancellationToken cancellationToken)
    {
        var requestBytes = IpcMessageSerializer.SerializeRequest(request);
        await PipeMessageFraming.WriteAsync(stream, requestBytes, cancellationToken).ConfigureAwait(false);

        var responseBytes = await PipeMessageFraming.ReadAsync(
                stream,
                IpcProtocol.MaxMessageBytes,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new IOException("Служба TimeGuard закрыла канал без ответа.");

        return IpcMessageSerializer.DeserializeResponse(responseBytes);
    }
}
