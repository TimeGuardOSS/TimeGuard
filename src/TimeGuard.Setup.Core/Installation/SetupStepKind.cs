namespace TimeGuard.Setup.Core.Installation;

/// <summary>Этап установки TimeGuard (для отображения прогресса и журнала).</summary>
public enum SetupStepKind
{
    ExtractPayload,
    PrepareExisting,
    CopyFiles,
    ApplyAcl,
    RegisterService,
    StartService,
    CreateShortcuts,
    RegisterUninstall,
    SetPin,
    StopService,
    DeleteService,
    StopAgents,
    RemoveShortcuts,
    RemoveUninstallEntry,
    RemoveData,
    ScheduleFileCleanup,
}

/// <summary>Состояние этапа установки/удаления.</summary>
public enum SetupStepStatus
{
    Pending,
    Running,
    Succeeded,
    Warning,
    Failed,
    Skipped,
}
