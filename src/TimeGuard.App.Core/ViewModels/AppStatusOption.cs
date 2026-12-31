using TimeGuard.Core;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>Вариант статуса для выбора при добавлении приложения.</summary>
public sealed record AppStatusOption(AppStatus Status, string Name);
