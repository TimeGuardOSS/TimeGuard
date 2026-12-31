using TimeGuard.Core;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>Вариант режима наследования безлимита дочерними процессами для UI.</summary>
public sealed record ChildInheritanceOption(ChildInheritanceMode Mode, string Name);
