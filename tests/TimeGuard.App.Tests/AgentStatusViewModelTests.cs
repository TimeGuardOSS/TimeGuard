using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.App.Core.ViewModels;
using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class AgentStatusViewModelTests
{
    private static AgentStatusViewModel Create(
        bool admin = false,
        FakeAgentServiceClient? client = null,
        FakePinPromptService? prompt = null,
        FakeNotificationService? notifications = null,
        FakeNavigation? navigation = null,
        ISettingsAccessService? settingsAccess = null)
    {
        client ??= new FakeAgentServiceClient();
        prompt ??= new FakePinPromptService();
        notifications ??= new FakeNotificationService();
        navigation ??= new FakeNavigation();
        settingsAccess ??= new FakeSettingsAccessService();
        var session = new AgentSessionInfo(2, @"TESTPC\TestChild", "S-1-5-21-1", admin);
        return new AgentStatusViewModel(
            session,
            client,
            prompt,
            notifications,
            navigation,
            settingsAccess);
    }

    [Fact]
    public void Initial_state_waits_for_service()
    {
        var vm = Create();

        Assert.False(vm.HasStatus);
        Assert.Equal("Ожидание данных службы…", vm.StatusSummary);
        Assert.Equal("—", vm.RemainingText);
        Assert.Equal("—", vm.BonusDisplayText);
        Assert.Equal(0, vm.RemainingPercent);
        Assert.Contains("Ребёнок", vm.RoleText);
        Assert.Contains("TestChild", vm.SessionTitle);
    }

    [Fact]
    public void Apply_tick_updates_progress_and_exposes_enabled_state()
    {
        var vm = Create();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.ApplyTick(new AgentTickResult(
            new AgentTelemetrySendResult(false, null, null),
            new AgentStatusPollResult(
                true,
                AppTestData.OkSummary(remainingMs: 90 * 60_000L),
                AppTestData.Summary(remainingMs: 90 * 60_000L),
                [],
                null)));

        Assert.True(vm.HasStatus);
        Assert.True(vm.IsServiceAvailable);
        Assert.Equal("1 ч 30 мин", vm.RemainingText);
        Assert.Equal("3 ч 00 мин", vm.LimitText);
        Assert.Equal("1 ч 30 мин", vm.SpentText);
        Assert.Equal("0 мин", vm.BonusDisplayText);
        Assert.Equal("Осталось 1 ч 30 мин", vm.StatusSummary);
        Assert.Equal(50, vm.RemainingPercent, 3);
        Assert.Contains("26.12.2026", vm.LogicalDayText);
        Assert.Contains(nameof(vm.RemainingText), changed);
    }

    [Fact]
    public void Exhausted_raises_event_once_per_transition_and_resets_after_grant()
    {
        var vm = Create();
        var raised = 0;
        vm.ExhaustedRaised += () => raised++;

        ApplyStatus(vm, isExhausted: true);
        ApplyStatus(vm, isExhausted: true);
        Assert.Equal(1, raised);
        Assert.True(vm.IsExhausted);
        Assert.Contains("исчерпан", vm.StatusSummary);

        ApplyStatus(vm, isExhausted: false, remainingMs: 15 * 60_000L, limitMs: 195 * 60_000L);
        Assert.Equal(0, vm.IsExhausted == false ? 0 : 1);
        ApplyStatus(vm, isExhausted: true);
        Assert.Equal(2, raised);
    }

    [Fact]
    public void Warnings_from_successful_tick_are_forwarded_in_order()
    {
        var vm = Create();
        var warnings = new List<UsageWarning>();
        vm.WarningRaised += warnings.Add;
        var list = new List<UsageWarning>
        {
            new(10, new DateOnly(2026, 12, 26), TimeSpan.FromMinutes(9), TimeSpan.FromHours(3)),
            new(5, new DateOnly(2026, 12, 26), TimeSpan.FromMinutes(4), TimeSpan.FromHours(3)),
        };
        var status = AppTestData.Summary(remainingMs: 4 * 60_000L);

        vm.ApplyTick(new AgentTickResult(
            new AgentTelemetrySendResult(false, null, null),
            new AgentStatusPollResult(true, IpcResponse.OkSummary(status), status, list, null)));

        Assert.Equal([10, 5], warnings.Select(w => w.ThresholdMinutes));
        Assert.Equal("Осталось 4 мин", vm.StatusSummary);
    }

    [Fact]
    public void Failed_status_poll_marks_service_unavailable_and_keeps_last_values()
    {
        var vm = Create();
        ApplyStatus(vm, isExhausted: false);
        var before = vm.RemainingText;

        vm.ApplyTick(new AgentTickResult(
            new AgentTelemetrySendResult(false, null, null),
            new AgentStatusPollResult(true, null, null, [], new IOException("pipe down"))));

        Assert.False(vm.IsServiceAvailable);
        Assert.Contains("pipe down", vm.ConnectionStatusText);
        Assert.Equal(before, vm.RemainingText);

        ApplyStatus(vm, isExhausted: false);
        Assert.True(vm.IsServiceAvailable);
        Assert.Equal("Служба доступна", vm.ConnectionStatusText);
    }

    [Fact]
    public void Skipped_status_poll_does_not_change_connection_state()
    {
        var vm = Create();

        vm.ApplyTick(new AgentTickResult(
            new AgentTelemetrySendResult(false, null, null),
            new AgentStatusPollResult(false, null, null, [], null)));

        Assert.False(vm.HasStatus);
        Assert.Contains("Подключение", vm.ConnectionStatusText);
    }

    [Fact]
    public async Task Admin_grants_extra_time_without_pin_and_applies_status()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, pin, _) =>
            {
                Assert.Null(pin);
                return Task.FromResult(AppTestData.OkStatus(limitMs: 195 * 60_000L, remainingMs: 15 * 60_000L));
            },
        };
        var prompt = new FakePinPromptService();
        var notifications = new FakeNotificationService();
        var vm = Create(admin: true, client, prompt, notifications);
        ApplyStatus(vm, isExhausted: true);

        var result = await vm.GrantExtraTimeAsync();

        Assert.True(result.Succeeded);
        Assert.Empty(prompt.Requests);
        Assert.Empty(notifications.Errors);
        Assert.Single(notifications.Infos);
        Assert.False(vm.IsExhausted);
        Assert.Equal("15 мин", vm.RemainingText);
        var request = Assert.IsType<GrantExtraTimeRequest>(Assert.Single(client.Requests));
        Assert.Equal(15, request.Minutes);
        Assert.Null(request.Pin);
    }

    [Fact]
    public async Task Child_grant_retries_wrong_pin_and_uses_entered_pin()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, pin, _) => Task.FromResult(pin == "4826"
                ? AppTestData.OkStatus(limitMs: 195 * 60_000L, remainingMs: 15 * 60_000L)
                : IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN. Осталось попыток: 4.")),
        };
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue("0000");
        prompt.Responses.Enqueue("4826");
        var notifications = new FakeNotificationService();
        var vm = Create(client: client, prompt: prompt, notifications: notifications);
        ApplyStatus(vm, isExhausted: true);

        var result = await vm.GrantExtraTimeAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(2, prompt.Requests.Count);
        Assert.Contains("4", prompt.Requests[1].ErrorMessage);
        Assert.Equal(2, client.Requests.Count);
        Assert.All(client.Requests, r => Assert.IsType<GrantExtraTimeRequest>(r));
        Assert.Equal("4826", ((GrantExtraTimeRequest)client.Requests[1]).Pin);
        Assert.False(vm.IsExhausted);
        Assert.Single(notifications.Infos);
        Assert.Empty(notifications.Errors);
    }

    [Fact]
    public async Task Child_grant_cancel_and_lockout_do_not_change_status()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, _, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.PinLocked, "Повторите через 120 с.")),
        };
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue(null);
        var notifications = new FakeNotificationService();
        var vm = Create(client: client, prompt: prompt, notifications: notifications);
        ApplyStatus(vm, isExhausted: true);

        var cancelled = await vm.GrantExtraTimeAsync();

        Assert.True(cancelled.Cancelled);
        Assert.Empty(notifications.Errors);
        Assert.True(vm.IsExhausted);

        prompt.Responses.Enqueue("0000");
        var locked = await vm.GrantExtraTimeAsync();

        Assert.False(locked.Succeeded);
        Assert.False(locked.Cancelled);
        Assert.Contains("120", locked.ErrorMessage);
        var error = Assert.Single(notifications.Errors);
        Assert.Contains("120", error.Message);
        Assert.True(vm.IsExhausted);
    }

    [Fact]
    public async Task Admin_grant_with_custom_minutes_formats_notification_and_request()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, _, _) => Task.FromResult(
                AppTestData.OkStatus(limitMs: 204 * 60_000L, remainingMs: 21 * 60_000L)),
        };
        var notifications = new FakeNotificationService();
        var vm = Create(admin: true, client: client, notifications: notifications);
        ApplyStatus(vm, isExhausted: true);

        var result = await vm.GrantExtraTimeAsync(21);

        Assert.True(result.Succeeded);
        var request = Assert.IsType<GrantExtraTimeRequest>(Assert.Single(client.Requests));
        Assert.Equal(21, request.Minutes);
        Assert.Contains("Добавлено 21 минуту.", Assert.Single(notifications.Infos).Message);
    }

    [Fact]
    public async Task Grant_with_service_error_shows_notification()
    {
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, _, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.InvalidRequest, "Некорректный запрос.")),
        };
        var notifications = new FakeNotificationService();
        var vm = Create(admin: true, client: client, notifications: notifications);

        var result = await vm.GrantExtraTimeAsync(0);

        Assert.False(result.Succeeded);
        Assert.NotEmpty(notifications.Errors);

        var failed = await vm.GrantExtraTimeAsync();
        Assert.False(failed.Succeeded);
        Assert.NotEmpty(notifications.Errors);
    }

    [Fact]
    public async Task Child_verify_pin_retries_wrong_pin_and_reports_success()
    {
        var client = new FakeAgentServiceClient
        {
            VerifyHandler = (pin, _) => Task.FromResult(pin == "4826"
                ? IpcResponse.Accepted()
                : IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN. Осталось попыток: 4.")),
        };
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue("0000");
        prompt.Responses.Enqueue("4826");
        var notifications = new FakeNotificationService();
        var vm = Create(client: client, prompt: prompt, notifications: notifications);

        var result = await vm.VerifyPinAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(2, prompt.Requests.Count);
        Assert.Contains("4", prompt.Requests[1].ErrorMessage);
        Assert.Equal(2, client.Requests.Count);
        Assert.All(client.Requests, request => Assert.IsType<VerifyPinRequest>(request));
        Assert.Equal("4826", ((VerifyPinRequest)client.Requests[1]).Pin);
        var info = Assert.Single(notifications.Infos);
        Assert.Contains("подтверждён", info.Message);
        Assert.Empty(notifications.Errors);
    }

    [Fact]
    public async Task Child_verify_pin_cancel_and_lockout_are_handled()
    {
        var client = new FakeAgentServiceClient
        {
            VerifyHandler = (_, _) => Task.FromResult(
                IpcResponse.Error(IpcErrorCodes.PinLocked, "Повторите через 120 с.")),
        };
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue(null);
        var notifications = new FakeNotificationService();
        var vm = Create(client: client, prompt: prompt, notifications: notifications);

        var cancelled = await vm.VerifyPinAsync();

        Assert.True(cancelled.Cancelled);
        Assert.Empty(client.Requests);
        Assert.Empty(notifications.Errors);

        prompt.Responses.Enqueue("0000");
        var locked = await vm.VerifyPinAsync();

        Assert.False(locked.Succeeded);
        Assert.False(locked.Cancelled);
        Assert.Contains("120", locked.ErrorMessage);
        Assert.Contains("120", Assert.Single(notifications.Errors).Message);
    }

    [Fact]
    public async Task Admin_verify_pin_does_not_prompt_or_call_service()
    {
        var client = new FakeAgentServiceClient();
        var prompt = new FakePinPromptService();
        var notifications = new FakeNotificationService();
        var vm = Create(admin: true, client: client, prompt: prompt, notifications: notifications);

        var result = await vm.VerifyPinAsync();

        Assert.True(result.Succeeded);
        Assert.Empty(prompt.Requests);
        Assert.Empty(client.Requests);
        Assert.Contains("не требуется", Assert.Single(notifications.Infos).Message);
    }

    [Fact]
    public async Task Refresh_status_uses_client_and_navigation_commands_forward_calls()
    {
        var client = new FakeAgentServiceClient();
        var navigation = new FakeNavigation();
        var settingsAccess = new FakeSettingsAccessService();
        var vm = Create(
            client: client,
            navigation: navigation,
            settingsAccess: settingsAccess);

        await vm.RefreshStatusAsync();

        Assert.True(vm.HasStatus);
        Assert.Equal(1, client.SummaryStatusCalls);
        Assert.Equal(0, client.StatusCalls);

        vm.ShowMainWindowCommand.Execute(null);
        vm.HideCommand.Execute(null);
        vm.ExitCommand.Execute(null);
        vm.OpenSettingsCommand.Execute(null);
        vm.OpenStatisticsCommand.Execute(null);
        vm.OpenExtraTimeDialogCommand.Execute(null);
        await Task.Delay(50);

        Assert.Equal(1, navigation.ShowMainCalls);
        Assert.Equal(1, navigation.HideMainCalls);
        Assert.Equal(1, navigation.ShutdownCalls);
        Assert.Equal(1, navigation.ShowExtraTimeDialogCalls);
        Assert.Equal([SettingsTab.Limits, SettingsTab.Statistics], settingsAccess.RequestedTabs);
    }

    [Fact]
    public async Task Open_extra_time_dialog_command_reports_navigation_error()
    {
        var navigation = new FakeNavigation
        {
            ShowExtraTimeDialogHandler = () =>
                Task.FromException(new InvalidOperationException("Диалог не открылся.")),
        };
        var notifications = new FakeNotificationService();
        var vm = Create(navigation: navigation, notifications: notifications);

        vm.OpenExtraTimeDialogCommand.Execute(null);
        for (var attempt = 0; attempt < 50 && notifications.Errors.Count == 0; attempt++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(1, navigation.ShowExtraTimeDialogCalls);
        var error = Assert.Single(notifications.Errors);
        Assert.Equal("Добавить время", error.Title);
        Assert.Contains("Диалог не открылся.", error.Message);
    }

    [Fact]
    public void Refresh_status_raises_events_on_captured_synchronization_context()
    {
        var response = new TaskCompletionSource<IpcResponse>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeAgentServiceClient
        {
            SummaryStatusHandler = _ => response.Task,
        };
        var vm = Create(client: client);
        SynchronizationContext? observedContext = null;
        PumpSynchronizationContext? context = null;

        RunOnPumpContext(current =>
        {
            context = current;
            vm.ExhaustedRaised += () => observedContext = SynchronizationContext.Current;
            var task = vm.RefreshStatusAsync();
            response.SetResult(AppTestData.OkSummary(isExhausted: true));
            current.PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        });

        Assert.True(vm.IsExhausted);
        Assert.Same(context, observedContext);
    }

    [Fact]
    public void Grant_extra_time_raises_status_changes_on_captured_synchronization_context()
    {
        var response = new TaskCompletionSource<IpcResponse>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeAgentServiceClient
        {
            GrantHandler = (_, _, _) => response.Task,
        };
        var vm = Create(admin: true, client: client);
        SynchronizationContext? observedContext = null;
        var observedProperty = false;
        PumpSynchronizationContext? context = null;

        RunOnPumpContext(current =>
        {
            context = current;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AgentStatusViewModel.IsExhausted))
                {
                    observedProperty = true;
                    observedContext = SynchronizationContext.Current;
                }
            };
            var task = vm.GrantExtraTimeAsync();
            response.SetResult(AppTestData.OkStatus(isExhausted: true));
            current.PumpUntil(() => task.IsCompleted);
            var result = task.GetAwaiter().GetResult();
            Assert.True(result.Succeeded);
        });

        Assert.True(observedProperty);
        Assert.True(vm.IsExhausted);
        Assert.Same(context, observedContext);
    }

    [Fact]
    public void Telegram_approval_flag_is_updated_from_status_summary()
    {
        var vm = Create();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.False(vm.TelegramApprovalAvailable);

        vm.ApplyStatus(AppTestData.Summary(telegramApprovalAvailable: true));

        Assert.True(vm.TelegramApprovalAvailable);
        Assert.Contains(nameof(AgentStatusViewModel.TelegramApprovalAvailable), changed);

        vm.ApplyStatus(AppTestData.Summary(telegramApprovalAvailable: false));

        Assert.False(vm.TelegramApprovalAvailable);
    }

    [Fact]
    public async Task Request_extra_time_approval_validates_minutes_and_maps_service_errors()
    {
        var client = new FakeAgentServiceClient();
        var vm = Create(client: client);

        var invalid = await vm.RequestExtraTimeApprovalAsync(0);

        Assert.False(invalid.Succeeded);
        Assert.Contains("1 до 1440", invalid.ErrorMessage);
        Assert.Null(invalid.Request);
        Assert.Empty(client.Requests);

        var expected = AppTestData.ExtraTimeRequest(id: "req-42", minutes: 25);
        client.RequestExtraTimeApprovalHandler = (minutes, _) => Task.FromResult(
            minutes == 25
                ? IpcResponse.OkExtraTimeRequest(expected)
                : IpcResponse.Error(IpcErrorCodes.InvalidRequest, "Неожиданное время."));

        var ok = await vm.RequestExtraTimeApprovalAsync(25);

        Assert.True(ok.Succeeded);
        Assert.Null(ok.ErrorMessage);
        Assert.Same(expected, ok.Request);
        var request = Assert.IsType<RequestExtraTimeApprovalRequest>(Assert.Single(client.Requests));
        Assert.Equal(25, request.Minutes);

        client.RequestExtraTimeApprovalHandler = (_, _) => Task.FromResult(
            IpcResponse.Error(
                IpcErrorCodes.InvalidRequest,
                "Превышен лимит заявок на дополнительное время: не более 3 в час."));
        var failed = await vm.RequestExtraTimeApprovalAsync(25);

        Assert.False(failed.Succeeded);
        Assert.Contains("не более 3 в час", failed.ErrorMessage);
        Assert.Null(failed.Request);

        client.RequestExtraTimeApprovalHandler = (_, _) => Task.FromResult(IpcResponse.Accepted());
        var empty = await vm.RequestExtraTimeApprovalAsync(25);

        Assert.False(empty.Succeeded);
        Assert.Contains("не вернула заявку", empty.ErrorMessage);
    }

    [Fact]
    public async Task Approval_status_validates_id_and_maps_response_and_errors()
    {
        var client = new FakeAgentServiceClient();
        var vm = Create(client: client);

        var emptyId = await vm.GetExtraTimeApprovalStatusAsync("   ");

        Assert.False(emptyId.Succeeded);
        Assert.Contains("идентификатор", emptyId.ErrorMessage);
        Assert.Empty(client.Requests);

        var expected = AppTestData.ExtraTimeRequest(
            id: "req-7",
            status: ExtraTimeRequestStatus.Approved,
            decidedAtUtc: AppTestData.Now.AddMinutes(1));
        client.GetExtraTimeApprovalStatusHandler = (requestId, _) => Task.FromResult(
            requestId == "req-7"
                ? IpcResponse.OkExtraTimeRequest(expected)
                : IpcResponse.Error(IpcErrorCodes.InvalidRequest, "Заявка не найдена."));

        var ok = await vm.GetExtraTimeApprovalStatusAsync(" req-7 ");

        Assert.True(ok.Succeeded);
        Assert.Same(expected, ok.Request);
        var statusRequest = Assert.IsType<ExtraTimeApprovalStatusRequest>(
            Assert.Single(client.Requests));
        Assert.Equal("req-7", statusRequest.RequestId);

        client.GetExtraTimeApprovalStatusHandler = (_, _) => Task.FromResult(
            IpcResponse.Error(IpcErrorCodes.AccessDenied, "Статус заявки недоступен."));
        var failed = await vm.GetExtraTimeApprovalStatusAsync("req-7");

        Assert.False(failed.Succeeded);
        Assert.Equal("Статус заявки недоступен.", failed.ErrorMessage);
        Assert.Null(failed.Request);

        client.GetExtraTimeApprovalStatusHandler = (_, _) => Task.FromResult(IpcResponse.Accepted());
        var empty = await vm.GetExtraTimeApprovalStatusAsync("req-7");

        Assert.False(empty.Succeeded);
        Assert.Contains("не вернула статус", empty.ErrorMessage);
    }

    private static void ApplyStatus(
        AgentStatusViewModel vm,
        bool isExhausted,
        long limitMs = 180 * 60_000L,
        long remainingMs = 600_000)
    {
        vm.ApplyStatus(AppTestData.Summary(
            limitMs: limitMs,
            remainingMs: remainingMs,
            isExhausted: isExhausted));
    }

    private static void RunOnPumpContext(Action<PumpSynchronizationContext> action)
    {
        using var context = new PumpSynchronizationContext();
        Exception? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                action(context);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(null);
                context.Complete();
            }
        })
        {
            IsBackground = true,
        };

        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(10)))
        {
            context.Complete();
            throw new TimeoutException("Тест не завершился за 10 с.");
        }

        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }

    private sealed class PumpSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly AutoResetEvent _work = new(false);
        private bool _completed;

        public override void Post(SendOrPostCallback d, object? state)
        {
            if (_completed)
            {
                return;
            }

            _queue.Enqueue((d, state));
            _work.Set();
        }

        public void PumpUntil(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new TimeoutException("Ожидаемое продолжение не выполнено в контексте.");
                }

                _work.WaitOne(TimeSpan.FromMilliseconds(10));
                while (_queue.TryDequeue(out var item))
                {
                    var previous = Current;
                    SetSynchronizationContext(this);
                    try
                    {
                        item.Callback(item.State);
                    }
                    finally
                    {
                        SetSynchronizationContext(previous);
                    }
                }
            }
        }

        public void Complete() => _completed = true;

        public void Dispose() => _work.Dispose();
    }
}
