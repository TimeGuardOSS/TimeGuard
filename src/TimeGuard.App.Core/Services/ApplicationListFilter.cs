using TimeGuard.App.Core.ViewModels;

namespace TimeGuard.App.Core.Services;

/// <summary>
/// Фильтрация, сортировка и сборка списка приложений настроек: скрывает системные
/// компоненты, если они не включены, строит вложенные строки помощников под
/// родителем, ищет по имени/пути и укладывает ограничиваемые строки раньше
/// безлимитных. Не зависит от WPF и IPC.
/// </summary>
internal static class ApplicationListFilter
{
    public static ApplicationListResult Apply(
        IReadOnlyList<ApplicationItemViewModel> loadedApplications,
        bool showSystemApplications,
        string? searchText,
        ApplicationSortMode sortMode,
        IReadOnlySet<string>? expandedPaths = null,
        IReadOnlySet<string>? collapsedPaths = null)
    {
        ArgumentNullException.ThrowIfNull(loadedApplications);

        var query = searchText?.Trim() ?? string.Empty;
        var byPath = new Dictionary<string, ApplicationItemViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in loadedApplications)
        {
            item.SetTreeState(isChild: false, childrenCount: 0, isExpanded: false);
            byPath.TryAdd(item.Path, item);
        }

        var parentByChild = BuildParentLinks(loadedApplications, byPath);
        var visibleByItem = new Dictionary<ApplicationItemViewModel, bool>();
        var hiddenCount = 0;
        foreach (var item in loadedApplications)
        {
            var visible = showSystemApplications || !item.IsSystemApplication;
            visibleByItem[item] = visible;
            if (!visible)
            {
                hiddenCount++;
            }
        }

        bool Matches(ApplicationItemViewModel item) =>
            query.Length == 0
            || item.FileName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Path.Contains(query, StringComparison.OrdinalIgnoreCase);

        var childrenByParent = new Dictionary<string, List<ApplicationItemViewModel>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in loadedApplications)
        {
            if (!parentByChild.TryGetValue(item.Path, out var parent)
                || !visibleByItem[item]
                || !visibleByItem[parent])
            {
                continue;
            }

            if (!childrenByParent.TryGetValue(parent.Path, out var children))
            {
                children = [];
                childrenByParent[parent.Path] = children;
            }

            children.Add(item);
        }

        var topLevel = new List<ApplicationItemViewModel>();
        foreach (var item in loadedApplications)
        {
            if (!visibleByItem[item])
            {
                continue;
            }

            var hasVisibleParent = parentByChild.TryGetValue(item.Path, out var parent)
                                   && visibleByItem[parent];
            if (hasVisibleParent)
            {
                continue;
            }

            if (query.Length > 0 && !Matches(item) && !HasMatchingVisibleChild(item, childrenByParent, Matches))
            {
                continue;
            }

            // Если системный родитель скрыт, его видимые потомки становятся верхнеуровневыми.
            if (parentByChild.TryGetValue(item.Path, out parent)
                && !visibleByItem[parent]
                && query.Length > 0
                && !Matches(item))
            {
                continue;
            }

            topLevel.Add(item);
        }

        var limited = new List<ApplicationItemViewModel>();
        var unlimited = new List<ApplicationItemViewModel>();
        foreach (var item in topLevel)
        {
            (item.IsUnlimited ? unlimited : limited).Add(item);
        }

        var ordered = new List<ApplicationItemViewModel>(loadedApplications.Count);
        AppendGroup(ordered, limited, sortMode, childrenByParent, query, expandedPaths, collapsedPaths, Matches);
        AppendGroup(ordered, unlimited, sortMode, childrenByParent, query, expandedPaths, collapsedPaths, Matches);
        return new ApplicationListResult(ordered, hiddenCount);
    }

    private static Dictionary<string, ApplicationItemViewModel> BuildParentLinks(
        IReadOnlyList<ApplicationItemViewModel> loadedApplications,
        IReadOnlyDictionary<string, ApplicationItemViewModel> byPath)
    {
        var links = new Dictionary<string, ApplicationItemViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in loadedApplications)
        {
            if (!item.IsInherited
                || string.IsNullOrWhiteSpace(item.InheritedFromPath)
                || !byPath.TryGetValue(item.InheritedFromPath, out var parent)
                || ReferenceEquals(parent, item)
                || parent.IsInherited)
            {
                continue;
            }

            links[item.Path] = parent;
        }

        return links;
    }

    private static bool HasMatchingVisibleChild(
        ApplicationItemViewModel parent,
        IReadOnlyDictionary<string, List<ApplicationItemViewModel>> childrenByParent,
        Func<ApplicationItemViewModel, bool> matches) =>
        childrenByParent.TryGetValue(parent.Path, out var children)
        && children.Any(matches);

    private static void AppendGroup(
        List<ApplicationItemViewModel> result,
        IEnumerable<ApplicationItemViewModel> items,
        ApplicationSortMode sortMode,
        IReadOnlyDictionary<string, List<ApplicationItemViewModel>> childrenByParent,
        string query,
        IReadOnlySet<string>? expandedPaths,
        IReadOnlySet<string>? collapsedPaths,
        Func<ApplicationItemViewModel, bool> matches)
    {
        foreach (var item in Sort(items, sortMode))
        {
            var children = childrenByParent.TryGetValue(item.Path, out var allChildren)
                ? allChildren.Where(matches).ToList()
                : [];
            var sortedChildren = Sort(children, sortMode).ToList();
            var matchingChildExpands = query.Length > 0 && sortedChildren.Count > 0;
            var isExpanded = expandedPaths?.Contains(item.Path) == true
                             || (matchingChildExpands && collapsedPaths?.Contains(item.Path) != true);
            item.SetTreeState(isChild: false, sortedChildren.Count, isExpanded);
            result.Add(item);

            if (!isExpanded)
            {
                continue;
            }

            foreach (var child in sortedChildren)
            {
                child.SetTreeState(isChild: true, childrenCount: 0, isExpanded: false);
                result.Add(child);
            }
        }
    }

    private static IEnumerable<ApplicationItemViewModel> Sort(
        IEnumerable<ApplicationItemViewModel> items,
        ApplicationSortMode mode)
    {
        return mode switch
        {
            ApplicationSortMode.Name => items
                .OrderBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase),
            ApplicationSortMode.LastSeen => items
                .OrderBy(item => item.LastSeenUtc.HasValue ? 0 : 1)
                .ThenByDescending(item => item.LastSeenUtc)
                .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase),
            _ => items,
        };
    }
}

/// <summary>Результат фильтрации списка приложений и число скрытых системных строк.</summary>
internal sealed record ApplicationListResult(
    IReadOnlyList<ApplicationItemViewModel> Items,
    int HiddenCount);
