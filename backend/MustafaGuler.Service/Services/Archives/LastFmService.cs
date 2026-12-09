using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MustafaGuler.Core.DTOs.LastFm;
using MustafaGuler.Core.DTOs.Settings;
using MustafaGuler.Core.Interfaces.Archives;
using MustafaGuler.Core.Utilities.Results;

namespace MustafaGuler.Service.Services.Archives
{
    public class LastFmService : ILastFmService
    {
        private const int ErrorBodyLimit = 4096;
        private const int LogPreviewLimit = 256;

        private readonly HttpClient _httpClient;
        private readonly LastFmSettings _settings;
        private readonly ILogger<LastFmService> _logger;

        public LastFmService(HttpClient httpClient, IOptions<LastFmSettings> settings, ILogger<LastFmService> logger)
        {
            _httpClient = httpClient;
            _settings = settings.Value;
            _logger = logger;
        }

        public async Task<Result<LastFmRecentTracksResponse>> GetRecentTracksAsync(
            int limit = 10, long? from = null, CancellationToken cancellationToken = default)
        {
            var apiKey = _settings.ApiKey;
            var username = _settings.Username;
            if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(username))
            {
                _logger.LogError("Last.fm configuration is missing an API key or username.");
                return Result<LastFmRecentTracksResponse>.Failure(500, "Service configuration error.");
            }

            int? statusCode = null;
            // ResponseHeadersRead ends HttpClient's timeout at the headers, so bound the body read too.
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            requestTimeout.CancelAfter(_httpClient.Timeout);

            try
            {
                var url = $"https://ws.audioscrobbler.com/2.0/?method=user.getrecenttracks&user={Uri.EscapeDataString(username)}&api_key={Uri.EscapeDataString(apiKey)}&format=json&limit={limit}";

                if (from.HasValue)
                {
                    url += $"&from={from.Value}";
                }

                using var httpResponse = await _httpClient.GetAsync(
                    url, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token);
                statusCode = (int)httpResponse.StatusCode;
                if (!httpResponse.IsSuccessStatusCode)
                {
                    await LogHttpFailureAsync(httpResponse, apiKey, requestTimeout.Token);
                    return Result<LastFmRecentTracksResponse>.Failure(502, "External service error.");
                }

                var response = await httpResponse.Content.ReadFromJsonAsync<LastFmRecentTracksResponse>(requestTimeout.Token);

                if (response == null)
                {
                    _logger.LogWarning("Last.fm API returned null response.");
                    return Result<LastFmRecentTracksResponse>.Failure(502, "External service returned empty response.");
                }

                if (response.Error != 0)
                {
                    LogApiError(statusCode.Value, response, apiKey);
                    return Result<LastFmRecentTracksResponse>.Failure(502, "External service error.");
                }

                if (response.RecentTracks == null)
                {
                    _logger.LogWarning("Last.fm response missing 'recenttracks' object.");
                    return Result<LastFmRecentTracksResponse>.Failure(502, "Invalid data received from external service.");
                }

                return Result<LastFmRecentTracksResponse>.Success(response);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Last.fm request timed out (HTTP status {StatusCode}).", statusCode);
                return Result<LastFmRecentTracksResponse>.Failure(504, "External service timed out.");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
            {
                _logger.LogWarning("Last.fm request failed (HTTP status {StatusCode}, {ExceptionType}).",
                    statusCode, ex.GetType().Name);
                return Result<LastFmRecentTracksResponse>.Failure(502, "External service error.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Exception messages can include the request URI and its API key.
                _logger.LogError("Unexpected Last.fm request failure (HTTP status {StatusCode}, {ExceptionType}).",
                    statusCode, ex.GetType().Name);
                return Result<LastFmRecentTracksResponse>.Failure(500, "An error occurred while communicating with the music service.");
            }
        }

        private async Task LogHttpFailureAsync(
            HttpResponseMessage response, string apiKey, CancellationToken cancellationToken)
        {
            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream);
            var buffer = new char[ErrorBodyLimit];
            var length = await reader.ReadBlockAsync(buffer.AsMemory(), cancellationToken);
            var body = new string(buffer, 0, length);
            var statusCode = (int)response.StatusCode;

            if (body.AsSpan().TrimStart().StartsWith("{"))
            {
                try
                {
                    var apiError = JsonSerializer.Deserialize<LastFmRecentTracksResponse>(body);
                    if (apiError is { Error: not 0 })
                    {
                        LogApiError(statusCode, apiError, apiKey);
                        return;
                    }
                }
                catch (JsonException)
                {
                    // A malformed or truncated JSON body still provides a useful preview.
                }
            }

            _logger.LogWarning("Last.fm returned HTTP {StatusCode}. Body preview: {BodyPreview}",
                statusCode, ToLogPreview(body, apiKey));
        }

        private void LogApiError(int statusCode, LastFmRecentTracksResponse response, string apiKey)
        {
            _logger.LogWarning("Last.fm returned HTTP {StatusCode} with API error {ErrorCode}: {ErrorMessage}",
                statusCode, response.Error, ToLogPreview(response.Message ?? string.Empty, apiKey));
        }

        private static string ToLogPreview(string text, string apiKey)
        {
            const string redacted = "[redacted]";
            var safeText = text.Replace(apiKey, redacted, StringComparison.OrdinalIgnoreCase);
            safeText = Uri.UnescapeDataString(WebUtility.HtmlDecode(safeText))
                .Replace(apiKey, redacted, StringComparison.OrdinalIgnoreCase);
            safeText = string.Concat(safeText.ReplaceLineEndings(" ")
                .Select(character => char.IsControl(character) ? ' ' : character)).Trim();

            return safeText.Length switch
            {
                0 => "[empty]",
                > LogPreviewLimit => safeText[..LogPreviewLimit] + "...",
                _ => safeText
            };
        }
    }
}
