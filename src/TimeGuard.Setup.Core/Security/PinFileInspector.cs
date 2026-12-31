using System.Text.Json;

namespace TimeGuard.Setup.Core.Security;

/// <summary>
/// Определяет, задан ли PIN, по файлу %ProgramData%\TimeGuard\pin.json без чтения хеша.
/// Повреждённый или отсутствующий файл считается «PIN не задан» — служба сама сообщит об ошибке.
/// </summary>
public static class PinFileInspector
{
    public static bool IsPinSet(string pinFilePath)
    {
        if (string.IsNullOrWhiteSpace(pinFilePath) || !File.Exists(pinFilePath))
        {
            return false;
        }

        try
        {
            var json = File.ReadAllText(pinFilePath);
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            return document.RootElement.TryGetProperty("pin", out var pin)
                   && pin.ValueKind == JsonValueKind.Object;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or JsonException)
        {
            return false;
        }
    }
}
