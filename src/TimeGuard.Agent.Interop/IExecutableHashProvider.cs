namespace TimeGuard.Agent.Interop;

/// <summary>
/// Изолированный расчёт SHA-256 исполняемого файла. Позволяет подменять чтение
/// файла в тестах и не смешивать его с вызовами Windows API.
/// </summary>
internal interface IExecutableHashProvider
{
    /// <summary>SHA-256 файла в нижнем регистре или null, если файл недоступен.</summary>
    string? TryComputeSha256(string executablePath);
}
