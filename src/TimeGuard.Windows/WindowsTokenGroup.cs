namespace TimeGuard.Windows;

/// <summary>
/// Группа токена Windows с атрибутами из нативного TOKEN_GROUPS.
/// В отличие от <c>WindowsIdentity.Groups</c>, включает deny-only группы
/// фильтрованного токена UAC (SE_GROUP_USE_FOR_DENY_ONLY = 0x10).
/// </summary>
internal readonly record struct WindowsTokenGroup(string Sid, uint Attributes);
