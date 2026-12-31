using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;
using TimeGuard.Service.Ipc.Commands;
using TimeGuard.Service.Security;

namespace TimeGuard.Service.Tests.Ipc;

public sealed class VerifyPinCommandHandlerTests
{
    private static VerifyPinCommandHandler Create(FakePinService pinService) => new(pinService);

    [Fact]
    public void VerifyPin_requires_configured_pin_without_calling_verifier()
    {
        var pinService = new FakePinService { IsPinSet = false };
        var handler = Create(pinService);

        var response = handler.Handle(
            new VerifyPinRequest { Pin = "1234" },
            FakeClientIdentityProvider.Child);

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.PinRequired, response.ErrorCode);
        Assert.Equal(0, pinService.VerifyCalls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void VerifyPin_empty_pin_requires_pin_without_spending_attempt(string? pin)
    {
        var pinService = new FakePinService { IsPinSet = true };
        var handler = Create(pinService);

        var response = handler.Handle(
            new VerifyPinRequest { Pin = pin },
            FakeClientIdentityProvider.Child);

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.PinRequired, response.ErrorCode);
        Assert.Equal(0, pinService.VerifyCalls);
    }

    [Fact]
    public void VerifyPin_success_returns_accepted_without_status_and_forwards_pin()
    {
        var pinService = new FakePinService { IsPinSet = true };
        var handler = Create(pinService);

        var response = handler.Handle(
            new VerifyPinRequest { Pin = "4826" },
            FakeClientIdentityProvider.Child);

        Assert.True(response.Success);
        Assert.Null(response.ErrorCode);
        Assert.Null(response.Status);
        Assert.Null(response.Statistics);
        Assert.Null(response.Applications);
        Assert.Equal(1, pinService.VerifyCalls);
        Assert.Equal("4826", pinService.LastVerifiedPin);
    }

    [Fact]
    public void VerifyPin_invalid_pin_reports_remaining_attempts()
    {
        var pinService = new FakePinService
        {
            IsPinSet = true,
            VerifyHandler = _ => new PinVerificationResult(PinVerificationStatus.Invalid, 2, null),
        };
        var handler = Create(pinService);

        var response = handler.Handle(
            new VerifyPinRequest { Pin = "0000" },
            FakeClientIdentityProvider.Child);

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.PinInvalid, response.ErrorCode);
        Assert.Contains("2", response.ErrorMessage);
        Assert.Equal("0000", pinService.LastVerifiedPin);
    }

    [Fact]
    public void VerifyPin_locked_out_reports_retry_after_in_seconds()
    {
        var pinService = new FakePinService
        {
            IsPinSet = true,
            VerifyHandler = _ => new PinVerificationResult(
                PinVerificationStatus.LockedOut,
                0,
                TimeSpan.FromSeconds(120)),
        };
        var handler = Create(pinService);

        var response = handler.Handle(
            new VerifyPinRequest { Pin = "0000" },
            FakeClientIdentityProvider.Child);

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.PinLocked, response.ErrorCode);
        Assert.Contains("120", response.ErrorMessage);
    }

    [Fact]
    public void VerifyPin_not_configured_result_is_reported_as_pin_required()
    {
        var pinService = new FakePinService
        {
            IsPinSet = true,
            VerifyHandler = _ => new PinVerificationResult(PinVerificationStatus.NotConfigured, 5, null),
        };
        var handler = Create(pinService);

        var response = handler.Handle(
            new VerifyPinRequest { Pin = "1234" },
            FakeClientIdentityProvider.Child);

        Assert.False(response.Success);
        Assert.Equal(IpcErrorCodes.PinRequired, response.ErrorCode);
    }
}
