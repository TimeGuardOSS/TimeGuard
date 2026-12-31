using System.Buffers.Binary;

namespace TimeGuard.Ipc.Framing;

/// <summary>
/// Кадрирование сообщений в потоке именованного канала: 4 байта длины
/// (little-endian) и следом UTF-8 JSON. Один читатель/писатель на соединение.
/// </summary>
public static class PipeMessageFraming
{
    private const int HeaderSize = 4;

    public static async Task WriteAsync(
        Stream stream,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (payload.Length <= 0 || payload.Length > IpcProtocol.MaxMessageBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(payload),
                payload.Length,
                $"Размер сообщения должен быть от 1 до {IpcProtocol.MaxMessageBytes} байт.");
        }

        var header = new byte[HeaderSize];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Читает одно сообщение. Возвращает null, если клиент чисто закрыл соединение
    /// до начала заголовка. Обрыв посреди заголовка/сообщения — EndOfStreamException.
    /// </summary>
    public static async Task<byte[]?> ReadAsync(
        Stream stream,
        int maxMessageBytes = IpcProtocol.MaxMessageBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (maxMessageBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxMessageBytes), maxMessageBytes, "Лимит должен быть положительным.");
        }

        var header = new byte[HeaderSize];
        var headerRead = await ReadUpToAsync(stream, header, cancellationToken).ConfigureAwait(false);
        if (headerRead == 0)
        {
            return null;
        }

        if (headerRead < HeaderSize)
        {
            throw new EndOfStreamException("Соединение закрыто посреди заголовка IPC-сообщения.");
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > maxMessageBytes)
        {
            throw new InvalidDataException(
                $"Некорректный размер IPC-сообщения: {length} (допустимо от 1 до {maxMessageBytes}).");
        }

        var payload = new byte[length];
        var payloadRead = await ReadUpToAsync(stream, payload, cancellationToken).ConfigureAwait(false);
        if (payloadRead < length)
        {
            throw new EndOfStreamException("Соединение закрыто посреди тела IPC-сообщения.");
        }

        return payload;
    }

    private static async Task<int> ReadUpToAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
