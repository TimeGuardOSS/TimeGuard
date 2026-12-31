using System.Net;
using System.Text;
using System.Text.Json;
using TimeGuard.Service.Telegram;

namespace TimeGuard.Service.Tests.Telegram;

public sealed class TelegramBotClientTests
{
    private const string Token = "123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghi-123";

    private sealed record CapturedRequest(
        HttpMethod Method,
        Uri Uri,
        string? Body,
        string? ContentType);

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string?, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHandler(Func<HttpRequestMessage, string?, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Requests.Add(new CapturedRequest(
                request.Method,
                request.RequestUri!,
                body,
                request.Content?.Headers.ContentType?.ToString()));
            return await _handler(request, body, cancellationToken).ConfigureAwait(false);
        }
    }

    private static HttpResponseMessage JsonResponse(
        string json,
        HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private static (TelegramBotClient Client, StubHandler Handler, HttpClient Http) CreateClient(
        Func<HttpRequestMessage, string?, CancellationToken, Task<HttpResponseMessage>> handler,
        TimeSpan? requestTimeout = null)
    {
        var stub = new StubHandler(handler);
        var http = new HttpClient(stub);
        var client = new TelegramBotClient(http, requestTimeout: requestTimeout);
        return (client, stub, http);
    }

    [Fact]
    public async Task GetMe_uses_get_parses_bot_info_and_keeps_token_out_of_errors()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""
            {"ok":true,"result":{"id":123456789,"is_bot":true,"first_name":"TimeGuard","username":"TimeGuard_Test_bot"}}
            """)));
        using var httpScope = http;

        var info = await client.GetMeAsync(Token);

        Assert.Equal(123456789, info.Id);
        Assert.True(info.IsBot);
        Assert.Equal("TimeGuard", info.FirstName);
        Assert.Equal("TimeGuard_Test_bot", info.Username);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("api.telegram.org", request.Uri.Host);
        Assert.Equal($"/bot{Token}/getMe", request.Uri.AbsolutePath);
        Assert.Null(request.Body);
    }

    [Fact]
    public async Task SendMessage_posts_json_with_inline_keyboard_and_returns_message()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""
            {"ok":true,"result":{"message_id":42,"chat":{"id":987654321,"type":"private","title":"Родитель"},"date":1735380000,"text":"Запрос"}}
            """)));
        using var httpScope = http;
        var keyboard = new[]
        {
            new[]
            {
                new TelegramInlineButton("Одобрить", "et:req-1:a"),
                new TelegramInlineButton("Отклонить", "et:req-1:d"),
            },
        };

        var message = await client.SendMessageAsync(Token, 987654321, "Запрос +15 мин", keyboard);

        Assert.Equal(42, message.MessageId);
        Assert.Equal(987654321, message.Chat.Id);
        Assert.Equal("Родитель", message.Chat.Title);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"/bot{Token}/sendMessage", request.Uri.AbsolutePath);
        using var document = JsonDocument.Parse(request.Body!);
        var root = document.RootElement;
        Assert.Equal(987654321, root.GetProperty("chat_id").GetInt64());
        Assert.Equal("Запрос +15 мин", root.GetProperty("text").GetString());
        Assert.False(root.TryGetProperty("parse_mode", out _));
        Assert.True(root.GetProperty("disable_web_page_preview").GetBoolean());
        Assert.True(root.GetProperty("link_preview_options").GetProperty("is_disabled").GetBoolean());
        var buttons = root.GetProperty("reply_markup").GetProperty("inline_keyboard")[0];
        Assert.Equal(2, buttons.GetArrayLength());
        Assert.Equal("Одобрить", buttons[0].GetProperty("text").GetString());
        Assert.Equal("et:req-1:a", buttons[0].GetProperty("callback_data").GetString());
        Assert.Equal("Отклонить", buttons[1].GetProperty("text").GetString());
        Assert.Equal("et:req-1:d", buttons[1].GetProperty("callback_data").GetString());
    }

    [Fact]
    public async Task SendMessage_without_keyboard_omits_reply_markup()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""
            {"ok":true,"result":{"message_id":1,"chat":{"id":100}}}
            """)));
        using var httpScope = http;

        await client.SendMessageAsync(Token, 100, "Текст");

        var request = Assert.Single(handler.Requests);
        using var document = JsonDocument.Parse(request.Body!);
        Assert.False(document.RootElement.TryGetProperty("reply_markup", out _));
        Assert.False(document.RootElement.TryGetProperty("parse_mode", out _));
    }

    [Fact]
    public async Task Html_parse_mode_is_sent_for_messages_edits_and_photo_captions()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""
            {"ok":true,"result":{"message_id":1,"chat":{"id":100},"text":"OK"}}
            """)));
        using var httpScope = http;

        await client.SendMessageAsync(
            Token,
            100,
            "<b>Статус</b>",
            parseMode: TelegramParseMode.Html);
        await client.EditMessageTextAsync(
            Token,
            100,
            5,
            "✅ <b>Одобрено</b>",
            parseMode: TelegramParseMode.Html);
        await client.SendPhotoAsync(
            Token,
            100,
            [1, 2, 3],
            "chart.png",
            "<b>График</b>",
            parseMode: TelegramParseMode.Html);

        Assert.Equal(3, handler.Requests.Count);
        using var send = JsonDocument.Parse(handler.Requests[0].Body!);
        Assert.Equal("HTML", send.RootElement.GetProperty("parse_mode").GetString());
        using var edit = JsonDocument.Parse(handler.Requests[1].Body!);
        Assert.Equal("HTML", edit.RootElement.GetProperty("parse_mode").GetString());
        var photo = handler.Requests[2].Body!;
        Assert.Contains("name=parse_mode", photo);
        Assert.Contains("HTML", photo);
        Assert.Contains("name=caption", photo);
        Assert.Contains("<b>График</b>", photo);
    }

    [Fact]
    public async Task SendPhoto_posts_multipart_png_with_optional_caption()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""
            {"ok":true,"result":{"message_id":77,"chat":{"id":987654321}}}
            """)));
        using var httpScope = http;
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        var message = await client.SendPhotoAsync(
            Token,
            987654321,
            png,
            "timeguard-status.png",
            "График статуса");

        Assert.Equal(77, message.MessageId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"/bot{Token}/sendPhoto", request.Uri.AbsolutePath);
        Assert.StartsWith("multipart/form-data", request.ContentType);
        Assert.Contains("name=chat_id", request.Body!);
        Assert.Contains("987654321", request.Body);
        Assert.Contains("name=photo", request.Body);
        Assert.Contains("filename=timeguard-status.png", request.Body);
        Assert.Contains("image/png", request.Body);
        Assert.Contains("name=caption", request.Body);
        Assert.Contains("График статуса", request.Body);
    }

    [Fact]
    public async Task SendPhoto_without_caption_omits_caption_part()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""
            {"ok":true,"result":{"message_id":78,"chat":{"id":100}}}
            """)));
        using var httpScope = http;

        await client.SendPhotoAsync(
            Token,
            100,
            [1, 2, 3],
            "chart.png",
            parseMode: TelegramParseMode.Html);

        var request = Assert.Single(handler.Requests);
        Assert.Contains("name=photo", request.Body!);
        Assert.Contains("filename=chart.png", request.Body);
        Assert.DoesNotContain("name=caption", request.Body);
        Assert.DoesNotContain("name=parse_mode", request.Body);
    }

    [Fact]
    public async Task GetUpdates_posts_polling_parameters_and_parses_messages_and_callbacks()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""
            {"ok":true,"result":[
              {"update_id":10,"message":{"message_id":7,"from":{"id":111,"is_bot":false,"first_name":"Parent"},"chat":{"id":987654321,"type":"private","title":"Родитель"},"date":1735380000,"text":"/start ABCD2345"}},
              {"update_id":11,"callback_query":{"id":"cb-1","from":{"id":111,"is_bot":false},"message":{"message_id":8,"chat":{"id":987654321,"type":"private"}},"data":"et:req-1:a"}}
            ]}
            """)));
        using var httpScope = http;

        var updates = await client.GetUpdatesAsync(Token, 11, 25);

        Assert.Equal(2, updates.Count);
        Assert.Equal(10, updates[0].UpdateId);
        Assert.Equal("/start ABCD2345", updates[0].Message!.Text);
        Assert.Equal(987654321, updates[0].Message!.Chat.Id);
        Assert.Equal("Родитель", updates[0].Message!.Chat.Title);
        Assert.Equal(11, updates[1].UpdateId);
        Assert.Equal("cb-1", updates[1].CallbackQuery!.Id);
        Assert.Equal("et:req-1:a", updates[1].CallbackQuery!.Data);
        Assert.Equal(8, updates[1].CallbackQuery!.Message!.MessageId);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"/bot{Token}/getUpdates", request.Uri.AbsolutePath);
        using var document = JsonDocument.Parse(request.Body!);
        var root = document.RootElement;
        Assert.Equal(11, root.GetProperty("offset").GetInt64());
        Assert.Equal(25, root.GetProperty("timeout").GetInt32());
        var allowed = root.GetProperty("allowed_updates");
        Assert.Collection(
            allowed.EnumerateArray(),
            item => Assert.Equal("message", item.GetString()),
            item => Assert.Equal("callback_query", item.GetString()));
    }

    [Fact]
    public async Task EditMessageText_posts_ids_text_and_keyboard()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""
            {"ok":true,"result":{"message_id":8,"chat":{"id":987654321},"text":"Одобрено"}}
            """)));
        using var httpScope = http;
        var keyboard = new[] { new[] { new TelegramInlineButton("Ок", "ok") } };

        var message = await client.EditMessageTextAsync(Token, 987654321, 8, "Одобрено", keyboard);

        Assert.Equal(8, message.MessageId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/bot{Token}/editMessageText", request.Uri.AbsolutePath);
        using var document = JsonDocument.Parse(request.Body!);
        var root = document.RootElement;
        Assert.Equal(987654321, root.GetProperty("chat_id").GetInt64());
        Assert.Equal(8, root.GetProperty("message_id").GetInt64());
        Assert.Equal("Одобрено", root.GetProperty("text").GetString());
        Assert.True(root.GetProperty("disable_web_page_preview").GetBoolean());
        Assert.True(root.GetProperty("link_preview_options").GetProperty("is_disabled").GetBoolean());
        Assert.Equal(
            "ok",
            root.GetProperty("reply_markup").GetProperty("inline_keyboard")[0][0].GetProperty("callback_data").GetString());
    }

    [Fact]
    public async Task SendChatAction_posts_typing_action_and_requires_true_result()
    {
        var (client, handler, http) = CreateClient((_, _, _) =>
            Task.FromResult(JsonResponse("""{"ok":true,"result":true}""")));
        using var httpScope = http;

        await client.SendChatActionAsync(Token, 987654321);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"/bot{Token}/sendChatAction", request.Uri.AbsolutePath);
        using var document = JsonDocument.Parse(request.Body!);
        Assert.Equal(987654321, document.RootElement.GetProperty("chat_id").GetInt64());
        Assert.Equal("typing", document.RootElement.GetProperty("action").GetString());
    }

    [Fact]
    public async Task SendPhoto_with_keyboard_posts_reply_markup()
    {
        var (client, handler, http) = CreateClient((_, _, _) =>
            Task.FromResult(JsonResponse("""{"ok":true,"result":{"message_id":77,"chat":{"id":100}}}""")));
        using var httpScope = http;
        var keyboard = new[] { new[] { new TelegramInlineButton("Обновить", "tgnav:status") } };

        await client.SendPhotoAsync(
            Token,
            100,
            [1, 2, 3],
            "chart.png",
            "<b>Статус</b>",
            keyboard,
            TelegramParseMode.Html);

        var request = Assert.Single(handler.Requests);
        Assert.Contains("name=caption", request.Body!);
        Assert.Contains("name=parse_mode", request.Body);
        Assert.Contains("name=reply_markup", request.Body);
        Assert.Contains("tgnav:status", request.Body);
    }

    [Fact]
    public async Task EditMessageMedia_posts_multipart_photo_caption_and_keyboard()
    {
        var (client, handler, http) = CreateClient((_, _, _) =>
            Task.FromResult(JsonResponse("""{"ok":true,"result":{"message_id":8,"chat":{"id":100},"caption":"Статус"}}""")));
        using var httpScope = http;
        var keyboard = new[] { new[] { new TelegramInlineButton("Обновить", "tgnav:status") } };

        var message = await client.EditMessageMediaAsync(
            Token,
            100,
            8,
            [1, 2, 3],
            "timeguard-status.png",
            "<b>Статус</b>",
            keyboard,
            TelegramParseMode.Html);

        Assert.Equal(8, message.MessageId);
        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/bot{Token}/editMessageMedia", request.Uri.AbsolutePath);
        Assert.StartsWith("multipart/form-data", request.ContentType);
        Assert.Contains("name=chat_id", request.Body!);
        Assert.Contains("name=message_id", request.Body);
        Assert.Contains("name=media", request.Body);
        Assert.Contains("attach://photo", request.Body);
        Assert.Contains("name=photo", request.Body);
        Assert.Contains("filename=timeguard-status.png", request.Body);
        Assert.Contains("\"caption\":\"<b>Статус</b>\"", request.Body);
        Assert.Contains("\"parse_mode\":\"HTML\"", request.Body);
        Assert.Contains("name=reply_markup", request.Body);
        Assert.Contains("tgnav:status", request.Body);
    }

    [Fact]
    public async Task EditMessageCaption_posts_caption_and_keyboard()
    {
        var (client, handler, http) = CreateClient((_, _, _) =>
            Task.FromResult(JsonResponse("""{"ok":true,"result":{"message_id":8,"chat":{"id":100}}}""")));
        using var httpScope = http;
        var keyboard = new[] { new[] { new TelegramInlineButton("Обновить", "tgnav:status") } };

        await client.EditMessageCaptionAsync(
            Token,
            100,
            8,
            "<b>Статус</b>",
            keyboard,
            TelegramParseMode.Html);

        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/bot{Token}/editMessageCaption", request.Uri.AbsolutePath);
        using var document = JsonDocument.Parse(request.Body!);
        var root = document.RootElement;
        Assert.Equal(100, root.GetProperty("chat_id").GetInt64());
        Assert.Equal(8, root.GetProperty("message_id").GetInt64());
        Assert.Equal("<b>Статус</b>", root.GetProperty("caption").GetString());
        Assert.Equal("HTML", root.GetProperty("parse_mode").GetString());
        Assert.Equal(
            "tgnav:status",
            root.GetProperty("reply_markup").GetProperty("inline_keyboard")[0][0].GetProperty("callback_data").GetString());
    }

    [Fact]
    public async Task AnswerCallbackQuery_posts_callback_id_and_optional_text()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""{"ok":true,"result":true}""")));
        using var httpScope = http;

        await client.AnswerCallbackQueryAsync(Token, "cb-1", "Готово");
        await client.AnswerCallbackQueryAsync(Token, "cb-2");

        Assert.Equal(2, handler.Requests.Count);
        using var first = JsonDocument.Parse(handler.Requests[0].Body!);
        Assert.Equal("cb-1", first.RootElement.GetProperty("callback_query_id").GetString());
        Assert.Equal("Готово", first.RootElement.GetProperty("text").GetString());
        using var second = JsonDocument.Parse(handler.Requests[1].Body!);
        Assert.Equal("cb-2", second.RootElement.GetProperty("callback_query_id").GetString());
        Assert.False(second.RootElement.TryGetProperty("text", out _));
        Assert.Equal($"/bot{Token}/answerCallbackQuery", handler.Requests[0].Uri.AbsolutePath);
    }

    [Fact]
    public async Task SetMyCommands_posts_commands_and_requires_true_result()
    {
        var (client, handler, http) = CreateClient((_, _, _) =>
            Task.FromResult(JsonResponse("""{"ok":true,"result":true}""")));
        using var httpScope = http;

        await client.SetMyCommandsAsync(
            Token,
            [
                new TelegramBotCommand("status", "Статус"),
                new TelegramBotCommand("week", "Неделя"),
            ]);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"/bot{Token}/setMyCommands", request.Uri.AbsolutePath);
        using var document = JsonDocument.Parse(request.Body!);
        var commands = document.RootElement.GetProperty("commands");
        Assert.Equal(2, commands.GetArrayLength());
        Assert.Equal("status", commands[0].GetProperty("command").GetString());
        Assert.Equal("Статус", commands[0].GetProperty("description").GetString());
        Assert.Equal("week", commands[1].GetProperty("command").GetString());
        Assert.Equal("Неделя", commands[1].GetProperty("description").GetString());
    }

    [Fact]
    public async Task SetMyDescription_and_short_description_post_fields_and_require_true_result()
    {
        var (client, handler, http) = CreateClient((_, _, _) =>
            Task.FromResult(JsonResponse("""{"ok":true,"result":true}""")));
        using var httpScope = http;

        await client.SetMyDescriptionAsync(Token, "Описание бота");
        await client.SetMyShortDescriptionAsync(Token, "Короткое описание");

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal($"/bot{Token}/setMyDescription", handler.Requests[0].Uri.AbsolutePath);
        using (var first = JsonDocument.Parse(handler.Requests[0].Body!))
        {
            Assert.Equal("Описание бота", first.RootElement.GetProperty("description").GetString());
        }

        Assert.Equal($"/bot{Token}/setMyShortDescription", handler.Requests[1].Uri.AbsolutePath);
        using (var second = JsonDocument.Parse(handler.Requests[1].Body!))
        {
            Assert.Equal(
                "Короткое описание",
                second.RootElement.GetProperty("short_description").GetString());
        }
    }

    [Fact]
    public async Task Set_menu_methods_reject_invalid_input_and_false_results()
    {
        var (client, handler, http) = CreateClient((_, _, _) =>
            Task.FromResult(JsonResponse("""{"ok":true,"result":false}""")));
        using var httpScope = http;

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SetMyCommandsAsync(Token, []));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SetMyCommandsAsync(Token, [new TelegramBotCommand("/status", "Статус")]));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SetMyCommandsAsync(Token, [new TelegramBotCommand("status", " ")]));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SetMyDescriptionAsync(Token, new string('a', 513)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SetMyShortDescriptionAsync(Token, new string('a', 121)));
        Assert.Empty(handler.Requests);

        await Assert.ThrowsAsync<TelegramBotApiException>(() =>
            client.SetMyCommandsAsync(Token, [new TelegramBotCommand("status", "Статус")]));
        await Assert.ThrowsAsync<TelegramBotApiException>(() =>
            client.SetMyDescriptionAsync(Token, "Описание"));
        await Assert.ThrowsAsync<TelegramBotApiException>(() =>
            client.SetMyShortDescriptionAsync(Token, "Короткое описание"));
    }

    [Fact]
    public async Task Api_error_is_mapped_with_code_description_and_without_token()
    {
        var (client, _, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse(
            """{"ok":false,"error_code":400,"description":"Bad Request: chat not found"}""",
            HttpStatusCode.BadRequest)));
        using var httpScope = http;

        var exception = await Assert.ThrowsAsync<TelegramBotApiException>(() =>
            client.SendMessageAsync(Token, 123, "Текст"));

        Assert.Equal("sendMessage", exception.Method);
        Assert.Equal(400, exception.ErrorCode);
        Assert.Equal("Bad Request: chat not found", exception.Description);
        Assert.False(exception.IsUnauthorized);
        Assert.Contains("400", exception.Message);
        Assert.Contains("chat not found", exception.Message);
        Assert.DoesNotContain(Token, exception.ToString());
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task Unauthorized_error_marks_exception_and_hides_token()
    {
        var (client, _, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse(
            """{"ok":false,"error_code":401,"description":"Unauthorized"}""",
            HttpStatusCode.Unauthorized)));
        using var httpScope = http;

        var exception = await Assert.ThrowsAsync<TelegramBotApiException>(() => client.GetMeAsync(Token));

        Assert.True(exception.IsUnauthorized);
        Assert.Equal(401, exception.ErrorCode);
        Assert.Equal("Unauthorized", exception.Description);
        Assert.DoesNotContain(Token, exception.ToString());
    }

    [Fact]
    public async Task Ok_false_on_http_200_is_mapped_to_api_error()
    {
        var (client, _, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse(
            """{"ok":false,"error_code":403,"description":"Forbidden: bot was blocked by the user"}""")));
        using var httpScope = http;

        var exception = await Assert.ThrowsAsync<TelegramBotApiException>(() =>
            client.SendMessageAsync(Token, 123, "Текст"));

        Assert.Equal(403, exception.ErrorCode);
        Assert.Contains("blocked", exception.Description);
        Assert.DoesNotContain(Token, exception.ToString());
    }

    [Fact]
    public async Task Network_failure_is_wrapped_and_token_is_redacted()
    {
        var (client, _, http) = CreateClient((_, _, _) =>
            throw new HttpRequestException($"POST https://api.telegram.org/bot{Token}/getMe failed"));
        using var httpScope = http;

        var exception = await Assert.ThrowsAsync<TelegramBotApiException>(() => client.GetMeAsync(Token));

        Assert.Equal("getMe", exception.Method);
        Assert.Null(exception.ErrorCode);
        Assert.Contains("Сетевая ошибка", exception.Description);
        Assert.DoesNotContain(Token, exception.Description);
        Assert.DoesNotContain(Token, exception.ToString());
        Assert.Contains("***", exception.Description);
    }

    [Fact]
    public async Task Caller_cancellation_is_propagated_as_operation_canceled()
    {
        var (client, _, http) = CreateClient(async (_, _, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage();
        });
        using var httpScope = http;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetMeAsync(Token, cts.Token));
    }

    [Fact]
    public async Task Request_timeout_becomes_api_error_without_token()
    {
        var (client, _, http) = CreateClient(
            async (_, _, cancellationToken) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return new HttpResponseMessage();
            },
            requestTimeout: TimeSpan.FromMilliseconds(80));
        using var httpScope = http;

        var exception = await Assert.ThrowsAsync<TelegramBotApiException>(() => client.GetMeAsync(Token));

        Assert.Equal("getMe", exception.Method);
        Assert.Null(exception.ErrorCode);
        Assert.Contains("таймаут", exception.Description);
        Assert.DoesNotContain(Token, exception.ToString());
    }

    [Fact]
    public async Task Malformed_json_and_empty_result_are_reported_without_token()
    {
        var (client, _, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("not json")));
        using var httpScope = http;

        var malformed = await Assert.ThrowsAsync<TelegramBotApiException>(() => client.GetMeAsync(Token));
        Assert.Equal("getMe", malformed.Method);
        Assert.Null(malformed.ErrorCode);
        Assert.Contains("Некорректный ответ", malformed.Description);
        Assert.DoesNotContain(Token, malformed.ToString());

        var (emptyClient, _, emptyHttp) = CreateClient((_, _, _) =>
            Task.FromResult(JsonResponse("""{"ok":true,"result":null}""")));
        using var emptyHttpScope = emptyHttp;
        var empty = await Assert.ThrowsAsync<TelegramBotApiException>(() => emptyClient.GetMeAsync(Token));
        Assert.Contains("Пустой результат", empty.Description);
        Assert.DoesNotContain(Token, empty.ToString());
    }

    [Fact]
    public async Task Invalid_input_is_rejected_before_http_request()
    {
        var (client, handler, http) = CreateClient((_, _, _) => Task.FromResult(JsonResponse("""{"ok":true,"result":true}""")));
        using var httpScope = http;

        await Assert.ThrowsAsync<ArgumentException>(() => client.GetMeAsync("not-a-token"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SendMessageAsync(Token, 1, " "));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.SendMessageAsync(Token, 0, "Текст"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.GetUpdatesAsync(Token, -1, 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.GetUpdatesAsync(Token, 0, 61));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SendMessageAsync(
                Token,
                1,
                "Текст",
                [[new TelegramInlineButton("Кнопка", new string('a', 65))]]));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.EditMessageTextAsync(Token, 1, 0, "Текст"));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            client.SendPhotoAsync(Token, 1, null!));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SendPhotoAsync(Token, 1, []));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SendPhotoAsync(Token, 1, [1], " "));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.SendPhotoAsync(Token, 0, [1]));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.SendMessageAsync(
                Token,
                1,
                "Текст",
                parseMode: (TelegramParseMode)99));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SendMessageAsync(Token, 1, new string('a', 4097)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.EditMessageTextAsync(Token, 1, 1, new string('a', 4097)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SendPhotoAsync(Token, 1, [1], "a.png", new string('a', 1025)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.EditMessageMediaAsync(Token, 1, 1, [1], "a.png", new string('a', 1025)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.EditMessageCaptionAsync(Token, 1, 1, new string('a', 1025)));
        Assert.Empty(handler.Requests);
    }
}
