using TimeGuard.Core;
using TimeGuard.Service.Storage;

namespace TimeGuard.Service.Tests.Scheduling;

/// <summary>
/// Обёртка над хранилищем состояния для проверки расписания сохранений: считает вызовы
/// записи и может несколько первых раз завершиться ошибкой ввода-вывода.
/// </summary>
internal sealed class CountingStateStore : IStateStore
{
    private readonly IStateStore _inner;

    public CountingStateStore(IStateStore inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    }

    public int SaveCalls { get; private set; }

    public int FailuresRemaining { get; set; }

    public string FilePath => _inner.FilePath;

    public StorageLoadResult<TimeGuardState> LoadOrCreate() => _inner.LoadOrCreate();

    public void Save(TimeGuardState state)
    {
        SaveCalls++;
        if (FailuresRemaining > 0)
        {
            FailuresRemaining--;
            throw new IOException("disk failure");
        }

        _inner.Save(state);
    }
}
