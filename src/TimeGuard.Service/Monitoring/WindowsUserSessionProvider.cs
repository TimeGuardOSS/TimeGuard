using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using TimeGuard.Core;
using TimeGuard.Service.Logging;
using TimeGuard.Windows;

namespace TimeGuard.Service.Monitoring;

/// <summary>
/// Windows-реализация перечисления пользовательских сессий и определения администратора.
/// Возвращает активные и отключённые сессии с вошедшим пользователем; сессия 0
/// (службы) и служебные состояния пропускаются. Сведения об учётной записи сессии
/// кешируются на ограниченное время и сбрасываются при изменении списка сессий,
/// чтобы не запрашивать токен и группы пользователя на каждом тике мониторинга.
/// Требует проверки на Windows VM.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsUserSessionProvider : IUserSessionProvider
{
    public static readonly TimeSpan DefaultAccountCacheDuration = TimeSpan.FromSeconds(30);

    private readonly IWindowsSessionApi _api;
    private readonly ILogger<WindowsUserSessionProvider>? _logger;
    private readonly LogThrottle _logThrottle;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _accountCacheDuration;
    private readonly object _cacheSync = new();
    private readonly Dictionary<int, CachedAccount> _accountCache = new();
    private RawWindowsSession[] _lastSessions = [];
    private long _cacheGeneration;

    public WindowsUserSessionProvider(ILogger<WindowsUserSessionProvider>? logger = null)
        : this(new WindowsSessionApi(), logger)
    {
    }

    internal WindowsUserSessionProvider(
        IWindowsSessionApi api,
        ILogger<WindowsUserSessionProvider>? logger = null,
        TimeProvider? timeProvider = null,
        TimeSpan? warningInterval = null,
        TimeSpan? accountCacheDuration = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _accountCacheDuration = accountCacheDuration ?? DefaultAccountCacheDuration;
        if (_accountCacheDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(accountCacheDuration),
                _accountCacheDuration,
                "Время кеширования учётной записи сессии должно быть положительным.");
        }

        _logThrottle = new LogThrottle(warningInterval, _timeProvider);
    }

    public IReadOnlyList<UserSessionInfo> GetSessions()
    {
        var result = new List<UserSessionInfo>();
        var seenSessionIds = new HashSet<int>();
        var rawSessions = _api.EnumerateSessions() ?? [];
        UpdateSessionSnapshot(rawSessions);
        var now = _timeProvider.GetUtcNow();

        foreach (var raw in rawSessions)
        {
            if (raw.SessionId <= 0 || !seenSessionIds.Add(raw.SessionId))
            {
                continue;
            }

            var isInteractive = raw.State == WindowsSessionNativeMethods.WtsActive;
            if (!isInteractive && raw.State != WindowsSessionNativeMethods.WtsDisconnected)
            {
                continue;
            }

            var account = GetOrResolveAccount(raw, now);
            if (account is null || string.IsNullOrWhiteSpace(account.UserName))
            {
                continue;
            }

            result.Add(new UserSessionInfo(
                raw.SessionId,
                account.UserName,
                account.IsAdministrator,
                isInteractive,
                account.Sid));
        }

        result.Sort((left, right) => left.SessionId.CompareTo(right.SessionId));
        return result;
    }

    private void UpdateSessionSnapshot(IReadOnlyList<RawWindowsSession> rawSessions)
    {
        lock (_cacheSync)
        {
            if (rawSessions.Count == _lastSessions.Length)
            {
                var same = true;
                for (var index = 0; index < _lastSessions.Length; index++)
                {
                    if (!_lastSessions[index].Equals(rawSessions[index]))
                    {
                        same = false;
                        break;
                    }
                }

                if (same)
                {
                    return;
                }
            }

            _lastSessions = [.. rawSessions];
            _accountCache.Clear();
            _cacheGeneration++;
        }
    }

    private WindowsSessionAccount? GetOrResolveAccount(RawWindowsSession raw, DateTimeOffset now)
    {
        long generation;
        lock (_cacheSync)
        {
            generation = _cacheGeneration;
            if (_accountCache.TryGetValue(raw.SessionId, out var cached) && IsFresh(cached, now))
            {
                return cached.Account;
            }
        }

        var account = _api.TryGetAccount(raw.SessionId);
        if (account is null || string.IsNullOrWhiteSpace(account.UserName))
        {
            LogAccountUnavailable(raw);
            account = null;
        }

        lock (_cacheSync)
        {
            // Если список сессий успел измениться, не сохраняем устаревший результат.
            if (_cacheGeneration == generation)
            {
                _accountCache[raw.SessionId] = new CachedAccount(account, now);
            }
        }

        return account;
    }

    private bool IsFresh(CachedAccount cached, DateTimeOffset now)
    {
        var elapsed = now - cached.CachedAtUtc;
        return elapsed >= TimeSpan.Zero && elapsed < _accountCacheDuration;
    }

    private void LogAccountUnavailable(RawWindowsSession raw)
    {
        if (_logger is not null && _logThrottle.ShouldLog($"session:{raw.SessionId}"))
        {
            _logger.LogWarning(
                "Сессия {SessionId} ({WinStation}) пропущена: учётная запись не определена.",
                raw.SessionId,
                raw.WinStationName);
        }
    }

    private readonly record struct CachedAccount(
        WindowsSessionAccount? Account,
        DateTimeOffset CachedAtUtc);
}
