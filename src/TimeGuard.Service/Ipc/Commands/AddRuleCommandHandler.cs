using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Configuration;

namespace TimeGuard.Service.Ipc.Commands;

/// <summary>
/// Добавляет правило «обычное», «безлимит» или «запрет» по пути и/или SHA-256.
/// Существующее правило с теми же путём и хешем заменяется новым статусом и режимом.
/// </summary>
public sealed class AddRuleCommandHandler : IIpcCommandHandler
{
    private readonly ISettingsService _settingsService;
    private readonly IIpcStatusProvider _statusProvider;

    public AddRuleCommandHandler(
        ISettingsService settingsService,
        IIpcStatusProvider statusProvider)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        ArgumentNullException.ThrowIfNull(statusProvider);

        _settingsService = settingsService;
        _statusProvider = statusProvider;
    }

    public Type RequestType => typeof(AddRuleRequest);

    public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var addRule = (AddRuleRequest)request;

        if (!Enum.IsDefined(addRule.Status))
        {
            throw new ArgumentException(
                $"Неизвестный статус правила: {(int)addRule.Status}.", nameof(request));
        }

        if (!Enum.IsDefined(addRule.ChildInheritance))
        {
            throw new ArgumentException(
                $"Неизвестный режим наследования правила: {(int)addRule.ChildInheritance}.",
                nameof(request));
        }

        if (addRule.Status != AppStatus.Unlimited
            && addRule.ChildInheritance != ChildInheritanceMode.None)
        {
            throw new ArgumentException(
                "Наследование дочерними процессами допустимо только для безлимитных правил.",
                nameof(request));
        }

        var hasPath = !string.IsNullOrWhiteSpace(addRule.Path);
        var hasHash = !string.IsNullOrWhiteSpace(addRule.Sha256);
        if (!hasPath && !hasHash)
        {
            throw new ArgumentException("Укажите путь или SHA-256 правила.", nameof(request));
        }

        string? hash = null;
        if (hasHash && !Sha256Hash.TryNormalize(addRule.Sha256, out hash))
        {
            throw new ArgumentException(
                $"Некорректный SHA-256: должен состоять из {Sha256Hash.HexLength} шестнадцатеричных символов.",
                nameof(request));
        }

        _settingsService.Update(settings =>
        {
            var path = hasPath
                ? PathNormalizer.Normalize(addRule.Path!, settings.SystemRoot)
                : null;

            settings.AppRules.RemoveAll(rule =>
                string.Equals(rule.Path, path, StringComparison.Ordinal)
                && string.Equals(rule.Sha256, hash, StringComparison.Ordinal));
            settings.AppRules.Add(new AppRule
            {
                Path = path,
                Sha256 = hash,
                Status = addRule.Status,
                ChildInheritance = addRule.ChildInheritance,
            });
        });

        return IpcResponse.Ok(_statusProvider.Build());
    }
}
