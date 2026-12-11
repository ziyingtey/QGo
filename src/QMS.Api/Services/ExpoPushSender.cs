using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace QMS.Api.Services;

/// <summary>Delivers queue alerts through Expo's push API so they arrive when the customer app is closed.</summary>
public sealed class ExpoPushSender(HttpClient http, ILogger<ExpoPushSender> logger) : IExpoPushSender
{
    public const string HttpClientName = "ExpoPush";
    internal const string DefaultEndpoint = "https://exp.host/--/api/v2/push/send";

    public async Task SendAsync(
        string expoPushToken,
        string title,
        string body,
        IReadOnlyDictionary<string, string>? data,
        CancellationToken cancellationToken = default)
    {
        var token = expoPushToken.Trim();
        if (!IsValidToken(token))
        {
            logger.LogWarning("Skipping Expo push: token format is not valid.");
            return;
        }

        var payload = new ExpoPushMessage
        {
            To = token,
            Title = title,
            Body = body,
            Sound = "default",
            ChannelId = "queue-updates",
            Priority = "high",
            Data = data
        };

        try
        {
            using var response = await http.PostAsJsonAsync(DefaultEndpoint, payload, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(cancellationToken);
                logger.LogWarning("Expo push HTTP {Status}: {Detail}", (int)response.StatusCode, Truncate(detail));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Expo push failed; in-app notification was still saved.");
        }
    }

    public static bool IsValidToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return false;
        var t = token.Trim();
        return t.StartsWith("ExponentPushToken[", StringComparison.Ordinal)
               || t.StartsWith("ExpoPushToken[", StringComparison.Ordinal);
    }

    private static string Truncate(string text)
        => text.Length <= 300 ? text : text[..300];

    private sealed class ExpoPushMessage
    {
        [JsonPropertyName("to")]
        public required string To { get; init; }

        [JsonPropertyName("title")]
        public required string Title { get; init; }

        [JsonPropertyName("body")]
        public required string Body { get; init; }

        [JsonPropertyName("sound")]
        public string Sound { get; init; } = "default";

        [JsonPropertyName("channelId")]
        public string ChannelId { get; init; } = "queue-updates";

        [JsonPropertyName("priority")]
        public string Priority { get; init; } = "high";

        [JsonPropertyName("data")]
        public IReadOnlyDictionary<string, string>? Data { get; init; }
    }
}
