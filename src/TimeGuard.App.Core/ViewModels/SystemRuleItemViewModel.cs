using TimeGuard.App.Core.Formatting;
using TimeGuard.Core;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>Системное правило по умолчанию (только для чтения в окне настроек).</summary>
public sealed class SystemRuleItemViewModel
{
    public SystemRuleItemViewModel(string path, object? icon = null)
    {
        Path = path;
        FileName = AgentFormatting.GetFileName(path);
        Icon = icon;
    }

    public string Path { get; }

    public string FileName { get; }

    /// <summary>Готовый значок приложения для привязки Image.Source (в WPF — ImageSource).</summary>
    public object? Icon { get; }

    public string StatusText => AgentFormatting.GetAppStatusText(AppStatus.Unlimited);
}
