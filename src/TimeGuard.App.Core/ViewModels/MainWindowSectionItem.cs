namespace TimeGuard.App.Core.ViewModels;

/// <summary>
/// Пункт боковой навигации главного окна: раздел, его заголовок и признак
/// защиты PIN в сессии ребёнка.
/// </summary>
public sealed record MainWindowSectionItem(
    MainWindowSection Section,
    string Title,
    bool IsProtected)
{
    /// <summary>Заголовок для списка навигации и доступного имени элемента.</summary>
    public override string ToString() => Title;
}
