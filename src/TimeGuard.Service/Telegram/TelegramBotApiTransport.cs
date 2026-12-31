using System.Text;
using System.Text.Json;

namespace TimeGuard.Service.Telegram;

/// <summary>
/// HTTP-транспорт Telegram Bot API: сборка URL с токеном, таймауты, разбор оболочки
/// ответа и преобразование ошибок без утечки токена. Не знает о конкретных методах
/// и моделях домена — работает с готовым телом запроса и JSON-результатом.
/// </summary>
internal sealed class TelegramBotApiTransport
{
    private const string DefaultBaseUrl = "https://api.telegram.org/";

    private readonly HttpClient _httpClient;
    private readonly Uri _baseUri;
    private readonly TimeSpan _requestTimeout;

    public TelegramBotApiTransport(
        HttpClient httpClient,
        string baseUrl = DefaultBaseUrl,
        TimeSpan? requestTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);

        var normalizedBaseUrl = baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/";
        if (!Uri.TryCreate(normalizedBaseUrl, UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Базовый URL Telegram Bot API должен быть абсолютным HTTP(S)-адресом.", nameof(baseUrl));
        }

        var timeout = requestTimeout ?? TelegramOptions.DefaultRequestTimeout;
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout), timeout, "Таймаут HTTP-запроса должен быть положительным.");
        }

        _httpClient = httpClient;
        _baseUri = baseUri;
        _requestTimeout = timeout;
    }

    public async Task<JsonElement> SendJsonAsync(
        string token,
        string method,
        HttpMethod httpMethod,
        object? body,
        TimeSpan? longPollTimeout,
        CancellationToken cancellationToken)
    {
        HttpContent? content = null;
        if (body is not null)
        {
            var json = TelegramBotJsonMapper.SerializeRequest(body);
            content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return await SendContentAsync(
                token,
                method,
                httpMethod,
                content,
                longPollTimeout,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<JsonElement> SendContentAsync(
        string token,
        string method,
        HttpMethod httpMethod,
        HttpContent? requestContent,
        TimeSpan? longPollTimeout,
        CancellationToken cancellationToken)
    {
        ValidateToken(token);

        // Токен содержит «:», поэтому относительный путь от базового URI разбирался бы
        // как схема (bot123:...). Собираем абсолютный адрес строкой.
        var requestUri = new Uri(_baseUri.AbsoluteUri + $"bot{token}/{method}");
        using var request = new HttpRequestMessage(httpMethod, requestUri)
        {
            Content = requestContent,
        };

        var timeout = _requestTimeout + (longPollTimeout ?? TimeSpan.Zero);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
            var content = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            var envelope = TelegramBotJsonMapper.TryDeserializeEnvelope(content);

            if (envelope is null)
            {
                if (response.IsSuccessStatusCode)
                {
                    throw TelegramBotJsonMapper.MalformedResponse(method);
                }

                throw new TelegramBotApiException(
                    method,
                    (int)response.StatusCode,
                    $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}".Trim());
            }

            if (!response.IsSuccessStatusCode || !envelope.Ok)
            {
                var errorCode = envelope.ErrorCode
                                ?? (response.IsSuccessStatusCode ? null : (int)response.StatusCode);
                var description = !string.IsNullOrWhiteSpace(envelope.Description)
                    ? TelegramSecretRedactor.Redact(envelope.Description, token)
                    : response.IsSuccessStatusCode
                        ? "Telegram отклонил запрос."
                        : $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}".Trim();
                throw new TelegramBotApiException(method, errorCode, description);
            }

            if (envelope.Result.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                throw new TelegramBotApiException(method, null, "Пустой результат Telegram Bot API.");
            }

            return envelope.Result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TelegramBotApiException(method, null, "Превышен таймаут запроса к Telegram Bot API.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            throw new TelegramBotApiException(
                method,
                null,
                TelegramSecretRedactor.Redact($"Сетевая ошибка: {ex.Message}", token));
        }
        catch (IOException ex)
        {
            throw new TelegramBotApiException(
                method,
                null,
                TelegramSecretRedactor.Redact($"Ошибка ввода-вывода: {ex.Message}", token));
        }
    }

    private static void ValidateToken(string token)
    {
        if (!TelegramToken.IsValid(token))
        {
            throw new ArgumentException("Некорректный токен Telegram-бота.", nameof(token));
        }
    }
}
