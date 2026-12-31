using System;
using System.Windows;
using System.Windows.Threading;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.App.Services;

namespace TimeGuard.App.Views;

/// <summary>
/// Модальный диалог «Добавить время»: выбор минут и встроенный ввод PIN
/// (для ребёнка). Code-behind только передаёт фокус и закрывает окно после
/// успешного добавления времени.
/// </summary>
public partial class ExtraTimeDialogWindow : Window
{
    private readonly ExtraTimeDialogViewModel _viewModel;

    public ExtraTimeDialogWindow(ExtraTimeDialogViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        DataContext = _viewModel;
        Icon = AppIconProvider.GetWindowIcon();
        _viewModel.CloseRequested += OnCloseRequested;
        Closed += (_, _) =>
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            _viewModel.Dispose();
        };
        Loaded += (_, _) => FocusMinutes();
    }

    private void OnCloseRequested()
    {
        Close();
    }

    private void OnShowPinChanged(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(FocusPin), DispatcherPriority.Input);
    }

    private void FocusMinutes()
    {
        MinutesTextBox.Focus();
        MinutesTextBox.SelectAll();
    }

    private void FocusPin()
    {
        if (!_viewModel.Form.RequiresPin)
        {
            return;
        }

        if (_viewModel.Form.ShowPin)
        {
            PinTextBox.Focus();
            PinTextBox.CaretIndex = PinTextBox.Text.Length;
            return;
        }

        PinPasswordBox.Focus();
    }
}
