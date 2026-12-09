using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MustafaGuler.Core.DTOs.Settings;
using MustafaGuler.Service.Services.Archives;

namespace MustafaGuler.Service.Tests;

public class LastFmServiceTests
{
    private const string ApiKey = "test-key+safe";
    private const string Username = "test-user";

    [Fact]
    public async Task GetRecentTracksAsync_ReturnsTracksOnSuccess()
    {
        using var client = CreateClient(HttpStatusCode.OK,
            """{"recenttracks":{"track":[{"name":"Test Track"}]}}""", "application/json");
        var logger = new RecordingLogger();

        var result = await CreateService(client, logger).GetRecentTracksAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal("Test Track", Assert.Single(result.Data!.RecentTracks!.Track).Name);
        Assert.Empty(logger.Entries);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, 10)]
    [InlineData(HttpStatusCode.Forbidden, 26)]
    [InlineData(HttpStatusCode.TooManyRequests, 29)]
    [InlineData(HttpStatusCode.OK, 26)]
    public async Task GetRecentTracksAsync_LogsApiErrorCodeAndRedactsMessage(HttpStatusCode statusCode, int errorCode)
    {
        var body = JsonSerializer.Serialize(new { error = errorCode, message = $"Rejected API key {ApiKey}" });
        using var client = CreateClient(statusCode, body, "application/json");
        var logger = new RecordingLogger();

        var result = await CreateService(client, logger).GetRecentTracksAsync();

        Assert.False(result.IsSuccess);
        Assert.Equal(502, result.StatusCode);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Null(entry.Exception);
        Assert.Contains($"HTTP {(int)statusCode} with API error {errorCode}: Rejected API key [redacted]", entry.Message);
        Assert.DoesNotContain(ApiKey, entry.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "text/plain", "Forbidden")]
    [InlineData(HttpStatusCode.Forbidden, "text/html", "<html>Forbidden</html>")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "text/plain", "Service unavailable")]
    public async Task GetRecentTracksAsync_LogsBoundedBodyPreview(HttpStatusCode statusCode, string mediaType, string body)
    {
        var encodedKey = Uri.EscapeDataString(ApiKey);
        using var client = CreateClient(statusCode, $"{body}\r\napi_key={encodedKey} {new string('x', 6000)}", mediaType);
        var logger = new RecordingLogger();

        var result = await CreateService(client, logger).GetRecentTracksAsync();

        Assert.False(result.IsSuccess);
        Assert.Equal(502, result.StatusCode);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Null(entry.Exception);
        Assert.StartsWith($"Last.fm returned HTTP {(int)statusCode}. Body preview: {body} api_key=[redacted]", entry.Message);
        Assert.EndsWith("...", entry.Message);
        Assert.DoesNotContain(ApiKey, entry.Message);
        Assert.DoesNotContain(encodedKey, entry.Message);
        Assert.DoesNotContain('\n', entry.Message);
        Assert.True(entry.Message.Length < 350);
    }

    [Fact]
    public async Task GetRecentTracksAsync_DoesNotLogRequestUriFromTransportException()
    {
        using var client = new HttpClient(new StubHandler((request, _) =>
            throw new HttpRequestException($"Could not send request to {request.RequestUri}")));
        var logger = new RecordingLogger();

        var result = await CreateService(client, logger).GetRecentTracksAsync();

        Assert.Equal(502, result.StatusCode);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Null(entry.Exception);
        Assert.Contains(nameof(HttpRequestException), entry.Message);
        Assert.DoesNotContain("api_key", entry.Message);
    }

    [Fact]
    public async Task GetRecentTracksAsync_PropagatesCallerCancellationWithoutLogging()
    {
        using var client = new HttpClient(new StubHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return CreateResponse(HttpStatusCode.OK, "{}", "application/json");
        }));
        using var cancellation = new CancellationTokenSource();
        var logger = new RecordingLogger();

        var request = CreateService(client, logger).GetRecentTracksAsync(cancellationToken: cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Empty(logger.Entries);
    }

    private static LastFmService CreateService(HttpClient client, ILogger<LastFmService> logger) =>
        new(client, Options.Create(new LastFmSettings { ApiKey = ApiKey, Username = Username }), logger);

    private static HttpClient CreateClient(HttpStatusCode statusCode, string body, string mediaType) =>
        new(new StubHandler((_, _) => Task.FromResult(CreateResponse(statusCode, body, mediaType))));

    private static HttpResponseMessage CreateResponse(HttpStatusCode statusCode, string body, string mediaType) =>
        new(statusCode) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class RecordingLogger : ILogger<LastFmService>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }
}
