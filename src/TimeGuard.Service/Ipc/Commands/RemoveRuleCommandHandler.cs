using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Configuration;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Удаляет правила, совпадающие с указанным путём и/или SHA-256 (и статусом, если задан).
/// Требуется хотя бы один из критериев путь/SHA-256; отсутствие совпадений — ошибка запроса.
/// </summary>
public sealed class RemoveRuleCommandHandler : IIpcCommandHandler
{
    private readonly ISettingsService _settingsService;
    private readonly IIpcStatusProvider _statusProvider;

    public RemoveRuleCommandHandler(
        ISettingsService settingsService,
        IIpcStatusProvider statusProvider)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(statusProvider);

        _settingsService = settingsService;
        _statusProvider = statusProvider;
    }

    public Type RequestType => typeof(RemoveRuleRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var removeRule = (RemoveRuleRequest)request;

        var hasPath = !string.IsNullOrWhiteSpace(removeRule.Path);
        var hasHash = !string.IsNullOrWhiteSpace(removeRule.Sha256);
        if (!hasPath && !hasHash)
        {
            throw new ArgumentException("Укажите путь или SHA-256 правила.", nameof(request));
        }

        if (removeRule.Status is { } status && !Enum.IsDefined(status))
        {
            throw new ArgumentException($"Неизвестный статус правила: {(int)status}.", nameof(request));
        }

        string? hash = null;
        if (hasHash && !Sha256Hash.TryNormalize(removeRule.Sha256, out hash))
        {
            throw new ArgumentException(
                $"Некорректный SHA-256: должен состоять из {Sha256Hash.HexLength} шестнадцатеричных символов.",
                nameof(request));
        }

        _settingsService.Update(settings =>
        {
            var path = hasPath
                ? PathNormalizer.Normalize(removeRule.Path!, settings.SystemRoot)
                : null;

            var removed = settings.AppRules.RemoveAll(rule =>
                (path is null || string.Equals(NormalizeRulePath(rule, settings.SystemRoot), path, StringComparison.Ordinal))
                && (hash is null || string.Equals(NormalizeRuleHash(rule), hash, StringComparison.Ordinal))
                && (removeRule.Status is null || rule.Status == removeRule.Status));

            if (removed == 0)
            {
                throw new ArgumentException("Совпадающие правила не найдены.", nameof(request));
            }
        });

        return IpcResponse.Ok(_statusProvider.Build());
    }

    private static string? NormalizeRulePath(AppRule rule, string systemRoot)
    {
        return string.IsNullOrWhiteSpace(rule.Path)
            ? null
            : PathNormalizer.Normalize(rule.Path, systemRoot);
    }

    private static string? NormalizeRuleHash(AppRule rule)
    {
        return Sha256Hash.TryNormalize(rule.Sha256, out var normalized) ? normalized : null;
    }
}
