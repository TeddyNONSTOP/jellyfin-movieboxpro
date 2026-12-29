using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jellyfin.Plugin.MovieBoxPro.Api;

/// <summary>
/// Error raised when a MovieBoxPro request fails.
/// </summary>
public class MovieBoxProException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MovieBoxProException"/> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    public MovieBoxProException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Error raised when MovieBoxPro keeps refusing requests with HTTP 429 (too many requests).
/// </summary>
public sealed class MovieBoxProRateLimitException : MovieBoxProException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MovieBoxProRateLimitException"/> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    public MovieBoxProRateLimitException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Client for the MovieBoxPro API. Requests use the same signing scheme as the MovieBoxPro Roku client.
/// </summary>
public sealed class MovieBoxProClient
{
    private const string ApiUrl = "https://mbpapi.shegu.net/api/api_client/index";
    private const string AppKey = "83ns6Jb18sdh7p8G";
    private const string SKey = "Jy39hl!4";

    // MovieBoxPro rejects requests that do not carry a Roku user agent.
    private const string RokuUserAgent = "Roku/DVP-12.5 (12.5.0.4177-C2)";

    private static readonly byte[] DesKey = Convert.FromHexString("4a793339686c2134");
    private static readonly byte[] DesIv = Convert.FromHexString("7745697068546e21");
    private static readonly HttpClient SharedHttp = CreateHttpClient();
    private static readonly ConcurrentDictionary<string, (string Url, DateTime ExpiresUtc)> StreamCache = new();
    private static readonly string[] QualityPreference = ["1080p", "1080", "720p", "720", "480p", "480", "360p", "360", "auto"];

    // Pacing: MovieBoxPro answers HTTP 429 when requests come in too fast. All requests share one gate,
    // so the plugin never sends more than one request per interval.
    private const int MinIntervalMs = 400;
    private const int MaxIntervalMs = 3000;
    private const int MaxAttempts = 5;
    private static readonly SemaphoreSlim RequestGate = new(1, 1);
    private static DateTime _lastRequestUtc = DateTime.MinValue;
    private static int _minIntervalMs = MinIntervalMs;
    private static int _successStreak;

    private readonly string _uid;
    private readonly string _openUdid;
    private readonly string _group;

    /// <summary>
    /// Initializes a new instance of the <see cref="MovieBoxProClient"/> class.
    /// </summary>
    /// <param name="uid">The uid_v2 session token. Can be empty for the login flow.</param>
    /// <param name="openUdid">The stable device id.</param>
    /// <param name="group">The server group id.</param>
    public MovieBoxProClient(string? uid, string? openUdid, string? group)
    {
        _uid = uid ?? string.Empty;
        _openUdid = string.IsNullOrWhiteSpace(openUdid) ? Guid.NewGuid().ToString("N") : openUdid!;
        _group = string.IsNullOrWhiteSpace(group) ? "0" : group!;
    }

    /// <summary>
    /// Requests a device login code (module Add_captcha).
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The login code the user enters in the MovieBoxPro app.</returns>
    public async Task<string> GetLoginCodeAsync(CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "Add_captcha",
            new Dictionary<string, object?> { ["platform"] = "roku", ["app_version"] = "1.0" },
            includeIdentity: false,
            cancellationToken).ConfigureAwait(false);

        if (response.Code != 1)
        {
            throw new MovieBoxProException(response.Msg ?? "MovieBoxPro did not return a login code.");
        }

        if (response.Data.ValueKind != JsonValueKind.Object || !response.Data.TryGetProperty("code", out var codeElement))
        {
            throw new MovieBoxProException("MovieBoxPro did not return a login code.");
        }

        var code = JsonHelpers.Str(codeElement).Trim();
        if (code.Length == 0)
        {
            throw new MovieBoxProException("MovieBoxPro did not return a login code.");
        }

