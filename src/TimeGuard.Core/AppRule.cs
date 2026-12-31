using System.Text.Json.Serialization;

namespace TimeGuard.Core;

/// <summary>
/// Правило для приложения. Путь хранится в нормализованном виде (верхний регистр),
/// SHA-256 — в нижнем регистре. Достаточно совпадения пути или хеша;
/// если заданы оба, правило срабатывает при совпадении любого из них.
/// </summary>
public sealed class AppRule
{
    public string? Path { get; set; }

    public string? Sha256 { get; set; }

    public AppStatus Status { get; set; } = AppStatus.Normal;

    /// <summary>
    /// Наследование статуса «безлимит» дочерними процессами. Значение по умолчанию
    /// <see cref="ChildInheritanceMode.None"/> сохраняет прежнее поведение и не пишется в JSON.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ChildInheritanceMode ChildInheritance { get; set; } = ChildInheritanceMode.None;

    /// <summary>Создаёт правило по точному пути (путь нормализуется).</summary>
    public static AppRule CreatePath(
        string path,
        AppStatus status,
        string systemRoot = TimeGuardSettings.DefaultSystemRoot,
        ChildInheritanceMode childInheritance = ChildInheritanceMode.None)
    {
        return new AppRule
        {
            Path = PathNormalizer.Normalize(path, systemRoot),
            Status = status,
            ChildInheritance = childInheritance,
        };
    }

    /// <summary>Создаёт правило по SHA-256 (хеш нормализуется).</summary>
    public static AppRule CreateHash(
        string sha256,
        AppStatus status,
        ChildInheritanceMode childInheritance = ChildInheritanceMode.None)
    {
        return new AppRule
        {
            Sha256 = Sha256Hash.Normalize(sha256),
            Status = status,
            ChildInheritance = childInheritance,
        };
    }
}
