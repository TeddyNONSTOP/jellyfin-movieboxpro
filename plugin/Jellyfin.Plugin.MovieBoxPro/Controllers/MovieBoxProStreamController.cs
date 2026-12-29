using Jellyfin.Plugin.MovieBoxPro.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MovieBoxPro.Controllers;

/// <summary>
/// Stream redirect endpoints referenced by the .strm files. The MovieBoxPro play URL is looked up on demand,
/// so expiring MovieBoxPro links never end up in the library.
/// </summary>
[ApiController]
[Route("MovieBoxPro")]
public class MovieBoxProStreamController : ControllerBase
{
    private readonly ILogger<MovieBoxProStreamController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MovieBoxProStreamController"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public MovieBoxProStreamController(ILogger<MovieBoxProStreamController> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Redirects to the current stream URL of a movie.
    /// </summary>
    /// <param name="id">The MovieBoxPro movie id.</param>
    /// <param name="k">The stream key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A redirect to the stream URL.</returns>
    [HttpGet("Stream/m/{id:long}")]
    [AllowAnonymous]
    public Task<IActionResult> StreamMovie(long id, [FromQuery(Name = "k")] string? k, CancellationToken cancellationToken)
    {
        return ResolveAndRedirect(id, 0, 0, k, cancellationToken);
    }

    /// <summary>
    /// Redirects to the current stream URL of an episode.
    /// </summary>
    /// <param name="id">The MovieBoxPro TV show id.</param>
    /// <param name="season">The season number.</param>
    /// <param name="episode">The episode number.</param>
    /// <param name="k">The stream key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A redirect to the stream URL.</returns>
    [HttpGet("Stream/e/{id:long}/{season:int}/{episode:int}")]
    [AllowAnonymous]
    public Task<IActionResult> StreamEpisode(long id, int season, int episode, [FromQuery(Name = "k")] string? k, CancellationToken cancellationToken)
    {
        return ResolveAndRedirect(id, season, episode, k, cancellationToken);
    }

    private async Task<IActionResult> ResolveAndRedirect(long id, int season, int episode, string? key, CancellationToken cancellationToken)
    {
        Plugin.EnsureDefaults();
        var config = Plugin.Instance!.Configuration;

        if (string.IsNullOrEmpty(config.StreamKey) || !string.Equals(key, config.StreamKey, StringComparison.Ordinal))
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(config.UidV2))
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            var client = new MovieBoxProClient(config.UidV2, config.OpenUdid, config.ServerGroup);
            var url = season > 0
                ? await client.ResolveEpisodeStreamAsync(id, season, episode, cancellationToken).ConfigureAwait(false)
                : await client.ResolveMovieStreamAsync(id, cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrEmpty(url))
            {
                return NotFound();
            }

            return Redirect(url!);
        }
        catch (OperationCanceledException)
        {
            return StatusCode(499);
        }
        catch (MovieBoxProException ex)
        {
            _logger.LogWarning(ex, "MovieBoxPro: stream lookup failed for {Id} (season {Season}, episode {Episode})", id, season, episode);
            return StatusCode(StatusCodes.Status502BadGateway);
        }
    }
}
