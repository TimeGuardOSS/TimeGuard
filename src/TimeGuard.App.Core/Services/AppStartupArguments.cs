namespace TimeGuard.App.Core.Services;

/// <summary>
/// Разбор аргументов командной строки приложения. Неизвестные аргументы
/// игнорируются, чтобы запуск агента не зависел от лишних параметров оболочки.
/// </summary>
public sealed class AppStartupArguments
{
    public const string SettingsOption = "--settings";

    private AppStartupArguments(AppStartupMode mode)
    {
        Mode = mode;
    }

    public AppStartupMode Mode { get; }

    public static AppStartupArguments Parse(IEnumerable<string>? arguments)
    {
        var mode = AppStartupMode.Agent;
        if (arguments is not null)
        {
            foreach (var argument in arguments)
            {
                if (string.Equals(argument, SettingsOption, StringComparison.OrdinalIgnoreCase))
                {
                    mode = AppStartupMode.Settings;
                }
            }
        }

        return new AppStartupArguments(mode);
    }
}
