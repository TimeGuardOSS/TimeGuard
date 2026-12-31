namespace TimeGuard.Setup.Core.Installation;

/// <summary>Описание этапа с человекочитаемым заголовком для мастера.</summary>
public sealed record SetupStepDefinition(SetupStepKind Kind, string Title);

/// <summary>Событие прогресса установки/удаления для UI и тестов.</summary>
public sealed record SetupProgressEvent(
    SetupStepKind Step,
    SetupStepStatus Status,
    double StepFraction,
    double OverallProgress,
    string? Detail)
{
    public static SetupProgressEvent ForStep(
        SetupStepKind step,
        SetupStepStatus status,
        double stepFraction,
        double overallProgress,
        string? detail = null) =>
        new(step, status, Math.Clamp(stepFraction, 0, 1), Math.Clamp(overallProgress, 0, 1), detail);
}

/// <summary>
/// Синхронный адаптер <see cref="IProgress{T}"/>: в отличие от <see cref="Progress{T}"/>,
/// не перепланирует вызовы через SynchronizationContext, поэтому порядок событий
/// детерминирован и в UI, и в тестах.
/// </summary>
public sealed class InlineProgress<T> : IProgress<T>
{
    private readonly Action<T> _handler;

    public InlineProgress(Action<T> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public void Report(T value) => _handler(value);
}

/// <summary>Упорядоченные этапы установки и удаления.</summary>
public static class SetupSteps
{
    public static IReadOnlyList<SetupStepDefinition> Installation { get; } =
    [
        new(SetupStepKind.ExtractPayload, "Распаковка и проверка файлов"),
        new(SetupStepKind.PrepareExisting, "Подготовка существующей установки"),
        new(SetupStepKind.CopyFiles, "Копирование файлов"),
        new(SetupStepKind.ApplyAcl, "Настройка прав доступа"),
        new(SetupStepKind.RegisterService, "Регистрация службы"),
        new(SetupStepKind.StartService, "Запуск службы"),
        new(SetupStepKind.CreateShortcuts, "Создание ярлыков"),
        new(SetupStepKind.RegisterUninstall, "Регистрация в списке приложений"),
        new(SetupStepKind.SetPin, "Установка PIN"),
    ];

    public static IReadOnlyList<SetupStepDefinition> Uninstallation { get; } =
    [
        new(SetupStepKind.StopService, "Остановка службы"),
        new(SetupStepKind.DeleteService, "Удаление службы"),
        new(SetupStepKind.StopAgents, "Завершение процессов агента"),
        new(SetupStepKind.RemoveShortcuts, "Удаление ярлыков"),
        new(SetupStepKind.RemoveUninstallEntry, "Удаление записи из списка приложений"),
        new(SetupStepKind.RemoveData, "Удаление данных и настроек"),
        new(SetupStepKind.ScheduleFileCleanup, "Удаление файлов программы"),
    ];
}
