using TimeGuard.Setup.Core.Installation;
using TimeGuard.Setup.Core.ViewModels;

namespace TimeGuard.Setup.Tests;

public sealed class ViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"tg-vm-tests-{Guid.NewGuid():N}");
    private readonly SetupPaths _paths;
    private readonly FakeLog _log = new();
    private readonly FakeShellLauncher _launcher = new();

    public ViewModelTests()
    {
        _paths = TestPayload.CreatePaths(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    private InstallerViewModel CreateInstallerVm(
        ExistingInstallation? existing,
        Func<InstallRequest, IProgress<SetupProgressEvent>?, CancellationToken, Task<InstallResult>> operation)
    {
        var probe = new FakeInstallationProbe
        {
            State = existing ?? new ExistingInstallation(false, false, null, false),
        };
        return new InstallerViewModel(
            probe,
            _paths,
            "1.0.0",
            _log,
            _launcher,
            operation);
    }

    private UninstallerViewModel CreateUninstallerVm(
        Func<UninstallRequest, IProgress<SetupProgressEvent>?, CancellationToken, Task<UninstallResult>> operation)
    {
        return new UninstallerViewModel(_paths, "1.0.0", _log, _launcher, operation);
    }

    [Fact]
    public async Task Installer_NewInstall_PinPageValidationAndSuccess()
    {
        InstallRequest? captured = null;
        SetupProgressEvent? lastProgress = null;
        var vm = CreateInstallerVm(
            null,
            (request, progress, _) =>
            {
                captured = request;
                progress?.Report(SetupProgressEvent.ForStep(
                    SetupStepKind.CopyFiles,
                    SetupStepStatus.Running,
                    0.5,
                    0.3,
                    "TimeGuardSvc.exe"));
                progress?.Report(SetupProgressEvent.ForStep(
                    SetupStepKind.SetPin,
                    SetupStepStatus.Succeeded,
                    1,
                    1,
                    "PIN установлен"));
                lastProgress = SetupProgressEvent.ForStep(SetupStepKind.SetPin, SetupStepStatus.Succeeded, 1, 1);
                return Task.FromResult(new InstallResult(true, null, true, true, null, false));
            });

        vm.Initialize();
        Assert.True(vm.IsWelcomePage);
        Assert.False(vm.IsReinstall);
        Assert.True(vm.CanSetPin);
        Assert.False(vm.PinAlreadySet);
        Assert.Contains("Program Files", vm.WelcomeMessage);
        Assert.Contains("добавления времени", vm.PinHint);
        Assert.DoesNotContain("+15", vm.PinHint);

        await vm.GoNextAsync();
        Assert.True(vm.IsPinPage);

        vm.Pin = "12";
        vm.ConfirmPin = "12";
        Assert.False(await vm.InstallWithPinAsync());
        Assert.True(vm.HasPinError);
        Assert.True(vm.IsPinPage);
        Assert.Null(captured);

        vm.Pin = "1234";
        vm.ConfirmPin = "1234";
        Assert.True(await vm.InstallWithPinAsync());

        Assert.NotNull(captured);
        Assert.Equal("1.0.0", captured!.Version);
        Assert.Equal("1234", captured.Pin);
        Assert.True(vm.IsFinishPage);
        Assert.False(vm.IsBusy);
        Assert.Equal(1, vm.OverallProgress, 3);
        Assert.Equal("100%", vm.ProgressPercentText);
        Assert.Equal("Готово", vm.CurrentOperation);
        Assert.NotNull(lastProgress);
        var copyStep = vm.Steps.Single(s => s.Kind == SetupStepKind.CopyFiles);
        Assert.Equal(SetupStepStatus.Running, copyStep.Status);
        Assert.Equal("TimeGuardSvc.exe", copyStep.Detail);
        var pinStep = vm.Steps.Single(s => s.Kind == SetupStepKind.SetPin);
        Assert.Equal(SetupStepStatus.Succeeded, pinStep.Status);
        Assert.Equal("PIN установлен.", vm.PinResultMessage);
        Assert.True(vm.HasPinResultMessage);

        bool? closed = null;
        vm.CloseRequested += result => closed = result;
        vm.FinishCommand.Execute(null);
        Assert.True(closed);
    }

    [Fact]
    public async Task Installer_ExistingPin_SkipsPinPageAndShowsDetails()
    {
        InstallRequest? captured = null;
        var vm = CreateInstallerVm(
            new ExistingInstallation(true, true, "0.9.0", PinSet: true),
            (request, _, _) =>
            {
                captured = request;
                return Task.FromResult(new InstallResult(false, "сбой (fake)", false, false, null, true));
            });

        vm.Initialize();
        Assert.True(vm.IsReinstall);
        Assert.True(vm.PinAlreadySet);
        Assert.False(vm.CanSetPin);
        Assert.Contains("PIN уже задан", vm.ExistingDetails);
        Assert.Contains("0.9.0", vm.ExistingDetails);
        Assert.Contains("сохранятся", vm.WelcomeMessage);

        await vm.GoNextAsync();

        Assert.NotNull(captured);
        Assert.Null(captured!.Pin);
        Assert.True(vm.IsErrorPage);
        Assert.Contains("сбой (fake)", vm.ErrorMessage);
        Assert.Contains("отменены", vm.ResultMessage);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Installer_Exception_ShowsErrorPage()
    {
        var vm = CreateInstallerVm(
            null,
            (_, _, _) => throw new InvalidOperationException("непредвиденный сбой"));

        vm.Initialize();
        var result = await vm.StartInstallAsync(null);

        Assert.False(result.Succeeded);
        Assert.True(vm.IsErrorPage);
        Assert.Contains("непредвиденный сбой", vm.ErrorMessage);
        Assert.False(vm.IsBusy);
        Assert.Contains(_log.Entries, e => e.Level == Core.Logging.SetupLogLevel.Error);
    }

    [Fact]
    public async Task Installer_OpenLog_UsesLauncher()
    {
        var vm = CreateInstallerVm(
            null,
            (_, _, _) => Task.FromResult(new InstallResult(true, null, false, false, null, false)));
        vm.Initialize();
        await vm.StartInstallAsync(null);

        Assert.True(vm.HasLogFile);
        vm.OpenLogCommand.Execute(null);
        Assert.Equal([_log.FilePath!], _launcher.OpenedFiles);
    }

    [Fact]
    public async Task Uninstaller_DefaultKeepsData_AndShowsFinish()
    {
        UninstallRequest? captured = null;
        var vm = CreateUninstallerVm((request, progress, _) =>
        {
            captured = request;
            progress?.Report(SetupProgressEvent.ForStep(
                SetupStepKind.StopService,
                SetupStepStatus.Running,
                0.5,
                0.2,
                "остановка"));
            return Task.FromResult(new UninstallResult(true, null));
        });

        Assert.True(vm.IsConfirmPage);
        Assert.False(vm.RemoveData);
        Assert.Contains(_paths.DataDirectory, vm.RemoveDataLabel);
        Assert.Contains("TimeGuardSvc", vm.ConfirmMessage);

        var result = await vm.StartUninstallAsync(vm.RemoveData);

        Assert.True(result.Succeeded);
        Assert.NotNull(captured);
        Assert.False(captured!.RemoveData);
        Assert.True(vm.IsFinishPage);
        Assert.Equal(1, vm.OverallProgress, 3);
        Assert.Contains("сохранены", vm.ResultMessage);
        Assert.Contains(_paths.DataDirectory, vm.ResultMessage);
        var stopStep = vm.Steps.Single(s => s.Kind == SetupStepKind.StopService);
        Assert.Equal(SetupStepStatus.Running, stopStep.Status);
        Assert.Equal("остановка", stopStep.Detail);
        Assert.False(vm.IsBusy);

        bool? closed = null;
        vm.CloseRequested += value => closed = value;
        vm.FinishCommand.Execute(null);
        Assert.True(closed);
        vm.OpenLogCommand.Execute(null);
        Assert.Equal([_log.FilePath!], _launcher.OpenedFiles);
    }

    [Fact]
    public async Task Uninstaller_FailureAndException_ShowErrorPage()
    {
        var failed = CreateUninstallerVm((_, _, _) =>
            Task.FromResult(new UninstallResult(false, "служба не остановилась")));
        var failedResult = await failed.StartUninstallAsync(removeData: true);

        Assert.False(failedResult.Succeeded);
        Assert.True(failed.IsErrorPage);
        Assert.Contains("служба не остановилась", failed.ErrorMessage);
        Assert.Contains("журнале", failed.ErrorDetails);
        Assert.False(failed.IsBusy);

        var thrown = CreateUninstallerVm((_, _, _) =>
            throw new InvalidOperationException("непредвиденный сбой удаления"));
        var thrownResult = await thrown.StartUninstallAsync(false);
        Assert.False(thrownResult.Succeeded);
        Assert.True(thrown.IsErrorPage);
        Assert.Contains("непредвиденный сбой удаления", thrown.ErrorMessage);
        Assert.False(thrown.IsBusy);
    }
}
