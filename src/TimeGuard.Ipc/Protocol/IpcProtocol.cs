namespace TimeGuard.Ipc;

/// <summary>Общие параметры протокола именованного канала TimeGuard.</summary>
public static class IpcProtocol
{
    /// <summary>Имя именованного канала по умолчанию (без префикса \\.\pipe\).</summary>
    public const string DefaultPipeName = "TimeGuard.Service";

    /// <summary>Версия протокола запросов и ответов.</summary>
    public const int Version = 1;

    /// <summary>Максимальный размер одного JSON-сообщения в байтах.</summary>
    public const int MaxMessageBytes = 1024 * 1024;

    /// <summary>Максимальное число одновременных экземпляров серверного канала.</summary>
    public const int MaxServerInstances = 8;
}
