namespace TimeGuard.Service.Hosting;

/// <summary>Идентификаторы службы, общие для хоста и сценариев установки.</summary>
public static class ServiceMetadata
{
    /// <summary>Системное имя службы (совпадает с именем исполняемого файла).</summary>
    public const string ServiceName = "TimeGuardSvc";

    /// <summary>Отображаемое имя службы в оснастке служб Windows.</summary>
    public const string DisplayName = "TimeGuard Service";

    /// <summary>Описание службы в оснастке служб Windows.</summary>
    public const string Description = "TimeGuard parental control service.";
}
