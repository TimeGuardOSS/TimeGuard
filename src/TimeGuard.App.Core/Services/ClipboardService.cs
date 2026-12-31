namespace TimeGuard.App.Core.Services;

/// <summary>
/// Копирование текста в системный буфер обмена. WPF-реализация работает через
/// <c>System.Windows.Clipboard</c>, в тестах подменяется fake-сервисом.
/// </summary>
public interface IClipboardService
{
    void SetText(string text);
}
