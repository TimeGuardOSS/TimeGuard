using TimeGuard.App.Core.Formatting;
using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Core.ViewModels;

/// <summary>Строка наблюдаемого или недавнего приложения в настройках.</summary>
public sealed class ApplicationItemViewModel : ObservableObject
{
    private bool _isChild;
    private bool _hasChildren;
    private int _childrenCount;
    private bool _isExpanded;

    public ApplicationItemViewModel(
        IpcApplicationSnapshot snapshot,
        bool isSystemDefault,
        object? icon = null,
        bool isSystemApplication = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Path = snapshot.Path;
        FileName = AgentFormatting.GetFileName(snapshot.Path);
        Status = snapshot.Status;
        EffectiveStatus = snapshot.EffectiveStatus == AppStatus.Normal
                          && snapshot.Status != AppStatus.Normal
            ? snapshot.Status
            : snapshot.EffectiveStatus;
        HasOwnRule = snapshot.HasOwnRule || snapshot.Status != AppStatus.Normal;
        ChildInheritance = snapshot.ChildInheritance;
        InheritedFromPath = snapshot.InheritedFromPath;
        IsInherited = !HasOwnRule && !string.IsNullOrWhiteSpace(snapshot.InheritedFromPath);
        IsRunning = snapshot.IsRunning;
        Sha256 = snapshot.Sha256;
        LastSeenUtc = snapshot.LastSeenUtc;
        IsSystemDefault = isSystemDefault;
        IsSystemApplication = isSystemApplication;
        Icon = icon;
    }

    public string Path { get; }

    public string FileName { get; }

    /// <summary>Готовый значок приложения для привязки Image.Source (в WPF — ImageSource).</summary>
    public object? Icon { get; }

    /// <summary>Статус по собственным правилам приложения, без наследования.</summary>
    public AppStatus Status { get; }

    /// <summary>Эффективный статус с учётом наследования от родительского приложения.</summary>
    public AppStatus EffectiveStatus { get; }

    /// <summary>Есть ли у приложения собственное правило (включая исключение Normal).</summary>
    public bool HasOwnRule { get; }

    public ChildInheritanceMode ChildInheritance { get; }

    public string? InheritedFromPath { get; }

    public bool IsInherited { get; }

    public string InheritedFromFileName => IsInherited && InheritedFromPath is not null
        ? AgentFormatting.GetFileName(InheritedFromPath)
        : string.Empty;

    public string InheritedFromText => IsInherited
        ? $"наследует от {InheritedFromFileName}"
        : string.Empty;

    public bool IsUnlimited => EffectiveStatus == AppStatus.Unlimited;

    /// <summary>Заголовок группы для разделения списка в окне настроек.</summary>
    public string GroupTitle => IsUnlimited
        ? "Безлимитные приложения"
        : "Ограничиваемые приложения";

    public string StatusText => AgentFormatting.GetAppStatusText(EffectiveStatus);

    public bool IsRunning { get; }

    public string IsRunningText => IsRunning ? "Да" : "Нет";

    public string? Sha256 { get; }

    public DateTimeOffset? LastSeenUtc { get; }

    public string LastSeenText => LastSeenUtc is null
        ? "—"
        : AgentFormatting.FormatLocalDateTime(LastSeenUtc.Value);

    public bool IsSystemDefault { get; }

    /// <summary>Системный компонент Windows, скрываемый фильтром списка по умолчанию.</summary>
    public bool IsSystemApplication { get; }

    /// <summary>Удалить правило можно и для явного исключения Normal.</summary>
    public bool CanRemoveRule => !IsSystemDefault && HasOwnRule;

    /// <summary>Строка вложена под родительским приложением в текущем списке.</summary>
    public bool IsChild
    {
        get => _isChild;
        private set => SetProperty(ref _isChild, value);
    }

    public bool HasChildren
    {
        get => _hasChildren;
        private set => SetProperty(ref _hasChildren, value);
    }

    public int ChildrenCount
    {
        get => _childrenCount;
        private set => SetProperty(ref _childrenCount, value);
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        private set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                OnPropertyChanged(nameof(ExpandGlyph));
            }
        }
    }

    public string ExpandGlyph => IsExpanded ? "▾" : "▸";

    internal void SetTreeState(bool isChild, int childrenCount, bool isExpanded)
    {
        IsChild = isChild;
        ChildrenCount = childrenCount;
        HasChildren = childrenCount > 0;
        IsExpanded = childrenCount > 0 && isExpanded;
    }
}
