using System.Text;
using Jellyfin.Plugin.MovieBoxPro.Sync;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MovieBoxPro.Controllers;

/// <summary>
/// Standalone search and add page for phones, tablets and TV browsers. Access needs the stream key, like the stream links.
/// </summary>
[ApiController]
[Route("MovieBoxPro/Find")]
public class MovieBoxProFindController : ControllerBase
{
    private const string PageResource = "Jellyfin.Plugin.MovieBoxPro.Configuration.findPage.html";
    private static string? _pageHtml;

    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<MovieBoxProFindController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MovieBoxProFindController"/> class.
    /// </summary>
    /// <param name="libraryManager">The Jellyfin library manager.</param>
    /// <param name="logger">The logger.</param>
    public MovieBoxProFindController(ILibraryManager libraryManager, ILogger<MovieBoxProFindController> logger)
    {
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <summary>
    /// Returns the search and add page.
    /// </summary>
    /// <param name="k">The stream key.</param>
    /// <returns>The page.</returns>
    [HttpGet]
    [AllowAnonymous]
    public IActionResult Page([FromQuery(Name = "k")] string? k)
    {
        if (!IsKeyValid(k))
        {
            return NotFound();
        }

        return Content(GetPageHtml(), "text/html; charset=utf-8", Encoding.UTF8);
    }

    /// <summary>
    /// Searches the MovieBoxPro catalogue for the page.
    /// </summary>
    /// <param name="k">The stream key.</param>
    /// <param name="query">The title name to look for.</param>
    /// <param name="page">The page number, starting at 1.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching titles and whether each one is already in the library.</returns>
    [HttpGet("Search")]
    [AllowAnonymous]
    public async Task<IActionResult> Search([FromQuery(Name = "k")] string? k, [FromQuery] string? query, [FromQuery] int page, CancellationToken cancellationToken)
    {
        if (!IsKeyValid(k))
        {
            return NotFound();
        }

        return await TitleActions.SearchAsync(Plugin.Instance!.Configuration, query, page, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds one movie or TV show from a search result to the library.
    /// </summary>
    /// <param name="k">The stream key.</param>
    /// <param name="id">The MovieBoxPro id.</param>
    /// <param name="boxType">1 for a movie, 2 for a TV show.</param>
    /// <param name="title">The title from the search result, used as a fallback.</param>
    /// <param name="year">The year from the search result, used as a fallback.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The add result.</returns>
    [HttpPost("Add")]
    [AllowAnonymous]
    public async Task<IActionResult> Add([FromQuery(Name = "k")] string? k, [FromQuery] long id, [FromQuery] int boxType, [FromQuery] string? title, [FromQuery] int year, CancellationToken cancellationToken)
    {
        if (!IsKeyValid(k))
        {
            return NotFound();
        }

        var config = Plugin.Instance!.Configuration;
        RememberServerUrl(config);
        return await TitleActions.AddAsync(_libraryManager, _logger, config, id, boxType, title, year, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsKeyValid(string? key)
    {
        Plugin.EnsureDefaults();
        var config = Plugin.Instance?.Configuration;
        return config is not null
            && !string.IsNullOrEmpty(config.StreamKey)
            && string.Equals(key, config.StreamKey, StringComparison.Ordinal);
    }

    private static string GetPageHtml()
    {
        if (_pageHtml is not null)
        {
            return _pageHtml;
        }

        using var stream = typeof(MovieBoxProFindController).Assembly.GetManifestResourceStream(PageResource);
        if (stream is null)
        {
            return "<!DOCTYPE html><html><body><p>MovieBoxPro search page is missing.</p></body></html>";
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        _pageHtml = reader.ReadToEnd();
        return _pageHtml;
    }

    private void RememberServerUrl(Configuration.PluginConfiguration config)
    {
        if (!string.IsNullOrWhiteSpace(config.ServerBaseUrl) || Request is null || !Request.Host.HasValue)
        {
            return;
        }

        var scheme = string.IsNullOrWhiteSpace(Request.Scheme) ? "http" : Request.Scheme;
        config.ServerBaseUrl = scheme + "://" + Request.Host.Value;
        Plugin.Instance!.UpdateConfiguration(config);
    }
}
