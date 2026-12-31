using TimeGuard.Agent;
using TimeGuard.App.Core.Services;
using TimeGuard.Ipc;
using TimeGuard.Ipc.Contracts;

namespace TimeGuard.App.Tests;

public sealed class PinGateTests
{
    private static IpcResponse Invalid() =>
        IpcResponse.Error(IpcErrorCodes.PinInvalid, "Неверный PIN. Осталось попыток: 4.");

    [Fact]
    public async Task Retries_after_pin_invalid_and_passes_error_to_next_prompt()
    {
        var client = new FakeAgentServiceClient();
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue("0000");
        prompt.Responses.Enqueue("4826");
        var gate = new PinGate(client, prompt);
        var pins = new List<string>();

        var result = await gate.AuthorizeAsync("Добавить время", "Введите PIN", pin =>
        {
            pins.Add(pin);
            return Task.FromResult(pin == "4826"
                ? IpcResponse.Accepted()
                : Invalid());
        });

        Assert.True(result.Succeeded);
        Assert.Equal("4826", result.Pin);
        Assert.Equal(["0000", "4826"], pins);
        Assert.Equal(2, prompt.Requests.Count);
        Assert.Null(prompt.Requests[0].ErrorMessage);
        Assert.Contains("4", prompt.Requests[1].ErrorMessage);
    }

    [Fact]
    public async Task Cancel_returns_cancelled_without_calling_action()
    {
        var client = new FakeAgentServiceClient();
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue(null);
        var gate = new PinGate(client, prompt);
        var called = false;

        var result = await gate.AuthorizeAsync("t", "m", _ =>
        {
            called = true;
            return Task.FromResult(IpcResponse.Accepted());
        });

        Assert.Equal(PinGateStatus.Cancelled, result.Status);
        Assert.False(called);
    }

    [Fact]
    public async Task Blank_pin_repeats_prompt_without_action()
    {
        var client = new FakeAgentServiceClient();
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue("   ");
        prompt.Responses.Enqueue("4826");
        var gate = new PinGate(client, prompt);
        var calls = 0;

        var result = await gate.AuthorizeAsync("t", "m", _ =>
        {
            calls++;
            return Task.FromResult(IpcResponse.Accepted());
        });

        Assert.True(result.Succeeded);
        Assert.Equal(1, calls);
        Assert.Equal("Введите PIN.", prompt.Requests[1].ErrorMessage);
    }

    [Fact]
    public async Task Locked_and_access_errors_stop_retries()
    {
        var client = new FakeAgentServiceClient();
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue("0000");
        var gate = new PinGate(client, prompt);

        var locked = await gate.AuthorizeAsync(
            "t",
            "m",
            _ => Task.FromResult(IpcResponse.Error(IpcErrorCodes.PinLocked, "Повторите через 120 с.")));

        Assert.Equal(PinGateStatus.Failed, locked.Status);
        Assert.Contains("120", locked.ErrorMessage);
        Assert.Single(prompt.Requests);

        prompt.Responses.Enqueue("0000");
        var denied = await gate.AuthorizeAsync(
            "t",
            "m",
            _ => Task.FromResult(IpcResponse.Error(IpcErrorCodes.AccessDenied, "Нет доступа.")));

        Assert.Equal(PinGateStatus.Failed, denied.Status);
        Assert.Equal("Нет доступа.", denied.ErrorMessage);
        Assert.Equal(2, prompt.Requests.Count);
    }

    [Fact]
    public async Task Transport_exception_is_converted_to_readable_failure()
    {
        var client = new FakeAgentServiceClient();
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue("4826");
        var gate = new PinGate(client, prompt);

        var result = await gate.AuthorizeAsync(
            "t",
            "m",
            _ => Task.FromException<IpcResponse>(new IOException("pipe broken")));

        Assert.Equal(PinGateStatus.Failed, result.Status);
        Assert.Contains("pipe broken", result.ErrorMessage);
        Assert.Single(prompt.Requests);
    }

    [Fact]
    public async Task Verify_uses_verify_pin_request()
    {
        var client = new FakeAgentServiceClient();
        var prompt = new FakePinPromptService();
        prompt.Responses.Enqueue("4826");
        var gate = new PinGate(client, prompt);

        var result = await gate.VerifyAsync("Настройки", "Введите PIN");

        Assert.True(result.Succeeded);
        var request = Assert.IsType<VerifyPinRequest>(Assert.Single(client.Requests));
        Assert.Equal("4826", request.Pin);
    }
}
