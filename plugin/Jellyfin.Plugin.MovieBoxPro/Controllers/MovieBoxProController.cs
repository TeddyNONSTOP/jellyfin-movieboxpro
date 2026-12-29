using Jellyfin.Plugin.MovieBoxPro.Api;
using Jellyfin.Plugin.MovieBoxPro.Configuration;
using Jellyfin.Plugin.MovieBoxPro.Sync;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MovieBoxPro.Controllers;

/// <summary>
/// Admin endpoints used by the plugin configuration page.
/// </summary>
[ApiController]
[Route("MovieBoxPro")]
[Authorize(Policy = Policies.RequiresElevation)]
public class MovieBoxProController : ControllerBase
{
    private readonly MovieBoxProSyncService _sync;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<MovieBoxProController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MovieBoxProController"/> class.
    /// </summary>
    /// <param name="sync">The sync service.</param>
    /// <param name="libraryManager">The Jellyfin library manager.</param>
    /// <param name="logger">The logger.</param>
    public MovieBoxProController(MovieBoxProSyncService sync, ILibraryManager libraryManager, ILogger<MovieBoxProController> logger)
    {
        _sync = sync;
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets the current connection and sync status.
    /// </summary>
    /// <returns>The status.</returns>
    [HttpGet("Status")]
    public IActionResult GetStatus()
    {
        Plugin.EnsureDefaults();
        return Ok(BuildStatus(Plugin.Instance!.Configuration));
    }

    /// <summary>
    /// Requests a new device login code.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The login code.</returns>
    [HttpPost("Login/Code")]
    public async Task<IActionResult> GetLoginCode(CancellationToken cancellationToken)
    {
        Plugin.EnsureDefaults();
        var config = Plugin.Instance!.Configuration;
        RememberServerUrl(config);

        try
        {
            var client = new MovieBoxProClient(string.Empty, config.OpenUdid, config.ServerGroup);
            var code = await client.GetLoginCodeAsync(cancellationToken).ConfigureAwait(false);
            return Ok(new
            {
                code,
                message = "Enter this code in the MovieBoxPro app or website, then press Check login."
            });
        }
        catch (MovieBoxProException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Checks whether the login code was approved and stores the session token.
    /// </summary>
    /// <param name="code">The login code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The connection state.</returns>
    [HttpPost("Login/Check")]
    public async Task<IActionResult> CheckLogin([FromQuery] string? code, CancellationToken cancellationToken)
    {
        Plugin.EnsureDefaults();
        var config = Plugin.Instance!.Configuration;

        if (string.IsNullOrWhiteSpace(code))
        {
            return BadRequest(new { message = "Missing login code." });
        }

        try
        {
            var client = new MovieBoxProClient(string.Empty, config.OpenUdid, config.ServerGroup);
            var result = await client.CheckLoginAsync(code!.Trim(), cancellationToken).ConfigureAwait(false);

            if (result.Success && result.User is not null)
            {
                config.UidV2 = result.User.UidV2;
                config.Uid = result.User.Uid;
                config.Username = result.User.Username;
                Plugin.Instance.UpdateConfiguration(config);

                var name = string.IsNullOrWhiteSpace(config.Username) ? "MovieBoxPro" : config.Username;
                return Ok(new { connected = true, username = config.Username, message = "Connected to MovieBoxPro as " + name + "." });
            }

            return Ok(new { connected = false, message = TranslateLoginMessage(result.Message) });
        }
        catch (MovieBoxProException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { message = ex.Message });
        }
    }

    /// <summary>
    /// Removes the stored MovieBoxPro session.
    /// </summary>
    /// <returns>The connection state.</returns>
    [HttpPost("Logout")]
    public IActionResult Logout()
    {
        Plugin.EnsureDefaults();
        var config = Plugin.Instance!.Configuration;
        config.UidV2 = string.Empty;
        config.Uid = string.Empty;
        config.Username = string.Empty;
        Plugin.Instance.UpdateConfiguration(config);
        return Ok(new { connected = false, message = "Disconnected from MovieBoxPro." });
    }

    /// <summary>
    /// Starts a library sync in the background.
    /// </summary>
    /// <returns>The sync state.</returns>
    [HttpPost("Sync")]
    public IActionResult StartSync()
    {
        Plugin.EnsureDefaults();
        var config = Plugin.Instance!.Configuration;

        if (string.IsNullOrWhiteSpace(config.UidV2))
        {
            return BadRequest(new { started = false, message = "Connect to MovieBoxPro first." });
        }

        RememberServerUrl(config);

        if (!_sync.TryStart(out var reason))
        {
            return Ok(new { started = false, message = reason });
        }

        return Ok(new { started = true, message = "Sync started." + (string.IsNullOrWhiteSpace(config.ServerBaseUrl) ? string.Empty : " You can close this page; the sync continues in the background.") });
    }

    /// <summary>
    /// Searches the MovieBoxPro catalogue for movies and TV shows.
    /// </summary>
    /// <param name="query">The title name to look for.</param>
    /// <param name="page">The page number, starting at 1.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching titles and whether each one is already in the library.</returns>
    [HttpGet("Search")]
    public async Task<IActionResult> Search([FromQuery] string? query, [FromQuery] int page, CancellationToken cancellationToken)
    {
        Plugin.EnsureDefaults();
        var config = Plugin.Instance!.Configuration;

        return await TitleActions.SearchAsync(config, query, page, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds one movie or TV show from a search result to the library.
    /// </summary>
    /// <param name="id">The MovieBoxPro id.</param>
    /// <param name="boxType">1 for a movie, 2 for a TV show.</param>
    /// <param name="title">The title from the search result, used as a fallback.</param>
    /// <param name="year">The year from the search result, used as a fallback.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The add result.</returns>
    [HttpPost("Search/Add")]
    public async Task<IActionResult> AddTitle([FromQuery] long id, [FromQuery] int boxType, [FromQuery] string? title, [FromQuery] int year, CancellationToken cancellationToken)
    {
        Plugin.EnsureDefaults();
        var config = Plugin.Instance!.Configuration;

        RememberServerUrl(config);
        return await TitleActions.AddAsync(_libraryManager, _logger, config, id, boxType, title, year, cancellationToken).ConfigureAwait(false);
    }

    private static string TranslateLoginMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Waiting for approval. Enter the code in the MovieBoxPro app, then press Check login again.";
        }

        if (message!.Contains("扫码", StringComparison.Ordinal))
        {
            return "Waiting for approval. Enter the code in the MovieBoxPro app, then press Check login again.";
        }

        if (message.Contains("param", StringComparison.OrdinalIgnoreCase)
            || message.Contains("code", StringComparison.OrdinalIgnoreCase)
            || message.Contains("expire", StringComparison.OrdinalIgnoreCase))
        {
            return "The code is not valid any more. Press Get login code and try again.";
        }

        return message;
    }

    private object BuildStatus(PluginConfiguration config)
    {
        return new
        {
            connected = !string.IsNullOrWhiteSpace(config.UidV2),
            username = config.Username,
            libraryPath = config.LibraryPath,
            moviesPath = Path.Combine(config.LibraryPath, "Movies"),
            showsPath = Path.Combine(config.LibraryPath, "Shows"),
            serverBaseUrl = config.ServerBaseUrl,
            lastSyncUtc = config.LastSyncUtc,
            lastSyncMessage = config.LastSyncMessage,
            isSyncing = _sync.IsRunning,
            syncProgress = _sync.Progress,
            syncMessage = _sync.Message
        };
    }

    private void RememberServerUrl(PluginConfiguration config)
    {
        if (!string.IsNullOrWhiteSpace(config.ServerBaseUrl))
        {
            return;
        }

        if (Request is null || !Request.Host.HasValue)
        {
            return;
        }

        var scheme = string.IsNullOrWhiteSpace(Request.Scheme) ? "http" : Request.Scheme;
        config.ServerBaseUrl = scheme + "://" + Request.Host.Value;
        Plugin.Instance!.UpdateConfiguration(config);
    }
}
