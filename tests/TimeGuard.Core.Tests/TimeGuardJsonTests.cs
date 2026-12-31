namespace TimeGuard.Core.Tests;

public class TimeGuardJsonTests
{
    private const string Hash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    [Fact]
    public void Settings_roundtrip_preserves_all_fields()
    {
        var settings = TimeGuardSettings.CreateDefault(@"D:\Win");
        settings.ResetHour = 5;
        settings.SetLimit(DayOfWeek.Monday, 45);
        settings.SetLimit(DayOfWeek.Sunday, 240);
        settings.AppRules.Add(AppRule.CreatePath(@"C:\Games\bad.exe", AppStatus.Forbidden));
        settings.AppRules.Add(AppRule.CreateHash(Hash, AppStatus.Forbidden));
        settings.AppRules.Add(AppRule.CreatePath(
            @"C:\Apps\opencode.exe",
            AppStatus.Unlimited,
            childInheritance: ChildInheritanceMode.AllDescendants));
        settings.WarningThresholdMinutes = [15, 5, 1];

        var json = TimeGuardJson.SerializeSettings(settings);
        Assert.Contains("\"resetHour\": 5", json);
        Assert.Contains("\"dailyLimitMinutes\"", json);
        Assert.Contains("\"Monday\": 45", json);
        Assert.Contains("\"Forbidden\"", json);
        Assert.Contains("\"childInheritance\": \"AllDescendants\"", json);
        Assert.DoesNotContain("\"childInheritance\": \"None\"", json);
        Assert.Contains("\"warningThresholdMinutes\"", json);
        Assert.Contains("15", json);

        var loaded = TimeGuardJson.DeserializeSettings(json);
        Assert.Equal(5, loaded.ResetHour);
        Assert.Equal(@"D:\Win", loaded.SystemRoot);
        Assert.Equal(45, loaded.GetLimitMinutes(DayOfWeek.Monday));
        Assert.Equal(240, loaded.GetLimitMinutes(DayOfWeek.Sunday));
        Assert.Equal(180, loaded.GetLimitMinutes(DayOfWeek.Wednesday));
        Assert.Equal([15, 5, 1], loaded.WarningThresholdMinutes);
        Assert.Equal(settings.AppRules.Count, loaded.AppRules.Count);
        Assert.Equal(
            ChildInheritanceMode.AllDescendants,
            loaded.AppRules.Single(rule => rule.Path == @"C:\APPS\OPENCODE.EXE").ChildInheritance);
        Assert.All(
            loaded.AppRules.Where(rule => rule.Path != @"C:\APPS\OPENCODE.EXE"),
            rule => Assert.Equal(ChildInheritanceMode.None, rule.ChildInheritance));

        var matcher = new AppRuleMatcher(loaded.AppRules, loaded.SystemRoot);
        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"C:\Games\bad.exe"));
        Assert.Equal(AppStatus.Forbidden, matcher.Classify(@"D:\Copy\renamed.exe", Hash));
        Assert.Equal(AppStatus.Unlimited, matcher.Classify(@"D:\Win\explorer.exe"));
        Assert.Equal(AppStatus.Normal, matcher.Classify(@"D:\Win\System32\notepad.exe"));
    }

    [Fact]
    public void Settings_deserialization_supports_comments_trailing_commas_and_missing_days()
    {
        const string json = """
            {
              // комментарий
              "resetHour": 6,
              "dailyLimitMinutes": {
                "Monday": 30,
              },
            }
            """;

        var settings = TimeGuardJson.DeserializeSettings(json);

        Assert.Equal(6, settings.ResetHour);
        Assert.Equal(30, settings.GetLimitMinutes(DayOfWeek.Monday));
        Assert.Equal(180, settings.GetLimitMinutes(DayOfWeek.Tuesday));
        Assert.Empty(settings.AppRules);
    }

    [Fact]
    public void Legacy_rule_without_child_inheritance_defaults_to_none()
    {
        const string json = """
            {
              "appRules": [
                { "path": "C:\\Apps\\old.exe", "status": "Unlimited" }
              ]
            }
            """;

        var settings = TimeGuardJson.DeserializeSettings(json);
        var rule = Assert.Single(settings.AppRules);

        Assert.Equal(AppStatus.Unlimited, rule.Status);
        Assert.Equal(ChildInheritanceMode.None, rule.ChildInheritance);
    }

    [Fact]
    public void Settings_with_null_collections_fall_back_to_defaults()
    {
        const string json = """
            {
              "resetHour": 4,
              "dailyLimitMinutes": null,
              "appRules": null
            }
            """;

        var settings = TimeGuardJson.DeserializeSettings(json);

        Assert.Equal(7, settings.DailyLimitMinutes.Count);
        Assert.Equal(180, settings.GetLimitMinutes(DayOfWeek.Friday));
        Assert.Empty(settings.AppRules);
    }

    [Theory]
    [InlineData("""{"resetHour": 24}""")]
    [InlineData("""{"resetHour": -1}""")]
    [InlineData("""{"dailyLimitMinutes": {"Monday": -5}}""")]
    [InlineData("""{"dailyLimitMinutes": {"Monday": 1441}}""")]
    [InlineData("""{"appRules": [{"sha256": "bad", "status": "Forbidden"}]}""")]
    [InlineData("""{"appRules": [{"status": "Forbidden"}]}""")]
    [InlineData("""{"appRules": [{"path": "C:\\Apps\\tool.exe", "status": "Forbidden", "childInheritance": "AllDescendants"}]}""")]
    [InlineData("""{"warningThresholdMinutes": [5, 10, 1]}""")]
    [InlineData("""{"warningThresholdMinutes": [10, 10, 1]}""")]
    [InlineData("""{"warningThresholdMinutes": [0, 5, 1]}""")]
    [InlineData("""{"warningThresholdMinutes": [1441]}""")]
    public void Invalid_settings_json_is_rejected(string json)
    {
        Assert.ThrowsAny<ArgumentException>(() => TimeGuardJson.DeserializeSettings(json));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_settings_json_is_rejected(string json)
    {
        Assert.Throws<ArgumentException>(() => TimeGuardJson.DeserializeSettings(json));
    }

    [Fact]
    public void Malformed_json_is_rejected()
    {
        Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
            TimeGuardJson.DeserializeSettings("{ \"resetHour\": }"));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
            TimeGuardJson.DeserializeState("{ \"spentMs\": }"));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
            TimeGuardJson.DeserializeSettings(
                """{"appRules": [{"path": "C:\\Apps\\tool.exe", "status": "Unlimited", "childInheritance": "Unknown"}]}"""));
    }

    [Fact]
    public void State_roundtrip_preserves_fields_and_local_wall_clock()
    {
        var state = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            SpentMs = 1_800_000,
            BonusMs = 900_000,
            SpentByAppMs = new Dictionary<string, long>(StringComparer.Ordinal)
            {
                [@"C:\GAMES\GAME.EXE"] = 1_200_000,
                [@"C:\APPS\TOOL.EXE"] = 600_000,
            },
            History =
            [
                new UsageHistoryEntry
                {
                    LogicalDay = "2026-12-20",
                    LimitMs = 10_800_000,
                    SpentMs = 3_600_000,
                    SpentByAppMs = new Dictionary<string, long>(StringComparer.Ordinal)
                    {
                        [@"C:\GAMES\GAME.EXE"] = 3_600_000,
                    },
                },
            ],
            LastObservedLocal = new DateTime(2026, 12, 21, 11, 30, 0, DateTimeKind.Unspecified),
            ClockRollbackDetected = true,
        };

        var json = TimeGuardJson.SerializeState(state);
        Assert.Contains("\"version\": 2", json);
        Assert.Contains("\"history\"", json);
        Assert.Contains("\"logicalDay\": \"2026-12-20\"", json);
        Assert.Contains("\"logicalDay\": \"2026-12-21\"", json);
        Assert.Contains("\"spentMs\": 1800000", json);
        Assert.Contains("\"bonusMs\": 900000", json);
        Assert.Contains("\"clockRollbackDetected\": true", json);
        Assert.Contains("2026-12-21T11:30:00", json);
        Assert.DoesNotContain("+", json);

        var loaded = TimeGuardJson.DeserializeState(json);
        Assert.Equal(TimeGuardState.CurrentVersion, loaded.Version);
        Assert.Equal("2026-12-21", loaded.LogicalDay);
        Assert.Equal(1_800_000, loaded.SpentMs);
        Assert.Equal(900_000, loaded.BonusMs);
        Assert.Equal(1_200_000, loaded.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.Equal(600_000, loaded.SpentByAppMs[@"C:\APPS\TOOL.EXE"]);
        Assert.Equal(new DateTime(2026, 12, 21, 11, 30, 0), loaded.LastObservedLocal);
        Assert.Equal(DateTimeKind.Unspecified, loaded.LastObservedLocal.Kind);
        Assert.True(loaded.ClockRollbackDetected);
        var history = Assert.Single(loaded.History);
        Assert.Equal("2026-12-20", history.LogicalDay);
        Assert.Equal(10_800_000, history.LimitMs);
        Assert.Equal(3_600_000, history.SpentMs);
        Assert.Equal(3_600_000, history.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
    }

    [Fact]
    public void State_version_1_migrates_to_current_without_losing_current_day()
    {
        const string json = """
            {
              "version": 1,
              "logicalDay": "2026-12-20",
              "spentMs": 60000,
              "bonusMs": 900000,
              "spentByAppMs": { "C:\\GAMES\\GAME.EXE": 60000 },
              "lastObservedLocal": "2026-12-20T10:00:00",
              "clockRollbackDetected": true
            }
            """;

        var state = TimeGuardJson.DeserializeState(json);

        Assert.Equal(TimeGuardState.CurrentVersion, state.Version);
        Assert.Equal("2026-12-20", state.LogicalDay);
        Assert.Equal(60_000, state.SpentMs);
        Assert.Equal(900_000, state.BonusMs);
        Assert.Equal(60_000, state.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.Empty(state.History);
        Assert.True(state.ClockRollbackDetected);
    }

    [Fact]
    public void Fresh_empty_state_json_is_valid()
    {
        var state = TimeGuardJson.DeserializeState("{}");

        Assert.Equal(TimeGuardState.CurrentVersion, state.Version);
        Assert.Equal(string.Empty, state.LogicalDay);
        Assert.Equal(0, state.SpentMs);
        Assert.Equal(0, state.BonusMs);
        Assert.Empty(state.SpentByAppMs);
        Assert.Empty(state.History);
        Assert.False(state.ClockRollbackDetected);
    }

    [Fact]
    public void State_with_tolerated_defaults_is_valid()
    {
        const string json = """
            {
              "logicalDay": "2026-12-21",
              "spentMs": 100,
              "spentByAppMs": { "C:\\GAMES\\GAME.EXE": 100 }
            }
            """;

        var state = TimeGuardJson.DeserializeState(json);

        Assert.Equal(TimeGuardState.CurrentVersion, state.Version);
        Assert.Equal("2026-12-21", state.LogicalDay);
        Assert.Equal(100, state.SpentMs);
        Assert.Equal(0, state.BonusMs);
        Assert.Equal(100, state.SpentByAppMs[@"C:\GAMES\GAME.EXE"]);
        Assert.Empty(state.History);
    }

    [Theory]
    [InlineData("""{"version": 3}""")]
    [InlineData("""{"version": 0}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "spentMs": -1}""")]
    [InlineData("""{"version": 2, "logicalDay": "21.12.2026", "spentMs": 0}""")]
    [InlineData("""{"version": 2, "logicalDay": "", "spentMs": 10}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "spentMs": 100, "spentByAppMs": {"C:\\A.EXE": 200}}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "spentMs": 100, "spentByAppMs": {"C:\\A.EXE": -5}}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "spentMs": 100, "spentByAppMs": {"": 5}}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "bonusMs": -1}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "bonusMs": 86400001}""")]
    [InlineData("""{"version": 2, "logicalDay": "", "bonusMs": 900000}""")]
    [InlineData("""{"version": 2, "logicalDay": "", "history": [{"logicalDay": "2026-12-20"}]}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "history": [{"logicalDay": "2026-12-21", "spentMs": 0}]}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "history": [{"logicalDay": "21.12.2026"}]}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "history": [{"logicalDay": "2026-12-20", "limitMs": -1}]}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "history": [{"logicalDay": "2026-12-20", "spentMs": -1}]}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "history": [{"logicalDay": "2026-12-20", "spentMs": 100, "spentByAppMs": {"": 10}}]}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "history": [{"logicalDay": "2026-12-20", "spentMs": 100, "spentByAppMs": {"C:\\A.EXE": 101}}]}""")]
    [InlineData("""{"version": 2, "logicalDay": "2026-12-21", "history": [{"logicalDay": "2026-12-20"}, {"logicalDay": "2026-12-20"}]}""")]
    public void Invalid_state_is_rejected(string json)
    {
        Assert.Throws<InvalidDataException>(() => TimeGuardJson.DeserializeState(json));
    }

    [Fact]
    public void State_with_more_than_retention_days_of_history_is_rejected()
    {
        var entries = string.Join(",", Enumerable.Range(0, UsageHistory.RetentionDays + 1)
            .Select(index => $"{{\"logicalDay\": \"2026-12-{index + 1:00}\", \"spentMs\": 0}}"));
        var json = $"{{\"version\": 2, \"logicalDay\": \"2026-12-21\", \"history\": [{entries}]}}";

        Assert.Throws<InvalidDataException>(() => TimeGuardJson.DeserializeState(json));
    }

    [Fact]
    public void Serializing_invalid_state_is_rejected()
    {
        var negative = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            SpentMs = -1,
        };
        var badSum = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            SpentMs = 10,
            SpentByAppMs = new Dictionary<string, long> { [@"C:\A.EXE"] = 20 },
        };

        var badHistory = new TimeGuardState
        {
            LogicalDay = "2026-12-21",
            History = [new UsageHistoryEntry { LogicalDay = "2026-12-21" }],
        };

        Assert.Throws<InvalidDataException>(() => TimeGuardJson.SerializeState(negative));
        Assert.Throws<InvalidDataException>(() => TimeGuardJson.SerializeState(badSum));
        Assert.Throws<InvalidDataException>(() => TimeGuardJson.SerializeState(badHistory));
    }

    [Fact]
    public void Settings_roundtrip_preserves_auto_check_for_updates_false()
    {
        var settings = TimeGuardSettings.CreateDefault();
        settings.AutoCheckForUpdates = false;

        var json = TimeGuardJson.SerializeSettings(settings);
        Assert.Contains("\"autoCheckForUpdates\": false", json);

        var loaded = TimeGuardJson.DeserializeSettings(json);
        Assert.False(loaded.AutoCheckForUpdates);
    }

    [Fact]
    public void Legacy_settings_without_auto_check_for_updates_defaults_to_true()
    {
        const string json = """{ "resetHour": 6 }""";

        var loaded = TimeGuardJson.DeserializeSettings(json);

        Assert.True(loaded.AutoCheckForUpdates);
    }

}
