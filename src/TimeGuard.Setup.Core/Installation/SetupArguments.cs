namespace TimeGuard.Setup.Core.Installation;

/// <summary>Параметры командной строки установщика.</summary>
public sealed record InstallerArguments(bool Quiet, bool DesktopShortcut)
{
    public const string Usage = "TimeGuardSetup.exe [--quiet] [--desktop-shortcut]";

    public static ArgumentParseResult<InstallerArguments> Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var quiet = false;
        var desktopShortcut = false;
        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--quiet":
                case "/quiet":
                    quiet = true;
                    break;
                case "--desktop-shortcut":
                    desktopShortcut = true;
                    break;
                default:
                    return ArgumentParseResult<InstallerArguments>.Fail($"Неизвестный параметр: «{arg}». {Usage}");
            }
        }

        return ArgumentParseResult<InstallerArguments>.Ok(new InstallerArguments(quiet, desktopShortcut));
    }
}

/// <summary>Параметры командной строки деинсталлятора.</summary>
public sealed record UninstallerArguments(bool Quiet, bool KeepData, bool RemoveData)
{
    public const string Usage = "TimeGuardUninstall.exe [--quiet] [--keep-data | --remove-data]";

    public bool? RemoveDataChoice => RemoveData ? true : KeepData ? false : null;

    public static ArgumentParseResult<UninstallerArguments> Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var quiet = false;
        var keepData = false;
        var removeData = false;
        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--quiet":
                case "/quiet":
                    quiet = true;
                    break;
                case "--keep-data":
                    keepData = true;
                    break;
                case "--remove-data":
                    removeData = true;
                    break;
                default:
                    return ArgumentParseResult<UninstallerArguments>.Fail($"Неизвестный параметр: «{arg}». {Usage}");
            }
        }

        if (keepData && removeData)
        {
            return ArgumentParseResult<UninstallerArguments>.Fail(
                "Нельзя одновременно указывать --keep-data и --remove-data.");
        }

        if (quiet && removeData == keepData)
        {
            return ArgumentParseResult<UninstallerArguments>.Fail(
                "В тихом режиме укажите --keep-data или --remove-data.");
        }

        return ArgumentParseResult<UninstallerArguments>.Ok(
            new UninstallerArguments(quiet, keepData, removeData));
    }
}

/// <summary>Результат разбора аргументов: параметры либо понятная ошибка.</summary>
public sealed record ArgumentParseResult<T>(bool Succeeded, T? Value, string? ErrorMessage)
    where T : class
{
    public static ArgumentParseResult<T> Ok(T value) => new(true, value, null);

    public static ArgumentParseResult<T> Fail(string message) => new(false, null, message);
}
