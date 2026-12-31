namespace TimeGuard.App.Core.Services;

/// <summary>Заглушка открытия ссылок, если UI не передал платформенную реализацию.</summary>
internal sealed class UnavailableExternalLinkService : IExternalLinkService
{
    public bool TryOpen(string url) =>
        throw new NotSupportedException("Открытие внешних ссылок недоступно.");
}
