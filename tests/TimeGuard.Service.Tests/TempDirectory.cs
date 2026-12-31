namespace TimeGuard.Service.Tests;

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Root = Path.Combine(
            Path.GetTempPath(),
            "TimeGuard.Service.Tests",
            Guid.NewGuid().ToString("N"));
    }

    public string Root { get; }

    public string GetPath(params string[] parts)
    {
        var allParts = new string[parts.Length + 1];
        allParts[0] = Root;
        parts.CopyTo(allParts, 1);
        return Path.Combine(allParts);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
            // Временный каталог мог остаться заблокированным — это не ошибка теста.
        }
        catch (UnauthorizedAccessException)
        {
            // То же самое для прав доступа.
        }
    }
}
