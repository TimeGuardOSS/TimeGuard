using System;
using System.ComponentModel;
using System.Windows;
using TimeGuard.App.Core.ViewModels;

namespace TimeGuard.App.Views;

/// <summary>
/// Главное окно TimeGuard. Вся логика находится в ViewModel и сервисах;
/// code-behind только подтверждает закрытие с несохранёнными лимитами.
/// </summary>
public partial class MainWindow : Window
{
    private const double DesiredWidth = 1060;
    private const double DesiredHeight = 700;
    private const double WorkAreaMargin = 32;

    public MainWindow()
    {
        InitializeComponent();
        Icon = Services.AppIconProvider.GetWindowIcon();
        FitToWorkArea();
    }

    private void FitToWorkArea()
    {
        // На масштабе 150% и выше логические размеры экрана меньше окна по умолчанию,
        // поэтому ограничиваем стартовый размер рабочей областью и не вылезаем за экран.
        var workArea = SystemParameters.WorkArea;
        if (workArea.Width <= 0 || workArea.Height <= 0)
        {
            return;
        }

        Width = Math.Max(MinWidth, Math.Min(DesiredWidth, workArea.Width - WorkAreaMargin));
        Height = Math.Max(MinHeight, Math.Min(DesiredHeight, workArea.Height - WorkAreaMargin));
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel
            && !viewModel.ConfirmDiscardLimitsChanges(
                "В разделе «Лимиты» есть несохранённые изменения. Закрыть окно без сохранения?"))
        {
            e.Cancel = true;
        }
    }
}
