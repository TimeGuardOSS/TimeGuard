namespace TimeGuard.App.Core.Services;

/// <summary>Заглушка буфера обмена, если UI не передал платформенную реализацию.</summary>
internal sealed class UnavailableClipboardService : IClipboardService
{
    public void SetText(string text) =>
        throw new NotSupportedException("Буфер обмена недоступен.");
}
