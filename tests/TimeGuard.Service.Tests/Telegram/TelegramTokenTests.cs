namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramTokenTests
{
    [Theory]
    [InlineData("1:a")]
    [InlineData("123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123")]
    [InlineData("999999999999999999:abc_DEF-123")]
    public void Valid_tokens_are_accepted(string token)
    {
        Assert.True(TimeGuard.Service.Telegram.TelegramToken.IsValid(token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("123456")]
    [InlineData(":abc")]
    [InlineData("abc:def")]
    [InlineData("0:abc")]
    [InlineData("123:")]
    [InlineData("123:a b")]
    [InlineData("123:a/b")]
    [InlineData("123:a:b")]
    [InlineData("123456789012345678901:abc")]
    [InlineData("123:а")]
    public void Invalid_tokens_are_rejected(string? token)
    {
        Assert.False(TimeGuard.Service.Telegram.TelegramToken.IsValid(token));
    }

    [Theory]
    [InlineData("TimeGuard_bot")]
    [InlineData("abc")]
    [InlineData("Bot123")]
    public void Valid_usernames_are_accepted(string username)
    {
        Assert.True(TimeGuard.Service.Telegram.TelegramToken.IsValidUsername(username));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("@TimeGuard_bot")]
    [InlineData("TimeGuard-bot")]
    [InlineData("бот")]
    public void Invalid_usernames_are_rejected(string? username)
    {
        Assert.False(TimeGuard.Service.Telegram.TelegramToken.IsValidUsername(username));
    }
}
