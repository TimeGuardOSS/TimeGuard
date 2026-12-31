namespace TimeGuard.App.Core.Services;

/// <summary>
/// Открытие внешней HTTPS-ссылки (например, deep link Telegram) в оболочке.
/// WPF-реализация передаёт ссылку системному обработчику, в тестах подменяется fake-сервисом.
/// </summary>
public interface IExternalLinkService
{
    /// <summary>Открывает ссылку; возвращает false, если ссылка некорректна или не открылась.</summary>
    bool TryOpen(string url);
}
