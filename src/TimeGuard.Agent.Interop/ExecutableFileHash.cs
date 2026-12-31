using System.Security.Cryptography;

namespace TimeGuard.Agent.Interop;

/// <summary>
/// Чтение исполняемого файла и вычисление SHA-256. Файловый ввод-вывод вынесен
/// из TimeGuard.Core, чтобы ядро оставалось свободным от доступа к файловой системе.
/// </summary>
internal static class ExecutableFileHash
{
    public static string Compute(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
