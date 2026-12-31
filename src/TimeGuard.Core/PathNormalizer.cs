using System.Text;

namespace TimeGuard.Core;

/// <summary>
/// Нормализация путей Windows для сравнения правил. Работает одинаково на Linux и Windows:
/// раскрывает %SystemRoot% и %windir%, приводит разделители к '\', убирает лишние
/// разделители, разрешает '.' и '..', удаляет префиксы \\?\ и \??\ и переводит в верхний регистр.
/// Короткие имена 8.3, символические ссылки и junctions не раскрываются.
/// </summary>
public static class PathNormalizer
{
    public static string Normalize(string path, string systemRoot = TimeGuardSettings.DefaultSystemRoot)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Путь не может быть пустым.", nameof(path));
        }

        var value = path.Trim();
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1].Trim();
        }

        if (value.Length == 0)
        {
            throw new ArgumentException("Путь не может быть пустым.", nameof(path));
        }

        var root = NormalizeRoot(systemRoot);
        value = ExpandVariable(value, "%SystemRoot%", root);
        value = ExpandVariable(value, "%windir%", root);
        value = value.Replace('/', '\\');

        if (value.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            value = @"\\" + value[8..];
        }
        else if (value.StartsWith(@"\??\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            value = @"\\" + value[8..];
        }
        else if (value.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            value = value[4..];
        }
        else if (value.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            value = value[4..];
        }

        if (value.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // UNC-путь: \\сервер\ресурс\...
            var parts = value[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                throw new ArgumentException(
                    "UNC-путь должен содержать имя сервера и общего ресурса.", nameof(path));
            }

            var uncSegments = new List<string>();
            for (var i = 2; i < parts.Length; i++)
            {
                PushSegment(uncSegments, parts[i]);
            }

            var unc = new StringBuilder();
            unc.Append(@"\\").Append(parts[0].ToUpperInvariant()).Append('\\').Append(parts[1].ToUpperInvariant());
            foreach (var segment in uncSegments)
            {
                unc.Append('\\').Append(segment);
            }

            return unc.ToString();
        }

        string drive;
        string remainder;
        if (value.Length >= 2 && char.IsAsciiLetter(value[0]) && value[1] == ':')
        {
            drive = char.ToUpperInvariant(value[0]) + ":";
            remainder = value[2..];
        }
        else if (value.StartsWith('\\'))
        {
            // Путь от корня текущего диска: \Windows\... — используем диск из SystemRoot.
            drive = GetDriveFromRoot(root);
            remainder = value;
        }
        else
        {
            throw new ArgumentException(
                "Путь должен быть абсолютным (например, C:\\Program Files\\App\\app.exe).", nameof(path));
        }

        var segments = new List<string>();
        foreach (var part in remainder.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            PushSegment(segments, part);
        }

        var result = new StringBuilder(drive).Append('\\');
        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0)
            {
                result.Append('\\');
            }

            result.Append(segments[i]);
        }

        return result.ToString();
    }

    private static string NormalizeRoot(string systemRoot)
    {
        if (string.IsNullOrWhiteSpace(systemRoot))
        {
            throw new ArgumentException("SystemRoot не может быть пустым.", nameof(systemRoot));
        }

        var root = systemRoot.Trim();
        if (root.Length >= 2 && root[0] == '"' && root[^1] == '"')
        {
            root = root[1..^1].Trim();
        }

        root = root.Replace('/', '\\').TrimEnd('\\');
        if (root.Length == 0)
        {
            throw new ArgumentException("SystemRoot не может быть пустым.", nameof(systemRoot));
        }

        return root;
    }

    private static string GetDriveFromRoot(string root)
    {
        if (root.Length >= 2 && char.IsAsciiLetter(root[0]) && root[1] == ':')
        {
            return char.ToUpperInvariant(root[0]) + ":";
        }

        return "C:";
    }

    private static string ExpandVariable(string value, string variable, string replacement)
    {
        var index = value.IndexOf(variable, StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            value = string.Concat(value.AsSpan(0, index), replacement, value.AsSpan(index + variable.Length));
            index = value.IndexOf(variable, index + replacement.Length, StringComparison.OrdinalIgnoreCase);
        }

        return value;
    }

    private static void PushSegment(List<string> stack, string segment)
    {
        if (segment.Length == 0 || segment == ".")
        {
            return;
        }

        if (segment == "..")
        {
            if (stack.Count > 0)
            {
                stack.RemoveAt(stack.Count - 1);
            }

            return;
        }

        stack.Add(segment.ToUpperInvariant());
    }
}