        return code;
    }

    /// <summary>
    /// Checks whether a login code was approved (module Login_captcha_v2).
    /// </summary>
    /// <param name="code">The login code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The login check result.</returns>
    public async Task<LoginCheckResult> CheckLoginAsync(string code, CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "Login_captcha_v2",
            new Dictionary<string, object?> { ["code"] = code, ["openudid"] = _openUdid },
            includeIdentity: false,
            cancellationToken).ConfigureAwait(false);

        if (response.Code == 1 && response.Data.ValueKind == JsonValueKind.Object)
        {
            var data = response.Data;
            var uidV2 = data.TryGetProperty("uid_v2", out var uidV2Element) ? JsonHelpers.Str(uidV2Element) : string.Empty;
            if (uidV2.Length == 0)
            {
                return new LoginCheckResult(false, "MovieBoxPro did not return a login token. Try again.", null);
            }

            var user = new MbpLoginUser
            {
                UidV2 = uidV2,
                Uid = data.TryGetProperty("uid", out var uidElement) ? JsonHelpers.Str(uidElement) : string.Empty,
                Username = data.TryGetProperty("username", out var nameElement) ? JsonHelpers.Str(nameElement) : string.Empty
            };
            return new LoginCheckResult(true, "Connected.", user);
        }

        var message = string.IsNullOrWhiteSpace(response.Msg) ? "Waiting for approval." : response.Msg!;
        return new LoginCheckResult(false, message, null);
    }

    /// <summary>
    /// Gets the MovieBoxPro home feed sections (module Home_list_type_v5).
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The home sections.</returns>
    public async Task<List<MbpSection>> GetHomeAsync(CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "Home_list_type_v5",
            new Dictionary<string, object?>
            {
                ["type"] = "all",
                ["page"] = "1",
                ["pagelimit"] = "10",
                ["lang"] = "en"
            },
            includeIdentity: true,
            cancellationToken).ConfigureAwait(false);

        if (response.Code <= 0)
        {
            throw new MovieBoxProException(response.Msg ?? "MovieBoxPro home request failed.");
        }

        return JsonHelpers.AsList<MbpSection>(response.Data);
    }

    /// <summary>
    /// Gets one page of the movie list (module Movie_list_v2).
    /// </summary>
    /// <param name="page">The page number, starting at 1.</param>
    /// <param name="limit">The page size.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The movies on this page.</returns>
    public async Task<List<MbpItem>> GetMoviesAsync(int page, int limit, CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "Movie_list_v2",
            new Dictionary<string, object?>
            {
                ["year"] = string.Empty,
                ["rating"] = string.Empty,
                ["quality"] = string.Empty,
                ["cid"] = Array.Empty<object>(),
                ["orderby"] = "add",
                ["page"] = page,
                ["pagelimit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["lang"] = "en",
                ["app_version"] = "1.2"
            },
            includeIdentity: true,
            cancellationToken).ConfigureAwait(false);

        if (response.Code <= 0)
        {
            throw new MovieBoxProException(response.Msg ?? "MovieBoxPro movie list request failed.");
        }

        return JsonHelpers.AsList<MbpItem>(response.Data);
    }

    /// <summary>
    /// Gets one page of the TV show list (module TV_list_v2).
    /// </summary>
    /// <param name="page">The page number, starting at 1.</param>
    /// <param name="limit">The page size.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The TV shows on this page.</returns>
    public async Task<List<MbpItem>> GetTvAsync(int page, int limit, CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "TV_list_v2",
            new Dictionary<string, object?>
            {
                ["year"] = string.Empty,
                ["rating"] = string.Empty,
                ["quality"] = string.Empty,
                ["cid"] = Array.Empty<object>(),
                ["orderby"] = "add",
                ["page"] = page,
                ["pagelimit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["lang"] = "en",
                ["app_version"] = "1.2"
            },
            includeIdentity: true,
            cancellationToken).ConfigureAwait(false);

        if (response.Code <= 0)
        {
            throw new MovieBoxProException(response.Msg ?? "MovieBoxPro TV list request failed.");
        }

        return JsonHelpers.AsList<MbpItem>(response.Data);
    }

    /// <summary>
    /// Searches the MovieBoxPro catalogue for movies and TV shows (module Search5).
    /// </summary>
    /// <param name="keyword">The title name to look for.</param>
    /// <param name="page">The page number, starting at 1.</param>
    /// <param name="limit">The page size.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching titles.</returns>
    public async Task<List<MbpItem>> SearchAsync(string keyword, int page, int limit, CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "Search5",
            new Dictionary<string, object?>
            {
                ["keyword"] = keyword,
                ["type"] = "all",
                ["page"] = page,
                ["pagelimit"] = limit.ToString(CultureInfo.InvariantCulture),
                ["lang"] = "en"
            },
            includeIdentity: true,
            cancellationToken).ConfigureAwait(false);

        if (response.Code <= 0)
        {
            throw new MovieBoxProException("MovieBoxPro search failed. " + (response.Msg ?? string.Empty));
        }

        return JsonHelpers.AsList<MbpItem>(response.Data);
    }

    /// <summary>
    /// Gets full movie details (module Movie_detail).
    /// </summary>
    /// <param name="mid">The movie id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The movie detail.</returns>
    public async Task<MbpItem> GetMovieDetailAsync(long mid, CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "Movie_detail",
            new Dictionary<string, object?> { ["mid"] = mid, ["lang"] = "en", ["app_version"] = "6.0" },
            includeIdentity: true,
            cancellationToken).ConfigureAwait(false);

        if (response.Code <= 0)
        {
            throw new MovieBoxProException(response.Msg ?? "MovieBoxPro movie detail request failed.");
        }

        return JsonHelpers.AsObject<MbpItem>(response.Data) ?? throw new MovieBoxProException("MovieBoxPro returned empty movie details.");
    }

    /// <summary>
    /// Gets full TV show details (module TV_detail_1).
    /// </summary>
    /// <param name="tid">The TV show id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The TV show detail.</returns>
    public async Task<MbpItem> GetTvDetailAsync(long tid, CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "TV_detail_1",
            new Dictionary<string, object?> { ["tid"] = tid, ["display_all"] = 1, ["lang"] = "en", ["app_version"] = "6.0" },
            includeIdentity: true,
            cancellationToken).ConfigureAwait(false);

        if (response.Code <= 0)
        {
            throw new MovieBoxProException(response.Msg ?? "MovieBoxPro TV detail request failed.");
        }

        return JsonHelpers.AsObject<MbpItem>(response.Data) ?? throw new MovieBoxProException("MovieBoxPro returned empty TV details.");
    }

    /// <summary>
    /// Gets the episodes of one season (module TV_episode).
    /// </summary>
    /// <param name="tid">The TV show id.</param>
    /// <param name="season">The season number.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The episodes of the season.</returns>
    public async Task<List<MbpEpisode>> GetEpisodesAsync(long tid, int season, CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "TV_episode",
            new Dictionary<string, object?>
            {
                ["tid"] = tid,
                ["season"] = season,
                ["display_all"] = 1,
                ["page"] = 1,
                ["pagelimit"] = 100,
                ["lang"] = "en"
            },
            includeIdentity: true,
            cancellationToken).ConfigureAwait(false);

        if (response.Code <= 0)
        {
            throw new MovieBoxProException(response.Msg ?? "MovieBoxPro episode request failed.");
        }

        return JsonHelpers.AsList<MbpEpisode>(response.Data);
    }

    /// <summary>
    /// Resolves a playable stream URL for a movie (module Movie_downloadurl_v4). Results are cached for a few minutes.
    /// </summary>
    /// <param name="mid">The movie id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stream URL, or null when no source is available.</returns>
    public Task<string?> ResolveMovieStreamAsync(long mid, CancellationToken cancellationToken)
    {
        return ResolveStreamCachedAsync($"m:{mid}", async () =>
        {
            var response = await CallAsync(
                "Movie_downloadurl_v4",
                new Dictionary<string, object?>
                {
                    ["mid"] = mid,
                    ["action"] = "play",
                    ["group"] = _group,
                    ["platform"] = "roku_tv"
                },
                includeIdentity: true,
                cancellationToken).ConfigureAwait(false);

            if (response.Code <= 0)
            {
                throw new MovieBoxProException(DescribePlayError(response.Msg));
            }

            var data = JsonHelpers.AsObject<MbpDownloadData>(response.Data);
            return PickBest(ExtractStreams(data));
        }, cancellationToken);
    }

    /// <summary>
    /// Resolves a playable stream URL for an episode (module TV_downloadurl_v4). Results are cached for a few minutes.
    /// </summary>
    /// <param name="tid">The TV show id.</param>
    /// <param name="season">The season number.</param>
    /// <param name="episode">The episode number.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stream URL, or null when no source is available.</returns>
    public Task<string?> ResolveEpisodeStreamAsync(long tid, int season, int episode, CancellationToken cancellationToken)
    {
        return ResolveStreamCachedAsync($"e:{tid}:{season}:{episode}", async () =>
        {
            var response = await CallAsync(
                "TV_downloadurl_v4",
                new Dictionary<string, object?>
                {
                    ["tid"] = tid,
                    ["season"] = season,
                    ["episode"] = episode,
                    ["action"] = "play",
                    ["group"] = _group,
                    ["platform"] = "roku_tv"
                },
                includeIdentity: true,
                cancellationToken).ConfigureAwait(false);

            if (response.Code <= 0)
            {
                throw new MovieBoxProException(DescribePlayError(response.Msg));
            }

            var data = JsonHelpers.AsObject<MbpDownloadData>(response.Data);
            return PickBest(ExtractStreams(data));
        }, cancellationToken);
    }

    private static string DescribePlayError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "MovieBoxPro did not return a stream.";
        }

        if (message.Contains("upgrade", StringComparison.OrdinalIgnoreCase)
            || message.Contains("VIP", StringComparison.OrdinalIgnoreCase)
            || message.Contains("login", StringComparison.OrdinalIgnoreCase))
        {
            return "MovieBoxPro refused playback. Is the connection still logged in, and is the account a VIP member?";
        }

        return message!;
    }

    private static async Task<string?> ResolveStreamCachedAsync(string key, Func<Task<string?>> fetch, CancellationToken cancellationToken)
    {
        if (StreamCache.TryGetValue(key, out var entry) && entry.ExpiresUtc > DateTime.UtcNow)
        {
            return entry.Url;
        }

        var url = await fetch().ConfigureAwait(false);
        if (!string.IsNullOrEmpty(url))
        {
            StreamCache[key] = (url!, DateTime.UtcNow.AddMinutes(8));
        }

        return url;
    }

    private static List<(string Quality, string Url, string Format)> ExtractStreams(MbpDownloadData? data)
    {
        var streams = new List<(string Quality, string Url, string Format)>();
        if (data?.List is null)
        {
            return streams;
        }

        foreach (var source in data.List)
        {
            if (source.OrgFile is not null)
            {
                var orgUrl = source.OrgFile.Path;
                if (!string.IsNullOrWhiteSpace(orgUrl))
                {
                    streams.Add(("org", orgUrl!, NormalizeFormat(source.OrgFile.Format, orgUrl!)));
                }
            }

            if (source.QualityList is not null)
            {
                foreach (var quality in source.QualityList)
                {
                    if (string.Equals(quality.Type, "audio", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var url = !string.IsNullOrWhiteSpace(quality.Path) ? quality.Path : quality.M3u8Url;
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        streams.Add((quality.Quality ?? "auto", url!, NormalizeFormat(quality.Format, url!)));
                    }
                }
            }

            if (source.HlsQualityList is not null)
            {
                foreach (var quality in source.HlsQualityList)
                {
                    if (string.Equals(quality.Type, "audio", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(quality.Quality, "org", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var url = !string.IsNullOrWhiteSpace(quality.M3u8Url) ? quality.M3u8Url : quality.Path;
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        streams.Add((quality.Quality ?? "auto", url!, "hls"));
                    }
                }
            }
        }

        return streams;
    }

    private static string NormalizeFormat(string? format, string url)
    {
        if (!string.IsNullOrWhiteSpace(format))
        {
            return format!.Trim().ToLowerInvariant();
        }

        if (url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
        {
            return "hls";
        }

        return "mp4";
    }

    private static string? PickBest(List<(string Quality, string Url, string Format)> streams)
    {
        if (streams.Count == 0)
        {
            return null;
        }

        return streams.OrderBy(StreamRank).First().Url;
    }

    private static int StreamRank((string Quality, string Url, string Format) stream)
    {
        var quality = stream.Quality.Trim().ToLowerInvariant();

        // The original file is usually VIP only, so it is only a fallback.
        if (quality == "org")
        {
            return 1000;
        }

        var index = Array.IndexOf(QualityPreference, quality);
        if (index < 0)
        {
            index = 50;
        }

        // Prefer direct files over HLS playlists at the same quality.
        var formatPenalty = stream.Format == "hls" ? 5 : 0;
        return index + formatPenalty;
    }

    private async Task<MbpResponse> CallAsync(string module, Dictionary<string, object?> fields, bool includeIdentity, CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object?>
        {
            ["module"] = module,
            ["expired_date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 43200
        };

        if (includeIdentity)
        {
            payload["uid"] = _uid;
            payload["open_udid"] = _openUdid;
        }

        foreach (var pair in fields)
        {
            payload[pair.Key] = pair.Value;
        }

        var json = JsonSerializer.Serialize(payload);
        var param = BuildParam(json);
        var url = ApiUrl + "?data=" + Uri.EscapeDataString(param) + "&appid=28";

        var body = await SendThrottledAsync(url, cancellationToken).ConfigureAwait(false);

        MbpResponse? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<MbpResponse>(body, JsonHelpers.Options);
        }
        catch (JsonException)
        {
            throw new MovieBoxProException("MovieBoxPro returned an invalid answer.");
        }

        return parsed ?? throw new MovieBoxProException("MovieBoxPro returned an empty answer.");
    }

    /// <summary>
    /// Sends one request with pacing. On HTTP 429 it slows the pacing down, waits, and retries.
    /// Throws <see cref="MovieBoxProRateLimitException"/> when the limit does not clear.
    /// </summary>
    /// <param name="url">The full request URL.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The response body of a successful request.</returns>
    private static async Task<string> SendThrottledAsync(string url, CancellationToken cancellationToken)
    {
        await RequestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                var wait = Volatile.Read(ref _minIntervalMs) - (DateTime.UtcNow - _lastRequestUtc).TotalMilliseconds;
                if (wait > 0)
                {
                    await Task.Delay((int)wait, cancellationToken).ConfigureAwait(false);
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", RokuUserAgent);

                // Cloudflare in front of MovieBoxPro refuses requests that have no Accept header.
                request.Headers.TryAddWithoutValidation("Accept", "*/*");

                HttpResponseMessage response;
                try
                {
                    response = await SharedHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException ex)
                {
                    _lastRequestUtc = DateTime.UtcNow;
                    throw new MovieBoxProException("Cannot reach MovieBoxPro: " + ex.Message);
                }
                catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    _lastRequestUtc = DateTime.UtcNow;
                    throw new MovieBoxProException("MovieBoxPro did not answer in time.");
                }

                using (response)
                {
                    _lastRequestUtc = DateTime.UtcNow;
                    var status = (int)response.StatusCode;

                    if (status == 429)
                    {
                        if (attempt >= MaxAttempts)
                        {
                            throw new MovieBoxProRateLimitException("MovieBoxPro is limiting requests (HTTP 429).");
                        }

                        // Next requests are slower, the retry waits longer each time.
                        Volatile.Write(ref _minIntervalMs, Math.Min(MaxIntervalMs, Math.Max(MinIntervalMs, Volatile.Read(ref _minIntervalMs) * 2)));
                        _successStreak = 0;
                        await Task.Delay(GetRetryDelay(response, attempt), cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    if (status < 200 || status >= 300)
                    {
                        throw new MovieBoxProException($"MovieBoxPro returned HTTP {status}.");
                    }

                    RecordSuccess();
                    return body;
                }
            }
        }
        finally
        {
            RequestGate.Release();
        }
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter is not null)
        {
            TimeSpan? hint = null;
            if (retryAfter.Delta is { } delta && delta > TimeSpan.Zero)
            {
                hint = delta;
            }
            else if (retryAfter.Date is { } date)
            {
                var until = date - DateTimeOffset.UtcNow;
                if (until > TimeSpan.Zero)
                {
                    hint = until;
                }
            }

            if (hint is { } value)
            {
                return value < TimeSpan.FromSeconds(90) ? value : TimeSpan.FromSeconds(90);
            }
        }

        // 5, 10, 20, 40 seconds.
        return TimeSpan.FromSeconds(5 * Math.Pow(2, attempt - 1));
    }

    private static void RecordSuccess()
    {
        if (Volatile.Read(ref _minIntervalMs) <= MinIntervalMs)
        {
            return;
        }

        _successStreak++;
        if (_successStreak >= 15)
        {
            _successStreak = 0;
            Volatile.Write(ref _minIntervalMs, Math.Max(MinIntervalMs, Volatile.Read(ref _minIntervalMs) - 100));
        }
    }

    private static string BuildParam(string json)
    {
        var plain = Encoding.UTF8.GetBytes(json);

        // MovieBoxPro uses single DES. TripleDES rejects this key because K || K || K equals the DES key.
#pragma warning disable SYSLIB0021
        using var des = DES.Create();
#pragma warning restore SYSLIB0021
        des.Mode = CipherMode.CBC;
        des.Padding = PaddingMode.PKCS7;
        des.Key = DesKey;
        des.IV = DesIv;

        using var encryptor = des.CreateEncryptor();
        var cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
        var encryptData = Convert.ToBase64String(cipher);

        var appKey = Md5Hex(AppKey);
        var verify = Md5Hex(appKey + SKey + encryptData);
        var inner = "{\"app_key\":\"" + appKey + "\",\"encrypt_data\":\"" + encryptData + "\",\"verify\":\"" + verify + "\"}";

        return Convert.ToBase64String(Encoding.UTF8.GetBytes(inner));
    }

    private static string Md5Hex(string value)
    {
        return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        return client;
    }
}
