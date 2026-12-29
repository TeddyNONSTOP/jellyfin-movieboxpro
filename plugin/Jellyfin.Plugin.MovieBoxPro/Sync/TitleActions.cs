using Jellyfin.Plugin.MovieBoxPro.Api;
using Jellyfin.Plugin.MovieBoxPro.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MovieBoxPro.Sync;

/// <summary>
/// Search and add actions shared by the admin settings page and the standalone find page.
/// </summary>
public static class TitleActions
{
    /// <summary>
    /// The number of search results per page.
    /// </summary>
    public const int PageSize = 20;

    /// <summary>
    /// Searches the MovieBoxPro catalogue for movies and TV shows.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="query">The title name to look for.</param>
    /// <param name="page">The page number, starting at 1.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching titles and whether each one is already in the library.</returns>
    public static async Task<IActionResult> SearchAsync(PluginConfiguration config, string? query, int page, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new BadRequestObjectResult(new { message = "Type a title name first." });
        }

        if (string.IsNullOrWhiteSpace(config.UidV2))
        {
            return new BadRequestObjectResult(new { message = "Connect to MovieBoxPro first." });
        }

        var pageNumber = Math.Clamp(page <= 0 ? 1 : page, 1, 50);
        try
        {
            var client = new MovieBoxProClient(config.UidV2, config.OpenUdid, config.ServerGroup);
            var items = await client.SearchAsync(query!.Trim(), pageNumber, PageSize, cancellationToken).ConfigureAwait(false);
            var movieIds = LibrarySyncer.GetExistingIds(config.LibraryPath, shows: false);
            var showIds = LibrarySyncer.GetExistingIds(config.LibraryPath, shows: true);
            var results = new List<object>();
            foreach (var item in items)
            {
                var id = JsonHelpers.Long(item.Id);
                var boxType = JsonHelpers.Int(item.BoxType);
                if (id <= 0 || (boxType != 1 && boxType != 2))
                {
                    continue;
                }

                results.Add(new
                {
                    id,
                    boxType,
                    title = !string.IsNullOrWhiteSpace(item.Title) ? item.Title : item.Name,
                    year = JsonHelpers.Int(item.Year),
                    rating = JsonHelpers.Double(item.ImdbRating),
                    poster = item.Poster ?? string.Empty,
                    inLibrary = boxType == 2 ? showIds.Contains(id) : movieIds.Contains(id)
                });
            }

            return new OkObjectResult(new { items = results, page = pageNumber, hasMore = items.Count >= PageSize });
        }
        catch (MovieBoxProException ex)
        {
            return new ObjectResult(new { message = ex.Message }) { StatusCode = StatusCodes.Status502BadGateway };
        }
    }

    /// <summary>
    /// Adds one movie or TV show from a search result to the library.
    /// </summary>
    /// <param name="libraryManager">The Jellyfin library manager.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="id">The MovieBoxPro id.</param>
    /// <param name="boxType">1 for a movie, 2 for a TV show.</param>
    /// <param name="title">The title from the search result, used as a fallback.</param>
    /// <param name="year">The year from the search result, used as a fallback.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The add result.</returns>
    public static async Task<IActionResult> AddAsync(ILibraryManager libraryManager, ILogger logger, PluginConfiguration config, long id, int boxType, string? title, int year, CancellationToken cancellationToken)
    {
        if (id <= 0 || (boxType != 1 && boxType != 2))
        {
            return new BadRequestObjectResult(new { message = "Missing title id." });
        }

        if (string.IsNullOrWhiteSpace(config.UidV2))
        {
            return new BadRequestObjectResult(new { message = "Connect to MovieBoxPro first." });
        }

        try
        {
            var syncer = new LibrarySyncer(libraryManager, logger, config);
            var result = await syncer.AddTitleAsync(id, boxType, title, year, cancellationToken).ConfigureAwait(false);
            return new OkObjectResult(new
            {
                added = result.Added,
                alreadyExists = result.AlreadyExists,
                folder = result.Folder,
                message = result.Message
            });
        }
        catch (MovieBoxProException ex)
        {
            return new ObjectResult(new { message = ex.Message }) { StatusCode = StatusCodes.Status502BadGateway };
        }
    }
}
