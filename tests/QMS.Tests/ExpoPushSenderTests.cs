using System.Net;
using System.Text;
using QMS.Api.Services;

namespace QMS.Tests;

public class ExpoPushSenderTests
{
    [Theory]
    [InlineData("ExponentPushToken[abcdefgh]", true)]
    [InlineData("ExpoPushToken[abcdefgh]", true)]
    [InlineData("not-a-token", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidToken_AcceptsExpoFormats(string? token, bool expected)
    {
        Assert.Equal(expected, ExpoPushSender.IsValidToken(token));
    }

    [Fact]
    public async Task SendAsync_PostsToExpo_WhenTokenIsValid()
    {
        var handler = new RecordingHandler { Status = HttpStatusCode.OK, Body = """{"data":{"status":"ok"}}""" };
        var http = new HttpClient(handler);
        var sender = new ExpoPushSender(http, new SilentLogger());

        await sender.SendAsync(
            "ExponentPushToken[demo]",
            "It's your turn",
            "Please proceed to the counter.",
            new Dictionary<string, string> { ["type"] = "NextTurn" });

        Assert.NotNull(handler.LastRequest);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal(ExpoPushSender.DefaultEndpoint, handler.LastRequest.RequestUri!.ToString());
        Assert.Contains("ExponentPushToken[demo]", handler.LastContent, StringComparison.Ordinal);
        Assert.True(
            handler.LastContent.Contains("It's your turn", StringComparison.Ordinal)
            || handler.LastContent.Contains("It\\u0027s your turn", StringComparison.Ordinal),
            handler.LastContent);

        Assert.Contains("queue-updates", handler.LastContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_SkipsPost_WhenTokenIsInvalid()
    {
        var handler = new RecordingHandler { Status = HttpStatusCode.OK, Body = "{}" };
        var sender = new ExpoPushSender(new HttpClient(handler), new SilentLogger());

        await sender.SendAsync("bad-token", "Title", "Body", null);

        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task SendAsync_DoesNotThrow_WhenHttpFails()
    {
        var handler = new RecordingHandler { Status = HttpStatusCode.BadGateway, Body = "down" };
        var sender = new ExpoPushSender(new HttpClient(handler), new SilentLogger());

        await sender.SendAsync("ExponentPushToken[demo]", "Title", "Body", null);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Body { get; set; } = "{}";
        public HttpRequestMessage? LastRequest { get; private set; }
        public string LastContent { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
                LastContent = await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent(Body, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class SilentLogger : Microsoft.Extensions.Logging.ILogger<ExpoPushSender>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => false;
        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
        }
    }
}
