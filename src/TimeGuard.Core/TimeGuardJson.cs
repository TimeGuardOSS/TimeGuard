using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TimeGuard.Core;

/// <summary>Сериализация настроек и состояния TimeGuard в JSON.</summary>
public static class TimeGuardJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public static string SerializeSettings(TimeGuardSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        return JsonSerializer.Serialize(settings, Options);
    }

    public static TimeGuardSettings DeserializeSettings(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        var settings = JsonSerializer.Deserialize<TimeGuardSettings>(json, Options)
                       ?? throw new InvalidDataException("Не удалось прочитать настройки TimeGuard: пустой JSON.");

        settings.DailyLimitMinutes ??= TimeGuardSettings.CreateDefaultLimits();
        settings.WarningThresholdMinutes ??= TimeGuardSettings.CreateDefaultWarningThresholds();
        settings.AppRules ??= [];
        settings.Validate();
        return settings;
    }

    public static string SerializeState(TimeGuardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        return JsonSerializer.Serialize(state, Options);
    }

    public static TimeGuardState DeserializeState(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        var state = JsonSerializer.Deserialize<TimeGuardState>(json, Options)
                    ?? throw new InvalidDataException("Не удалось прочитать состояние TimeGuard: пустой JSON.");

        state.SpentByAppMs ??= new Dictionary<string, long>(StringComparer.Ordinal);
        state.History ??= [];
        if (state.Version == 1)
        {
            // Состояние версии 1 не содержало истории дней: переносим текущий день
            // без потери расхода и помечаем файл актуальной версией.
            state.Version = TimeGuardState.CurrentVersion;
        }

        state.Validate();
        return state;
    }
}
