namespace TimeGuard.Core;

/// <summary>План принуждения на тике: процессы, которые нужно закрыть, и причины.</summary>
public sealed record EnforcementPlan
{
    public EnforcementPlan(IReadOnlyList<EnforcementTarget> targets)
    {
        Targets = targets ?? throw new ArgumentNullException(nameof(targets));
    }

    public IReadOnlyList<EnforcementTarget> Targets { get; }

    public bool IsEmpty => Targets.Count == 0;
}
