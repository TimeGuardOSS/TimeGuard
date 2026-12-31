using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace TimeGuard.Setup.Core.ViewModels;

/// <summary>Базовый класс ViewModel установщика без зависимости от WPF.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(
        ref T field,
        T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

/// <summary>Синхронная команда мастера установки.</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            _execute();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Асинхронная команда без параметра: не запускает выполнение повторно, пока идёт
/// предыдущее, и передаёт ошибку обработчику без падения UI-потока.
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private readonly Action<Exception>? _onError;
    private bool _isExecuting;

    public AsyncRelayCommand(
        Func<Task> execute,
        Func<bool>? canExecute = null,
        Action<Exception>? onError = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
        _onError = onError;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsExecuting => _isExecuting;

    public bool CanExecute(object? parameter) => !_isExecuting && (_canExecute?.Invoke() ?? true);

    public void Execute(object? parameter)
    {
        // ICommand синхронный: запускаем наблюдаемую задачу, которая сама
        // обрабатывает отмену и ошибки и не выбрасывает исключений наружу.
        _ = ExecuteAsync(parameter);
    }

    /// <summary>Выполняет команду асинхронно; результат можно дождаться в тестах.</summary>
    public async Task ExecuteAsync(object? parameter)
    {
        var started = false;
        try
        {
            if (!CanExecute(parameter))
            {
                return;
            }

            _isExecuting = true;
            started = true;
            RaiseCanExecuteChanged();
            await _execute().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Отмена — штатный сценарий.
        }
        catch (Exception ex)
        {
            NotifyError(ex);
        }
        finally
        {
            if (started)
            {
                _isExecuting = false;
                RaiseCanExecuteChangedSafely();
            }
        }
    }

    private void NotifyError(Exception exception)
    {
        if (_onError is null)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard Setup: необработанная ошибка команды: {exception}");
            return;
        }

        try
        {
            _onError(exception);
        }
        catch (Exception handlerException)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard Setup: обработчик ошибки команды упал: {handlerException}");
        }
    }

    private void RaiseCanExecuteChangedSafely()
    {
        try
        {
            RaiseCanExecuteChanged();
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard Setup: ошибка подписчика CanExecuteChanged: {exception}");
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
