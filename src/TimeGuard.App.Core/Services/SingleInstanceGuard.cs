using System.Threading;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Гарантирует единственный экземпляр агента в текущей сессии. На Windows имя
/// с префиксом <c>Local\</c> действует в пространстве имён сессии терминалов,
/// поэтому разные интерактивные сессии не блокируют друг друга.
/// Требует проверки на Windows VM.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private int _disposed;

    private SingleInstanceGuard(Mutex mutex)
    {
        _mutex = mutex;
    }

    /// <summary>Имя мьютекса для конкретной сессии Windows.</summary>
    public static string GetSessionName(int sessionId) =>
        $@"Local\TimeGuard.App.Agent.{sessionId}";

    /// <summary>
    /// Пытается занять мьютекс без ожидания. Возвращает <c>null</c>, если
    /// экземпляр агента в этой сессии уже запущен.
    /// </summary>
    public static SingleInstanceGuard? TryAcquire(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Имя мьютекса не может быть пустым.", nameof(name));
        }

        var mutex = new Mutex(initiallyOwned: false, name);
        bool acquired;
        try
        {
            acquired = mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            // Предыдущий экземпляр аварийно завершился; мьютекс теперь наш.
            acquired = true;
        }

        if (!acquired)
        {
            mutex.Dispose();
            return null;
        }

        return new SingleInstanceGuard(mutex);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Мьютекс уже не принадлежит этому потоку — освобождать нечего.
        }
        finally
        {
            _mutex.Dispose();
        }
    }
}
