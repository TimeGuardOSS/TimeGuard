using System;
using System.Drawing;
using System.Reflection;
using TimeGuard.App.Core.ViewModels;

namespace TimeGuard.App.Tray;

/// <summary>
/// Набор иконок трея «щит + часы» для состояний агента: служба недоступна,
/// обычная работа, предупреждение о малом остатке и исчерпанный лимит.
/// Иконки встроены в сборку; при отсутствии ресурса используется системный щит.
/// </summary>
public sealed class TrayIcons : IDisposable
{
    private const int WarningThresholdMinutes = 10;

    private readonly Icon _unavailable;
    private readonly Icon _normal;
    private readonly Icon _warning;
    private readonly Icon _exhausted;
    private bool _disposed;

    public TrayIcons()
    {
        _unavailable = Load("TimeGuard.App.Assets.TimeGuard-unavailable.ico");
        _normal = Load("TimeGuard.App.Assets.TimeGuard.ico");
        _warning = Load("TimeGuard.App.Assets.TimeGuard-warning.ico");
        _exhausted = Load("TimeGuard.App.Assets.TimeGuard-exhausted.ico");
    }

    public Icon For(AgentStatusViewModel? status)
    {
        if (status is null || !status.HasStatus || !status.IsServiceAvailable)
        {
            return _unavailable;
        }

        if (status.IsExhausted)
        {
            return _exhausted;
        }

        if (status.Remaining <= TimeSpan.FromMinutes(WarningThresholdMinutes))
        {
            return _warning;
        }

        return _normal;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _unavailable.Dispose();
        _normal.Dispose();
        _warning.Dispose();
        _exhausted.Dispose();
    }

    private static Icon Load(string resourceName)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream is not null)
            {
                return new Icon(stream);
            }
        }
        catch (Exception ex)
        {
            // Повреждённый или отсутствующий ресурс — остаётся системный значок.
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: не удалось загрузить значок «{resourceName}»: {ex.Message}");
        }

        return new Icon(SystemIcons.Shield, 32, 32);
    }
}
