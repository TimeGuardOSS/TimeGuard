namespace TimeGuard.Core;

/// <summary>
/// Режим наследования статуса «безлимит» дочерними процессами безлимитного приложения.
/// Допустим только для правил со статусом <see cref="AppStatus.Unlimited"/>.
/// </summary>
public enum ChildInheritanceMode
{
    /// <summary>Дочерние процессы не наследуют статус и классифицируются по своим правилам.</summary>
    None = 0,

    /// <summary>Наследуют потомки, исполняемые файлы которых лежат в каталоге приложения-источника.</summary>
    SameFolder = 1,

    /// <summary>Наследуют все потомки приложения-источника, пока оно запущено.</summary>
    AllDescendants = 2,
}
