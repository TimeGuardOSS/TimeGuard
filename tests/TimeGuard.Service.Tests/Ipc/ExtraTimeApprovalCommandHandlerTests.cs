using TimeGuard.Core;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Ipc.Commands;
using TimeGuard.Service.Telegram;
using TimeGuard.Service.Tests.Monitoring;
using TimeGuard.Service.Tests.Telegram;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class ExtraTimeApprovalCommandHandlerTests
{
    private const string TokenA = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";
    private const long ChatId = 987654321;

    private static IpcStatusProvider CreateStatusProvider(
        FakeRuntimeState runtime,
        FakeTelegramBotService? telegram = null)
    {
        var settings = new FakeSettingsService();
        settings.Initialize(TimeGuardSettings.CreateDefault());
        return new IpcStatusProvider(
            settings,
            runtime,
            new FakePinService(),
            telegram ?? new FakeTelegramBotService());
    }

    [Fact]
    public void Request_handler_passes_requester_identity_and_minutes_and_returns_snapshot()
    {
        var service = new FakeExtraTimeRequestService
        {
            Snapshot = new IpcExtraTimeRequestSnapshot
            {
                Id = "req-1",
                Minutes = 25,
                Status = ExtraTimeRequestStatus.Pending,
                CreatedAtUtc = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero),
                ExpiresAtUtc = new DateTimeOffset(2026, 12, 28, 10, 10, 0, TimeSpan.Zero),
            },
        };
        var handler = new RequestExtraTimeApprovalCommandHandler(service);
        var child = FakeClientIdentityProvider.Child;

        var response = handler.Handle(
            new RequestExtraTimeApprovalRequest { Minutes = 25 },
            child);

        Assert.True(response.Success);
        Assert.Same(service.Snapshot, response.ExtraTimeRequest);
        Assert.Equal(1, service.CreateCalls);
        Assert.Equal(child.Sid, service.LastRequesterSid);
        Assert.Equal(child.UserName, service.LastRequesterName);
        Assert.Equal(25, service.LastMinutes);
        Assert.Equal(typeof(RequestExtraTimeApprovalRequest), handler.RequestType);
    }

    [Fact]
    public void Request_handler_maps_unavailable_telegram_to_invalid_request()
    {
        var service = new FakeExtraTimeRequestService
        {
            CreateHandler = (_, _, _) => throw new InvalidOperationException(
                "Удалённое одобрение через Telegram недоступно."),
        };
        var handler = new RequestExtraTimeApprovalCommandHandler(service);

        var response = handler.Handle(
            new RequestExtraTimeApprovalRequest(),
            FakeClientIdentityProvider.Child);

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, response.ErrorCode);
        Assert.Contains("Telegram", response.ErrorMessage);
    }

    [Fact]
    public void Request_handler_rejects_unauthenticated_identity()
    {
        var service = new FakeExtraTimeRequestService();
        var handler = new RequestExtraTimeApprovalCommandHandler(service);

        var response = handler.Handle(
            new RequestExtraTimeApprovalRequest(),
            FakeClientIdentityProvider.Child with { Sid = null });

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.AccessDenied, response.ErrorCode);
        Assert.Equal(0, service.CreateCalls);
    }

    [Fact]
    public void Status_handler_allows_creator_and_administrator_and_hides_other_users_status()
    {
        var view = new ExtraTimeRequestStatusView(
            FakeClientIdentityProvider.Child.Sid!,
            new IpcExtraTimeRequestSnapshot
            {
                Id = "req-1",
                Minutes = 15,
                Status = ExtraTimeRequestStatus.Pending,
                CreatedAtUtc = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero),
                ExpiresAtUtc = new DateTimeOffset(2026, 12, 28, 10, 10, 0, TimeSpan.Zero),
            });
        var service = new FakeExtraTimeRequestService { StatusView = view };
        var handler = new ExtraTimeApprovalStatusCommandHandler(service);
        var request = new ExtraTimeApprovalStatusRequest { RequestId = " req-1 " };

        var ownerResponse = handler.Handle(request, FakeClientIdentityProvider.Child);
        var adminResponse = handler.Handle(request, FakeClientIdentityProvider.Admin);
        var otherResponse = handler.Handle(
            request,
            FakeClientIdentityProvider.Child with
            {
                Sid = "S-1-5-21-1000-2000-3000-1002",
                UserName = @"TESTPC\OtherChild",
            });

        Assert.True(ownerResponse.Success);
        Assert.Same(view.Snapshot, ownerResponse.ExtraTimeRequest);
        Assert.True(adminResponse.Success);
        Assert.Same(view.Snapshot, adminResponse.ExtraTimeRequest);
        Assert.False(otherResponse.Success);
        Assert.Equal(IpcErrorCodes.AccessDenied, otherResponse.ErrorCode);
        Assert.Null(otherResponse.ExtraTimeRequest);
        Assert.Equal(typeof(ExtraTimeApprovalStatusRequest), handler.RequestType);
    }

    [Fact]
    public void Cancel_handler_passes_request_id_and_requester_sid_and_maps_result()
    {
        var snapshot = new IpcExtraTimeRequestSnapshot
        {
            Id = "req-1",
            Minutes = 15,
            Status = ExtraTimeRequestStatus.Cancelled,
            CreatedAtUtc = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero),
            ExpiresAtUtc = new DateTimeOffset(2026, 12, 28, 10, 10, 0, TimeSpan.Zero),
            DecidedAtUtc = new DateTimeOffset(2026, 12, 28, 10, 1, 0, TimeSpan.Zero),
        };
        var service = new FakeExtraTimeRequestService
        {
            Snapshot = snapshot,
            CancelHandler = (requestId, requesterSid) =>
            {
                Assert.Equal("req-1", requestId);
                Assert.Equal(FakeClientIdentityProvider.Child.Sid, requesterSid);
                return snapshot;
            },
        };
        var handler = new CancelExtraTimeApprovalCommandHandler(service);

        var response = handler.Handle(
            new CancelExtraTimeApprovalRequest { RequestId = " req-1 " },
            FakeClientIdentityProvider.Child);

        Assert.True(response.Success);
        Assert.Equal(snapshot, response.ExtraTimeRequest);
        Assert.Equal(1, service.CancelRequestCalls);
        Assert.Equal(FakeClientIdentityProvider.Child.Sid, service.LastCancelRequesterSid);
        Assert.Equal(typeof(CancelExtraTimeApprovalRequest), handler.RequestType);
    }

    [Fact]
    public void Cancel_handler_rejects_missing_id_unauthorized_and_service_errors()
    {
        var service = new FakeExtraTimeRequestService
        {
            CancelHandler = (_, _) => throw new InvalidOperationException("Заявка уже обработана."),
        };
        var handler = new CancelExtraTimeApprovalCommandHandler(service);

        var anonymous = handler.Handle(
            new CancelExtraTimeApprovalRequest { RequestId = "req-1" },
            FakeClientIdentityProvider.Child with { Sid = null });
        Assert.False(anonymous.Success);
        Assert.Equal(IpcErrorCodes.AccessDenied, anonymous.ErrorCode);
        Assert.Equal(0, service.CancelRequestCalls);

        var empty = handler.Handle(
            new CancelExtraTimeApprovalRequest { RequestId = " " },
            FakeClientIdentityProvider.Child);
        Assert.False(empty.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, empty.ErrorCode);

        var failed = handler.Handle(
            new CancelExtraTimeApprovalRequest { RequestId = "req-1" },
            FakeClientIdentityProvider.Child);
        Assert.False(failed.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, failed.ErrorCode);
        Assert.Contains("обработана", failed.ErrorMessage);
        Assert.Equal(1, service.CancelRequestCalls);
    }

    [Fact]
    public void Status_handler_rejects_empty_or_missing_request()
    {
        var service = new FakeExtraTimeRequestService();
        var handler = new ExtraTimeApprovalStatusCommandHandler(service);

        var empty = handler.Handle(
            new ExtraTimeApprovalStatusRequest { RequestId = "  " },
            FakeClientIdentityProvider.Child);
        var missing = handler.Handle(
            new ExtraTimeApprovalStatusRequest { RequestId = "missing" },
            FakeClientIdentityProvider.Child);

        Assert.False(empty.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, empty.ErrorCode);
        Assert.False(missing.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, missing.ErrorCode);
        Assert.Equal(1, service.StatusCalls);
    }

    [Fact]
    public void Grant_handler_cancels_active_request_before_granting_local_time()
    {
        var runtime = new FakeRuntimeState();
        var requests = new FakeExtraTimeRequestService();
        var cancelObservedBeforeGrant = false;
        runtime.GrantHandler = _ =>
        {
            cancelObservedBeforeGrant = requests.CancelCalls > 0;
            return runtime.Status;
        };
        var handler = new GrantExtraTimeCommandHandler(
            runtime,
            CreateStatusProvider(runtime),
            requests);

        var response = handler.Handle(
            new GrantExtraTimeRequest { Minutes = 15 },
            FakeClientIdentityProvider.Admin);

        Assert.True(response.Success);
        Assert.True(cancelObservedBeforeGrant);
        Assert.Equal(1, requests.CancelCalls);
        Assert.Equal(1, runtime.GrantCalls);
        Assert.Equal([TimeSpan.FromMinutes(15)], runtime.GrantedExtras);
    }

    [Fact]
    public async Task Local_grant_through_handler_cancels_real_active_request()
    {
        var settings = new TelegramSettings
        {
            Token = TokenA,
            BotUsername = "TimeGuardTestBot",
            ChatId = ChatId,
            ChatTitle = "Родитель",
        };
        using var context = new TelegramBotTestContext(initialSettings: settings);
        context.Service.ReportTokenValid(TokenA, "TimeGuardTestBot");
        var created = context.RequestsService.CreateRequest(
            FakeClientIdentityProvider.Child.Sid!,
            "Иван",
            15);
        var runtime = context.RuntimeState;
        var handler = new GrantExtraTimeCommandHandler(
            runtime,
            CreateStatusProvider(runtime),
            context.RequestsService);

        var response = handler.Handle(
            new GrantExtraTimeRequest { Minutes = 30 },
            FakeClientIdentityProvider.Child with { IsAdministrator = false });

        Assert.True(response.Success);
        Assert.Equal(1, runtime.GrantCalls);
        Assert.Equal(ExtraTimeRequestStatus.Cancelled,
            Assert.Single(context.LoadRequests().Requests).Request.Status);

        await context.RequestsService.HandleCallbackAsync(
            TokenA,
            new TelegramCallbackQuery
            {
                Id = "cb-late",
                Data = ExtraTimeCallbackData.ForApprove(created.Id),
                Message = new TelegramMessage
                {
                    MessageId = 1,
                    Chat = new TelegramChat { Id = ChatId },
                },
            });
        Assert.Equal(1, runtime.GrantCalls);
    }
}
