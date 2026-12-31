using TimeGuard.Core;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Ipc.Commands;
using TimeGuard.Service.Tests.Monitoring;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class RuleCommandHandlerTests
{
    private const string App = @"C:\Games\app.exe";

    private sealed class StubStatusProvider : IIpcStatusProvider
    {
        public int Calls { get; private set; }

        public IpcStatusSnapshot Build()
        {
            Calls++;
            return new IpcStatusSnapshot
            {
                Settings = new IpcSettingsSnapshot(),
                Accounting = new IpcAccountingSnapshot(),
            };
        }

        public IpcStatusSummarySnapshot BuildSummary() =>
            new()
            {
                Accounting = new IpcAccountingSummarySnapshot(),
            };
    }

    private static (
        AddRuleCommandHandler Add,
        RemoveRuleCommandHandler Remove,
        FakeSettingsService Settings,
        StubStatusProvider Status)
        Create()
    {
        var settings = new FakeSettingsService();
        settings.Initialize(TimeGuardSettings.CreateDefault());
        var status = new StubStatusProvider();
        return (
            new AddRuleCommandHandler(settings, status),
            new RemoveRuleCommandHandler(settings, status),
            settings,
            status);
    }

    [Fact]
    public void AddRule_stores_unlimited_rule_with_inheritance_mode()
    {
        var (add, _, settings, status) = Create();

        var response = add.Handle(
            new AddRuleRequest
            {
                Path = App,
                Status = AppStatus.Unlimited,
                ChildInheritance = ChildInheritanceMode.AllDescendants,
            },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.Equal(1, status.Calls);
        var rule = Assert.Single(settings.Settings.AppRules, rule => rule.Path == @"C:\GAMES\APP.EXE");
        Assert.Equal(AppStatus.Unlimited, rule.Status);
        Assert.Equal(ChildInheritanceMode.AllDescendants, rule.ChildInheritance);
    }

    [Fact]
    public void AddRule_allows_explicit_normal_exception_and_replaces_existing_rule()
    {
        var (add, remove, settings, _) = Create();
        add.Handle(
            new AddRuleRequest
            {
                Path = App,
                Status = AppStatus.Unlimited,
                ChildInheritance = ChildInheritanceMode.AllDescendants,
            },
            FakeClientIdentityProvider.Admin);

        var response = add.Handle(
            new AddRuleRequest { Path = App, Status = AppStatus.Normal },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        var rule = Assert.Single(settings.Settings.AppRules, rule => rule.Path == @"C:\GAMES\APP.EXE");
        Assert.Equal(AppStatus.Normal, rule.Status);
        Assert.Equal(ChildInheritanceMode.None, rule.ChildInheritance);

        var removeResponse = remove.Handle(
            new RemoveRuleRequest { Path = App, Status = AppStatus.Normal },
            FakeClientIdentityProvider.Admin);
        Assert.True(removeResponse.Success);
        Assert.DoesNotContain(settings.Settings.AppRules, rule => rule.Path == @"C:\GAMES\APP.EXE");
    }

    [Theory]
    [InlineData(AppStatus.Normal, ChildInheritanceMode.AllDescendants)]
    [InlineData(AppStatus.Forbidden, ChildInheritanceMode.SameFolder)]
    [InlineData((AppStatus)99, ChildInheritanceMode.None)]
    [InlineData(AppStatus.Unlimited, (ChildInheritanceMode)99)]
    public void AddRule_rejects_invalid_status_or_mode_without_changing_settings(
        AppStatus status,
        ChildInheritanceMode mode)
    {
        var (add, _, settings, _) = Create();
        var before = settings.Settings.AppRules.Count;

        Assert.Throws<ArgumentException>(() =>
            add.Handle(
                new AddRuleRequest
                {
                    Path = App,
                    Status = status,
                    ChildInheritance = mode,
                },
                FakeClientIdentityProvider.Admin));

        Assert.Equal(before, settings.Settings.AppRules.Count);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData(@"C:\Games\app.exe", "not-a-hash")]
    public void AddRule_rejects_missing_target_or_invalid_hash(string? path, string? sha256)
    {
        if (path == @"C:\Games\app.exe" && sha256 == "not-a-hash")
        {
            var (add, _, _, _) = Create();
            Assert.Throws<ArgumentException>(() =>
                add.Handle(
                    new AddRuleRequest
                    {
                        Path = path,
                        Sha256 = sha256,
                        Status = AppStatus.Unlimited,
                    },
                    FakeClientIdentityProvider.Admin));
            return;
        }

        var (missingAdd, _, _, _) = Create();
        Assert.Throws<ArgumentException>(() =>
            missingAdd.Handle(
                new AddRuleRequest { Path = path, Sha256 = sha256, Status = AppStatus.Unlimited },
                FakeClientIdentityProvider.Admin));
    }
}
