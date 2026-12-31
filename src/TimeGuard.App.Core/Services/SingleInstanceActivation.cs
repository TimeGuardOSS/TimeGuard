using System;
using System.Threading;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Канал активации уже запущенного агента в текущей сессии. Второй экземпляр
/// с параметром <c>--settings</c> не показывает бесполезное сообщение «уже запущен»,
/// а подаёт сигнал основному процессу, который открывает настройки и заново
/// регистрирует значок в трее. Имя события, как и у мьютекса, локально для сессии Windows.
/// </summary>
public sealed class SingleInstanceActivation : IDisposable
{
    private readonly EventWaitHandle _signal;
    private RegisteredWaitHandle? _registration;
    private int _listening;
    private int _disposed;

    private SingleInstanceActivation(EventWaitHandle signal)
    {
        _signal = signal;
    }

    /// <summary>Имя события активации для конкретной сессии Windows.</summary>
    public static string GetSessionName(int sessionId) =>
        $@"Local\TimeGuard.App.Activate.{sessionId}";

    public static SingleInstanceActivation Create(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Имя события активации не может быть пустым.", nameof(name));
        }

        return new SingleInstanceActivation(
            new EventWaitHandle(
                initialState: false,
                EventResetMode.AutoReset,
                name));
    }

    public static SingleInstanceActivation CreateForSession(int sessionId) =>
        Create(GetSessionName(sessionId));

    /// <summary>
    /// Подаёт сигнал уже работающему агенту сессии, если его канал активации
    /// создан. Возвращает <c>false</c>, когда основной экземпляр ещё не успел
    /// создать событие или уже завершился.
    /// </summary>
    public static bool TrySignalExistingForSession(int sessionId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (!EventWaitHandle.TryOpenExisting(GetSessionName(sessionId), out var signal))
        {
            return false;
        }

        try
        {
            signal.Set();
            return true;
        }
        finally
        {
            signal.Dispose();
        }
    }

    /// <summary>Сообщает основному экземпляру, что нужно открыть настройки.</summary>
    public void Signal()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        _signal.Set();
    }

    /// <summary>
    /// Запускает ожидание сигналов. Обработчик вызывается на потоке пула;
    /// вызывающий код сам перенаправляет действие в UI-поток.
    /// </summary>
    public void Listen(Action onActivated)
    {
        ArgumentNullException.ThrowIfNull(onActivated);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _listening, 1) != 0)
        {
            throw new InvalidOperationException("Ожидание активации уже запущено.");
        }

        _registration = ThreadPool.RegisterWaitForSingleObject(
            _signal,
            (_, timedOut) =>
            {
                if (!timedOut && Volatile.Read(ref _disposed) == 0)
                {
                    onActivated();
                }
            },
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: false);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        var registration = Interlocked.Exchange(ref _registration, null);
        registration?.Unregister(null);
        _signal.Dispose();
    }
}
