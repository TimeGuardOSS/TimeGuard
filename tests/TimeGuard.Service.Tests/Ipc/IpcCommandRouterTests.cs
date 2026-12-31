using Microsoft.Extensions.Logging.Abstractions;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc;
using TimeGuard.Service.Security;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class IpcCommandRouterTests
{
    private sealed record TestRequest : IpcRequest
    {
        public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;
    }

    private sealed record UnknownRequest : IpcRequest
    {
        public override IpcAccessLevel AccessLevel => IpcAccessLevel.Authenticated;
    }

    private sealed record AdminRequest : IpcRequest
    {
        public override IpcAccessLevel AccessLevel => IpcAccessLevel.Administrator;
    }

    private sealed class StubHandler : IIpcCommandHandler
    {
        private readonly Func<IpcRequest, ClientIdentity, IpcResponse> _handle;

        public StubHandler(Type requestType, Func<IpcRequest, IpcResponse> handle)
            : this(requestType, (request, _) => handle(request))
        {
        }

        public StubHandler(Type requestType, Func<IpcRequest, ClientIdentity, IpcResponse> handle)
        {
            RequestType = requestType;
            _handle = handle;
        }

        public Type RequestType { get; }

        public int Calls { get; private set; }

        public IpcResponse Handle(IpcRequest request, ClientIdentity identity)
        {
            Calls++;
            return _handle(request, identity);
        }
    }

    private static IpcCommandRouter CreateRouter(
        params IIpcCommandHandler[] handlers) =>
        CreateRouter(new FakePinService(), handlers);

    private static IpcCommandRouter CreateRouter(
        FakePinService pinService,
        params IIpcCommandHandler[] handlers) =>
        new(handlers, pinService, NullLogger<IpcCommandRouter>.Instance);

    [Fact]
    public void Router_rejects_duplicate_handlers_for_same_request_type()
    {
        var first = new StubHandler(typeof(TestRequest), _ => IpcResponse.Ok(EmptyStatus()));
        var second = new StubHandler(typeof(TestRequest), _ => IpcResponse.Ok(EmptyStatus()));

        Assert.Throws<InvalidOperationException>(() => CreateRouter(first, second));
    }

    [Fact]
    public void Router_maps_argument_and_format_errors_to_invalid_request()
    {
        var argumentRouter = CreateRouter(new StubHandler(
            typeof(TestRequest),
            _ => throw new ArgumentOutOfRangeException("value")));
        var argument = argumentRouter.Handle(new TestRequest(), FakeClientIdentityProvider.Child);
        Assert.False(argument.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, argument.ErrorCode);

        var formatRouter = CreateRouter(new StubHandler(
            typeof(TestRequest),
            _ => throw new FormatException("bad format")));
        var format = formatRouter.Handle(new TestRequest(), FakeClientIdentityProvider.Child);
        Assert.False(format.Success);
        Assert.Equal(IpcErrorCodes.InvalidRequest, format.ErrorCode);
        Assert.Equal("bad format", format.ErrorMessage);
    }

    [Fact]
    public void Router_maps_storage_errors_and_unexpected_errors()
    {
        var storageRouter = CreateRouter(new StubHandler(
            typeof(TestRequest),
            _ => throw new IOException("disk full")));
        var storage = storageRouter.Handle(new TestRequest(), FakeClientIdentityProvider.Child);
        Assert.False(storage.Success);
        Assert.Equal(IpcErrorCodes.StorageError, storage.ErrorCode);

        var internalRouter = CreateRouter(new StubHandler(
            typeof(TestRequest),
            _ => throw new InvalidOperationException("bug")));
        var internalError = internalRouter.Handle(new TestRequest(), FakeClientIdentityProvider.Child);
        Assert.False(internalError.Success);
        Assert.Equal(IpcErrorCodes.InternalError, internalError.ErrorCode);
        Assert.DoesNotContain("bug", internalError.ErrorMessage);
    }

    [Fact]
    public void Router_checks_protocol_version_authorization_and_unknown_command()
    {
        var router = CreateRouter(new StubHandler(typeof(TestRequest), _ => IpcResponse.Ok(EmptyStatus())));

        var version = router.Handle(
            new TestRequest { ProtocolVersion = IpcProtocol.Version + 1 },
            FakeClientIdentityProvider.Child);
        Assert.Equal(IpcErrorCodes.ProtocolMismatch, version.ErrorCode);

        var unknown = router.Handle(new UnknownRequest(), FakeClientIdentityProvider.Child);
        Assert.Equal(IpcErrorCodes.InvalidRequest, unknown.ErrorCode);

        var anonymous = router.Handle(
            new TestRequest(),
            FakeClientIdentityProvider.Child with { Sid = null });
        Assert.Equal(IpcErrorCodes.AccessDenied, anonymous.ErrorCode);

        var adminOnlyRouter = CreateRouter(new StubHandler(
            typeof(AdminRequest),
            _ => IpcResponse.Ok(EmptyStatus())));
        var child = adminOnlyRouter.Handle(new AdminRequest(), FakeClientIdentityProvider.Child);
        Assert.Equal(IpcErrorCodes.AccessDenied, child.ErrorCode);

        var admin = adminOnlyRouter.Handle(new AdminRequest(), FakeClientIdentityProvider.Admin);
        Assert.True(admin.Success);
    }

    [Fact]
    public void Authorization_allows_status_pin_protected_with_pin_and_admin_only_for_admin()
    {
        Assert.False(IpcAuthorization.IsAuthenticated(FakeClientIdentityProvider.Child with { Sid = " " }));
        Assert.True(IpcAuthorization.IsAuthenticated(FakeClientIdentityProvider.Child));
        Assert.True(IpcAuthorization.CanExecute(FakeClientIdentityProvider.Child, new StatusRequest()));
        Assert.False(IpcAuthorization.CanExecute(
            FakeClientIdentityProvider.Child,
            new SetResetHourRequest { ResetHour = 5 }));
        Assert.True(IpcAuthorization.CanExecute(
            FakeClientIdentityProvider.Child,
            new SetResetHourRequest { ResetHour = 5 },
            pinVerified: true));
        Assert.True(IpcAuthorization.CanExecute(
            FakeClientIdentityProvider.Admin,
            new SetResetHourRequest { ResetHour = 5 }));

        // Смена PIN — только администратору, даже с подтверждённым PIN.
        Assert.False(IpcAuthorization.CanExecute(
            FakeClientIdentityProvider.Child,
            new SetPinRequest { NewPin = "1234" },
            pinVerified: true));
        Assert.True(IpcAuthorization.CanExecute(
            FakeClientIdentityProvider.Admin,
            new SetPinRequest { NewPin = "1234" }));

        // Администратор без SID (неопознанный клиент) не допускается ни к одной команде.
        var unauthenticatedAdmin = FakeClientIdentityProvider.Admin with { Sid = "" };
        Assert.False(IpcAuthorization.CanExecute(unauthenticatedAdmin, new StatusRequest()));
        Assert.False(IpcAuthorization.CanExecute(
            unauthenticatedAdmin,
            new GrantExtraTimeRequest()));
        Assert.False(IpcAuthorization.CanExecute(
            unauthenticatedAdmin,
            new SetPinRequest { NewPin = "1234" }));
    }

    [Fact]
    public void Router_requires_configured_pin_or_admin_for_pin_protected_commands()
    {
        var handler = new StubHandler(
            typeof(SetResetHourRequest),
            _ => IpcResponse.Ok(EmptyStatus()));
        var pinService = new FakePinService { IsPinSet = false };
        var router = CreateRouter(pinService, handler);

        var childWithoutPinConfigured = router.Handle(
            new SetResetHourRequest { ResetHour = 5 },
            FakeClientIdentityProvider.Child);
        Assert.Equal(IpcErrorCodes.AccessDenied, childWithoutPinConfigured.ErrorCode);
        Assert.Equal(0, handler.Calls);
        Assert.Equal(0, pinService.VerifyCalls);

        var adminWithoutPin = router.Handle(
            new SetResetHourRequest { ResetHour = 5 },
            FakeClientIdentityProvider.Admin);
        Assert.True(adminWithoutPin.Success);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(0, pinService.VerifyCalls);

        pinService.IsPinSet = true;
        var missingPin = router.Handle(
            new SetResetHourRequest { ResetHour = 5 },
            FakeClientIdentityProvider.Child);
        Assert.Equal(IpcErrorCodes.PinRequired, missingPin.ErrorCode);
        Assert.Equal(0, pinService.VerifyCalls);

        pinService.VerifyHandler = _ => new PinVerificationResult(PinVerificationStatus.Invalid, 2, null);
        var wrongPin = router.Handle(
            new SetResetHourRequest { ResetHour = 5, Pin = "0000" },
            FakeClientIdentityProvider.Child);
        Assert.Equal(IpcErrorCodes.PinInvalid, wrongPin.ErrorCode);
        Assert.Equal(1, pinService.VerifyCalls);
        Assert.Equal("0000", pinService.LastVerifiedPin);

        pinService.VerifyHandler = _ => new PinVerificationResult(
            PinVerificationStatus.LockedOut, 0, TimeSpan.FromSeconds(90));
        var locked = router.Handle(
            new SetResetHourRequest { ResetHour = 5, Pin = "1234" },
            FakeClientIdentityProvider.Child);
        Assert.Equal(IpcErrorCodes.PinLocked, locked.ErrorCode);

        pinService.VerifyHandler = _ => new PinVerificationResult(PinVerificationStatus.Success, 5, null);
        var correctPin = router.Handle(
            new SetResetHourRequest { ResetHour = 5, Pin = "1234" },
            FakeClientIdentityProvider.Child);
        Assert.True(correctPin.Success);
        Assert.Equal(2, handler.Calls);

        var childSetPin = router.Handle(
            new SetPinRequest { NewPin = "1234" },
            FakeClientIdentityProvider.Child);
        Assert.Equal(IpcErrorCodes.AccessDenied, childSetPin.ErrorCode);
        Assert.Equal(3, pinService.VerifyCalls);
    }

    [Fact]
    public void Router_allows_telemetry_without_pin_and_passes_sender_identity()
    {
        ClientIdentity? captured = null;
        var handler = new StubHandler(
            typeof(AgentTelemetryRequest),
            (request, identity) =>
            {
                captured = identity;
                return IpcResponse.Accepted();
            });
        var pinService = new FakePinService { IsPinSet = true };
        var router = CreateRouter(pinService, handler);
        var identity = FakeClientIdentityProvider.Child with { SessionId = 3 };

        var response = router.Handle(new AgentTelemetryRequest(), identity);

        Assert.True(response.Success);
        Assert.Null(response.Status);
        Assert.Equal(identity, captured);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(0, pinService.VerifyCalls);

        var anonymous = router.Handle(
            new AgentTelemetryRequest(),
            identity with { Sid = null });
        Assert.Equal(IpcErrorCodes.AccessDenied, anonymous.ErrorCode);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(0, pinService.VerifyCalls);
    }

    private static IpcStatusSnapshot EmptyStatus() => new()
    {
        Settings = new IpcSettingsSnapshot(),
        Accounting = new IpcAccountingSnapshot(),
    };
}
