using System.Windows.Input;

namespace TimeGuard.App.Core.Commands;

/// <summary>
/// Асинхронная команда без параметра: не запускает выполнение повторно, пока идёт
/// предыдущее, и не даёт исключению уронить UI-поток. Возвращаемая задача
/// <see cref="ExecuteAsync"/> наблюдаема и завершается без исключения.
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

    /// <summary>Выполняет команду асинхронно; результат можно дождаться в тестах и вызывающем коде.</summary>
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
            // Отмена пользователем или остановкой приложения — штатный сценарий.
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

    public void RaiseCanExecuteChanged()
    {
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    private void NotifyError(Exception exception)
    {
        if (_onError is null)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: необработанная ошибка команды: {exception}");
            return;
        }

        try
        {
            _onError(exception);
        }
        catch (Exception handlerException)
        {
            System.Diagnostics.Debug.WriteLine(
                $"TimeGuard: обработчик ошибки команды упал: {handlerException}");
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
                $"TimeGuard: ошибка подписчика CanExecuteChanged: {exception}");
        }
    }
}
