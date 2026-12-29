using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Jellyfin.Plugin.MovieBoxPro.Api;
using Jellyfin.Plugin.MovieBoxPro.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MovieBoxPro.Sync;

/// <summary>
/// The result of one library sync.
/// </summary>
public sealed class SyncResult
{
    /// <summary>Gets or sets the number of movies written.</summary>
    public int Movies { get; set; }

    /// <summary>Gets or sets the number of TV shows written.</summary>
    public int Shows { get; set; }

    /// <summary>Gets or sets the number of episodes written.</summary>
    public int Episodes { get; set; }

    /// <summary>Gets or sets the summary message.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the sync stopped early because MovieBoxPro limited the requests.</summary>
    public bool RateLimited { get; set; }
}

/// <summary>
/// Writes MovieBoxPro movies and TV shows into the configured folder as .strm, .nfo and image files.
/// </summary>
public sealed class LibrarySyncer
{
    private const string ManifestFileName = "movieboxpro-manifest.json";
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly HttpClient ImageHttp = CreateImageHttpClient();

    private readonly ILibraryManager _libraryManager;
    private readonly ILogger _logger;
    private readonly PluginConfiguration _config;
    private bool _rateLimited;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibrarySyncer"/> class.
    /// </summary>
    /// <param name="libraryManager">The Jellyfin library manager.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="config">The plugin configuration.</param>
    public LibrarySyncer(ILibraryManager libraryManager, ILogger logger, PluginConfiguration config)
    {
        _libraryManager = libraryManager;
        _logger = logger;
        _config = config;
    }

    private sealed class SyncManifest
    {
        public List<string> MovieFolders { get; set; } = [];

        public List<string> ShowFolders { get; set; } = [];

        public List<string> PinnedMovieFolders { get; set; } = [];

        public List<string> PinnedShowFolders { get; set; } = [];
    }

    /// <summary>
    /// The result of adding one title from search.
    /// </summary>
    public sealed class AddTitleResult
    {
        /// <summary>Gets or sets a value indicating whether the title was written to the library.</summary>
        public bool Added { get; set; }

        /// <summary>Gets or sets a value indicating whether the title was already in the library.</summary>
        public bool AlreadyExists { get; set; }

        /// <summary>Gets or sets the folder of the title.</summary>
        public string Folder { get; set; } = string.Empty;

        /// <summary>Gets or sets the number of episodes written.</summary>
        public int Episodes { get; set; }

        /// <summary>Gets or sets the message for the user.</summary>
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// Runs one full sync.
    /// </summary>
    /// <param name="progress">Progress reporter (0-100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sync result.</returns>
    public async Task<SyncResult> SyncAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_config.UidV2))
        {
            throw new MovieBoxProException("MovieBoxPro is not connected. Open the plugin settings and log in first.");
        }

        var libraryPath = _config.LibraryPath;
        if (string.IsNullOrWhiteSpace(libraryPath))
        {
            throw new MovieBoxProException("The library folder is not set.");
        }

        var baseUrl = NormalizeBaseUrl(_config.ServerBaseUrl);
        if (baseUrl.Length == 0)
        {
            throw new MovieBoxProException("The Jellyfin address for clients is not set. Save the plugin settings first.");
        }

        Directory.CreateDirectory(libraryPath);
        var manifestPath = Path.Combine(libraryPath, ManifestFileName);
        var manifest = LoadManifest(manifestPath);
        var client = new MovieBoxProClient(_config.UidV2, _config.OpenUdid, _config.ServerGroup);
        var pages = Math.Clamp(_config.PagesPerList, 0, 20);
        var result = new SyncResult();

        if (_config.SyncMovies)
        {
            try
            {
                progress?.Report(2);
                var movies = await CollectMoviesAsync(client, pages, cancellationToken).ConfigureAwait(false);
                progress?.Report(5);
                result.Movies = await SyncMoviesAsync(client, movies, libraryPath, baseUrl, manifest, progress, 5, _config.SyncShows ? 50 : 95, cancellationToken).ConfigureAwait(false);
            }
            catch (MovieBoxProRateLimitException ex)
            {
                _logger.LogWarning(ex, "MovieBoxPro: rate limit reached while syncing movies");
                _rateLimited = true;
            }
        }

        if (_config.SyncShows && !_rateLimited)
        {
            try
            {
                var start = _config.SyncMovies ? 50 : 2;
                progress?.Report(start);
                var shows = await CollectShowsAsync(client, pages, cancellationToken).ConfigureAwait(false);
                progress?.Report(start + 3);
                result.Shows = await SyncShowsAsync(client, shows, libraryPath, baseUrl, manifest, progress, start + 3, 95, cancellationToken).ConfigureAwait(false);
            }
            catch (MovieBoxProRateLimitException ex)
            {
                _logger.LogWarning(ex, "MovieBoxPro: rate limit reached while syncing TV shows");
                _rateLimited = true;
            }
        }

        result.RateLimited = _rateLimited;
        SaveManifest(manifestPath, manifest);

        if (_config.RefreshLibrary && !_rateLimited)
        {
            progress?.Report(96);
            try
            {
                await _libraryManager.ValidateMediaLibrary(new Progress<double>(), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "MovieBoxPro: Jellyfin library scan request failed");
            }
        }

        progress?.Report(100);
        return result;
    }

    private static string NormalizeBaseUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        var trimmed = url!.Trim().TrimEnd('/');
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "http://" + trimmed;
        }

        return trimmed;
    }

    private async Task<Dictionary<long, MbpItem>> CollectMoviesAsync(MovieBoxProClient client, int pages, CancellationToken cancellationToken)
    {
        var items = new Dictionary<long, MbpItem>();

        try
        {
            var sections = await client.GetHomeAsync(cancellationToken).ConfigureAwait(false);
            foreach (var section in sections)
            {
                if (section.List is null || JsonHelpers.Int(section.BoxType) != 1)
                {
                    continue;
                }

                if (string.Equals(section.Type, "cat", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(section.Type, "playlist", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var item in section.List)
                {
                    var id = JsonHelpers.Long(item.Id);
                    if (id > 0)
                    {
                        items.TryAdd(id, item);
                    }
                }
            }
        }
        catch (MovieBoxProRateLimitException)
        {
            throw;
        }
        catch (MovieBoxProException ex)
        {
            _logger.LogWarning(ex, "MovieBoxPro: home feed request failed, continuing with the movie list");
        }

        for (var page = 1; page <= pages; page++)
        {
            var list = await client.GetMoviesAsync(page, 24, cancellationToken).ConfigureAwait(false);
            if (list.Count == 0)
            {
                break;
            }

            var added = 0;
            foreach (var item in list)
            {
                var id = JsonHelpers.Long(item.Id);
                if (id > 0 && items.TryAdd(id, item))
                {
                    added++;
                }
            }

            if (added == 0)
            {
                break;
            }
        }

        return items;
    }

    private async Task<Dictionary<long, MbpItem>> CollectShowsAsync(MovieBoxProClient client, int pages, CancellationToken cancellationToken)
    {
        var items = new Dictionary<long, MbpItem>();

        try
        {
            var sections = await client.GetHomeAsync(cancellationToken).ConfigureAwait(false);
            foreach (var section in sections)
            {
                if (section.List is null || JsonHelpers.Int(section.BoxType) != 2)
                {
                    continue;
                }

                if (string.Equals(section.Type, "cat", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(section.Type, "playlist", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var item in section.List)
                {
                    var id = JsonHelpers.Long(item.Id);
                    if (id > 0)
                    {
                        items.TryAdd(id, item);
                    }
                }
            }
        }
        catch (MovieBoxProRateLimitException)
        {
            throw;
        }
        catch (MovieBoxProException ex)
        {
            _logger.LogWarning(ex, "MovieBoxPro: home feed request failed, continuing with the TV list");
        }

        for (var page = 1; page <= pages; page++)
        {
            var list = await client.GetTvAsync(page, 24, cancellationToken).ConfigureAwait(false);
            if (list.Count == 0)
            {
                break;
            }

            var added = 0;
            foreach (var item in list)
            {
                var id = JsonHelpers.Long(item.Id);
                if (id > 0 && items.TryAdd(id, item))
                {
                    added++;
                }
            }

            if (added == 0)
            {
                break;
            }
        }

        return items;
    }

    private async Task<int> SyncMoviesAsync(
        MovieBoxProClient client,
        Dictionary<long, MbpItem> movies,
        string libraryPath,
        string baseUrl,
        SyncManifest manifest,
        IProgress<double>? progress,
        double progressStart,
        double progressEnd,
        CancellationToken cancellationToken)
    {
        var moviesRoot = Path.Combine(libraryPath, "Movies");
        Directory.CreateDirectory(moviesRoot);

        var previous = new HashSet<string>(manifest.MovieFolders, StringComparer.OrdinalIgnoreCase);
        var current = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pin in manifest.PinnedMovieFolders)
        {
            if (Directory.Exists(Path.Combine(moviesRoot, pin)))
            {
                current.Add(pin);
            }
        }

        var count = 0;
        var index = 0;

        foreach (var pair in movies.OrderBy(p => p.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            index++;
            progress?.Report(progressStart + ((progressEnd - progressStart) * index / Math.Max(1, movies.Count)));

            var id = pair.Key;
            var item = pair.Value;

            try
            {
                item = await FetchWithFallbackAsync(client, id, item, isShow: false, cancellationToken).ConfigureAwait(false);
                var folderName = await WriteMovieAsync(item, id, moviesRoot, baseUrl, current, cancellationToken).ConfigureAwait(false);
                count++;
            }
            catch (MovieBoxProRateLimitException)
            {
                _rateLimited = true;
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "MovieBoxPro: could not sync movie {Id}", id);
            }
        }

        if (_rateLimited)
        {
            // Keep the folders of the titles that were not reached yet.
            manifest.MovieFolders = [.. previous.Union(current, StringComparer.OrdinalIgnoreCase)];
        }
        else
        {
            RemoveStaleFolders(moviesRoot, previous, current);
            manifest.MovieFolders = [.. current];
        }

        return count;
    }

    private async Task<int> SyncShowsAsync(
        MovieBoxProClient client,
        Dictionary<long, MbpItem> shows,
        string libraryPath,
        string baseUrl,
        SyncManifest manifest,
        IProgress<double>? progress,
        double progressStart,
        double progressEnd,
        CancellationToken cancellationToken)
    {
        var showsRoot = Path.Combine(libraryPath, "Shows");
        Directory.CreateDirectory(showsRoot);

        var previous = new HashSet<string>(manifest.ShowFolders, StringComparer.OrdinalIgnoreCase);
        var current = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pin in manifest.PinnedShowFolders)
        {
            if (Directory.Exists(Path.Combine(showsRoot, pin)))
            {
                current.Add(pin);
            }
        }

        var episodes = 0;
        var count = 0;
        var index = 0;

        foreach (var pair in shows.OrderBy(p => p.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            index++;
            progress?.Report(progressStart + ((progressEnd - progressStart) * index / Math.Max(1, shows.Count)));

            var id = pair.Key;
            var item = pair.Value;

            try
            {
                item = await FetchWithFallbackAsync(client, id, item, isShow: true, cancellationToken).ConfigureAwait(false);
                var (folderName, showEpisodes) = await WriteShowAsync(item, id, showsRoot, baseUrl, current, cancellationToken).ConfigureAwait(false);
                episodes += showEpisodes;
                count++;
            }
            catch (MovieBoxProRateLimitException)
            {
                _rateLimited = true;
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "MovieBoxPro: could not sync TV show {Id}", id);
            }
        }

        if (_rateLimited)
        {
            // Keep the folders of the titles that were not reached yet.
            manifest.ShowFolders = [.. previous.Union(current, StringComparer.OrdinalIgnoreCase)];
        }
        else
        {
            RemoveStaleFolders(showsRoot, previous, current);
            manifest.ShowFolders = [.. current];
        }

        _episodeCount = episodes;
        return count;
    }

    private async Task<MbpItem> FetchWithFallbackAsync(MovieBoxProClient client, long id, MbpItem item, bool isShow, CancellationToken cancellationToken)
    {
        if (!_config.FetchDetails)
        {
            return item;
        }

        try
        {
            var detail = isShow
                ? await client.GetTvDetailAsync(id, cancellationToken).ConfigureAwait(false)
                : await client.GetMovieDetailAsync(id, cancellationToken).ConfigureAwait(false);
            return Merge(item, detail);
        }
        catch (MovieBoxProException ex) when (ex is not MovieBoxProRateLimitException)
        {
            _logger.LogWarning(ex, "MovieBoxPro: could not fetch details of {Kind} {Id}", isShow ? "TV show" : "movie", id);
            return item;
        }
    }

    private async Task<string> WriteMovieAsync(MbpItem item, long id, string moviesRoot, string baseUrl, HashSet<string> used, CancellationToken cancellationToken)
    {
        var title = FirstNonEmpty(item.Title, item.Name, "Movie " + id.ToString(CultureInfo.InvariantCulture));
        var year = JsonHelpers.Int(item.Year);
        var folderName = UniqueName(used, SafeName(year > 1800 ? $"{title} ({year})" : title));
        var folder = Path.Combine(moviesRoot, folderName);
        Directory.CreateDirectory(folder);

        var fileBase = SafeName(title);
        await File.WriteAllTextAsync(
            Path.Combine(folder, fileBase + ".strm"),
            StreamUrl(baseUrl, $"m/{id}"),
            Utf8NoBom,
            cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(
            Path.Combine(folder, fileBase + ".nfo"),
            BuildMovieNfo(item, title, year),
            Utf8NoBom,
            cancellationToken).ConfigureAwait(false);

        await DownloadImageAsync(FirstNonEmpty(item.Poster, item.PosterMin, item.PosterOrg), Path.Combine(folder, "poster.jpg"), cancellationToken).ConfigureAwait(false);
        await DownloadImageAsync(FirstNonEmpty(item.Banner, item.BannerMini), Path.Combine(folder, "fanart.jpg"), cancellationToken).ConfigureAwait(false);
        return folderName;
    }

    private async Task<(string FolderName, int Episodes)> WriteShowAsync(MbpItem item, long id, string showsRoot, string baseUrl, HashSet<string> used, CancellationToken cancellationToken)
    {
        var title = FirstNonEmpty(item.Title, item.Name, "Show " + id.ToString(CultureInfo.InvariantCulture));
        var year = JsonHelpers.Int(item.Year);
        var folderName = UniqueName(used, SafeName(year > 1800 ? $"{title} ({year})" : title));
        var folder = Path.Combine(showsRoot, folderName);
        Directory.CreateDirectory(folder);

        await File.WriteAllTextAsync(
            Path.Combine(folder, "tvshow.nfo"),
            BuildShowNfo(item, title, year),
            Utf8NoBom,
            cancellationToken).ConfigureAwait(false);

        await DownloadImageAsync(FirstNonEmpty(item.Poster, item.PosterMin, item.PosterOrg), Path.Combine(folder, "poster.jpg"), cancellationToken).ConfigureAwait(false);
        await DownloadImageAsync(FirstNonEmpty(item.Banner, item.BannerMini), Path.Combine(folder, "fanart.jpg"), cancellationToken).ConfigureAwait(false);

        var client = new MovieBoxProClient(_config.UidV2, _config.OpenUdid, _config.ServerGroup);
        var episodes = 0;
        var seasons = ParseSeasons(item.Season, item.MaxSeason);
        foreach (var season in seasons)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<MbpEpisode> seasonEpisodes;
            try
            {
                seasonEpisodes = await client.GetEpisodesAsync(id, season, cancellationToken).ConfigureAwait(false);
            }
            catch (MovieBoxProException ex) when (ex is not MovieBoxProRateLimitException)
            {
                _logger.LogWarning(ex, "MovieBoxPro: could not fetch episodes of show {Id} season {Season}", id, season);
                continue;
            }

            if (seasonEpisodes.Count == 0)
            {
                continue;
            }

            var seasonFolder = Path.Combine(folder, string.Format(CultureInfo.InvariantCulture, "Season {0:00}", season));

            foreach (var episode in seasonEpisodes)
            {
                var episodeNumber = JsonHelpers.Int(episode.Episode);
                if (episodeNumber <= 0)
                {
                    continue;
                }

                Directory.CreateDirectory(seasonFolder);
                var episodeTitle = FirstNonEmpty(episode.Title, "Episode " + episodeNumber);
                var episodeFile = SafeName(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} - S{1:00}E{2:00} - {3}",
                    title,
                    season,
                    episodeNumber,
                    episodeTitle));

                await File.WriteAllTextAsync(
                    Path.Combine(seasonFolder, episodeFile + ".strm"),
                    StreamUrl(baseUrl, $"e/{id}/{season}/{episodeNumber}"),
                    Utf8NoBom,
                    cancellationToken).ConfigureAwait(false);
                await File.WriteAllTextAsync(
                    Path.Combine(seasonFolder, episodeFile + ".nfo"),
                    BuildEpisodeNfo(episode, episodeTitle, season, episodeNumber),
                    Utf8NoBom,
                    cancellationToken).ConfigureAwait(false);

                episodes++;
            }
        }

        return (folderName, episodes);
    }

    /// <summary>
    /// Adds one movie or TV show from a search result to the library. The title stays in the library after later syncs.
    /// </summary>
    /// <param name="id">The MovieBoxPro id.</param>
    /// <param name="boxType">1 for a movie, 2 for a TV show.</param>
    /// <param name="fallbackTitle">A title to use when the detail answer has no title.</param>
    /// <param name="fallbackYear">A year to use when the detail answer has no year.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The add result.</returns>
    public async Task<AddTitleResult> AddTitleAsync(long id, int boxType, string? fallbackTitle, int fallbackYear, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_config.UidV2))
        {
            throw new MovieBoxProException("MovieBoxPro is not connected. Open the plugin settings and log in first.");
        }

        var libraryPath = _config.LibraryPath;
        if (string.IsNullOrWhiteSpace(libraryPath))
        {
            throw new MovieBoxProException("The library folder is not set.");
        }

        var baseUrl = NormalizeBaseUrl(_config.ServerBaseUrl);
        if (baseUrl.Length == 0)
        {
            throw new MovieBoxProException("The Jellyfin address for clients is not set. Save the plugin settings first.");
        }

        Directory.CreateDirectory(libraryPath);
        var manifestPath = Path.Combine(libraryPath, ManifestFileName);
        var manifest = LoadManifest(manifestPath);
        var client = new MovieBoxProClient(_config.UidV2, _config.OpenUdid, _config.ServerGroup);
        var isShow = boxType == 2;
        var root = Path.Combine(libraryPath, isShow ? "Shows" : "Movies");
        Directory.CreateDirectory(root);

        var existingFolder = FindFolderForId(root, isShow, id);
        if (existingFolder is not null)
        {
            return new AddTitleResult { AlreadyExists = true, Folder = existingFolder, Message = "This title is already in your library." };
        }

        var fallback = new MbpItem
        {
            Title = fallbackTitle ?? string.Empty,
            Year = fallbackYear > 0 ? JsonSerializer.SerializeToElement(fallbackYear) : default
        };

        MbpItem item;
        try
        {
            var detail = isShow
                ? await client.GetTvDetailAsync(id, cancellationToken).ConfigureAwait(false)
                : await client.GetMovieDetailAsync(id, cancellationToken).ConfigureAwait(false);
            item = Merge(fallback, detail);
        }
        catch (MovieBoxProException ex) when (ex is not MovieBoxProRateLimitException)
        {
            return new AddTitleResult { Message = "MovieBoxPro did not return details for this title. " + ex.Message };
        }

        var used = ExistingFolderNames(root);
        var result = new AddTitleResult { Added = true };
        if (isShow)
        {
            var (folderName, episodes) = await WriteShowAsync(item, id, root, baseUrl, used, cancellationToken).ConfigureAwait(false);
            result.Folder = folderName;
            result.Episodes = episodes;
            result.Message = $"Added the TV show to your library ({episodes} episodes). Jellyfin lists it after the library scan.";
            if (!manifest.ShowFolders.Contains(folderName, StringComparer.OrdinalIgnoreCase))
            {
                manifest.ShowFolders.Add(folderName);
            }

            if (!manifest.PinnedShowFolders.Contains(folderName, StringComparer.OrdinalIgnoreCase))
            {
                manifest.PinnedShowFolders.Add(folderName);
            }
        }
        else
        {
            var folderName = await WriteMovieAsync(item, id, root, baseUrl, used, cancellationToken).ConfigureAwait(false);
            result.Folder = folderName;
            result.Message = "Added the movie to your library. Jellyfin lists it after the library scan.";
            if (!manifest.MovieFolders.Contains(folderName, StringComparer.OrdinalIgnoreCase))
            {
                manifest.MovieFolders.Add(folderName);
            }

            if (!manifest.PinnedMovieFolders.Contains(folderName, StringComparer.OrdinalIgnoreCase))
            {
                manifest.PinnedMovieFolders.Add(folderName);
            }
        }

        SaveManifest(manifestPath, manifest);

        if (_config.RefreshLibrary)
        {
            try
            {
                await _libraryManager.ValidateMediaLibrary(new Progress<double>(), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "MovieBoxPro: Jellyfin library scan request failed");
            }
        }

        return result;
    }

    /// <summary>
    /// Gets the MovieBoxPro ids of the movies or TV shows that are already in the library.
    /// </summary>
    /// <param name="libraryPath">The library folder.</param>
    /// <param name="shows">True for TV shows, false for movies.</param>
    /// <returns>The ids found in the pointer files.</returns>
    public static HashSet<long> GetExistingIds(string? libraryPath, bool shows)
    {
        var ids = new HashSet<long>();
        if (string.IsNullOrWhiteSpace(libraryPath))
        {
            return ids;
        }

        var root = Path.Combine(libraryPath!, shows ? "Shows" : "Movies");
        if (!Directory.Exists(root))
        {
            return ids;
        }

        var marker = shows ? "/Stream/e/" : "/Stream/m/";
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            try
            {
                var taken = 0;
                foreach (var file in Directory.EnumerateFiles(dir, "*.strm", SearchOption.AllDirectories))
                {
                    if (++taken > 30)
                    {
                        break;
                    }

                    var text = File.ReadAllText(file);
                    var idx = text.IndexOf(marker, StringComparison.Ordinal);
                    if (idx < 0)
                    {
                        continue;
                    }

                    var start = idx + marker.Length;
                    var end = start;
                    while (end < text.Length && char.IsDigit(text[end]))
                    {
                        end++;
                    }

                    if (end > start && long.TryParse(text.AsSpan(start, end - start), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                    {
                        ids.Add(id);
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return ids;
    }

    private static string? FindFolderForId(string root, bool shows, long id)
    {
        var target = (shows ? "/Stream/e/" : "/Stream/m/") + id.ToString(CultureInfo.InvariantCulture);
        var suffix = shows ? '/' : '?';
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            try
            {
                var taken = 0;
                foreach (var file in Directory.EnumerateFiles(dir, "*.strm", SearchOption.AllDirectories))
                {
                    if (++taken > 30)
                    {
                        break;
                    }

                    var text = File.ReadAllText(file);
                    var idx = text.IndexOf(target, StringComparison.Ordinal);
                    if (idx < 0)
                    {
                        continue;
                    }

                    var end = idx + target.Length;
                    if (end >= text.Length || text[end] == suffix)
                    {
                        return Path.GetFileName(dir);
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    private static HashSet<string> ExistingFolderNames(string root)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            names.Add(Path.GetFileName(dir));
        }

        return names;
    }

    private int _episodeCount;

    /// <summary>
    /// Gets the number of episodes written by the last sync.
    /// </summary>
    public int LastEpisodeCount => _episodeCount;

    private string StreamUrl(string baseUrl, string path)
    {
        return $"{baseUrl}/MovieBoxPro/Stream/{path}?k={_config.StreamKey}";
    }

    private void RemoveStaleFolders(string root, HashSet<string> previous, HashSet<string> current)
    {
        foreach (var old in previous)
        {
            if (!current.Contains(old))
            {
                TryDeleteDirectory(Path.Combine(root, old));
            }
        }
    }

    private void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
                _logger.LogInformation("MovieBoxPro: removed stale folder {Path}", path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "MovieBoxPro: could not remove stale folder {Path}", path);
        }
    }

    private static string UniqueName(HashSet<string> used, string name)
    {
        var candidate = name;
        var suffix = 2;
        while (!used.Add(candidate))
        {
            candidate = name + " (" + suffix.ToString(CultureInfo.InvariantCulture) + ")";
            suffix++;
        }

        return candidate;
    }

    private static MbpItem Merge(MbpItem listItem, MbpItem detail)
    {
        return new MbpItem
        {
            Id = detail.Id.ValueKind is JsonValueKind.Number or JsonValueKind.String ? detail.Id : listItem.Id,
            Title = FirstNonEmpty(detail.Title, listItem.Title, listItem.Name),
            Name = listItem.Name,
            Poster = FirstNonEmpty(detail.Poster, listItem.Poster),
            PosterMin = FirstNonEmpty(detail.PosterMin, listItem.PosterMin),
            PosterOrg = FirstNonEmpty(detail.PosterOrg, listItem.PosterOrg),
            BoxType = detail.BoxType.ValueKind != JsonValueKind.Undefined ? detail.BoxType : listItem.BoxType,
            Year = JsonHelpers.Int(detail.Year) > 0 ? detail.Year : listItem.Year,
            Imdb = FirstNonEmpty(detail.Imdb, listItem.Imdb),
            ImdbId = FirstNonEmpty(detail.ImdbId, listItem.ImdbId),
            ImdbRating = JsonHelpers.Double(detail.ImdbRating) > 0 ? detail.ImdbRating : listItem.ImdbRating,
            Runtime = JsonHelpers.Int(detail.Runtime) > 0 ? detail.Runtime : listItem.Runtime,
            Cats = FirstNonEmpty(detail.Cats, listItem.Cats),
            Description = FirstNonEmpty(detail.Description, listItem.Description),
            BannerMini = FirstNonEmpty(detail.BannerMini, listItem.BannerMini),
            Banner = FirstNonEmpty(detail.Banner, listItem.Banner),
            ContentRating = FirstNonEmpty(detail.ContentRating, listItem.ContentRating),
            TmdbId = JsonHelpers.Long(detail.TmdbId) > 0 ? detail.TmdbId : listItem.TmdbId,
            Released = FirstNonEmpty(detail.Released, listItem.Released),
            QualityTagNew = FirstNonEmpty(detail.QualityTagNew, listItem.QualityTagNew),
            Season = detail.Season.ValueKind != JsonValueKind.Undefined ? detail.Season : listItem.Season,
            MaxSeason = JsonHelpers.Int(detail.MaxSeason) > 0 ? detail.MaxSeason : listItem.MaxSeason,
            Episodes = detail.Episodes ?? listItem.Episodes
        };
    }

    private static List<int> ParseSeasons(JsonElement seasonElement, JsonElement maxSeasonElement)
    {
        var seasons = new List<int>();
        if (seasonElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in seasonElement.EnumerateArray())
            {
                var number = JsonHelpers.Int(element);
                if (number > 0 && !seasons.Contains(number))
                {
                    seasons.Add(number);
                }
            }
        }

        if (seasons.Count == 0)
        {
            var max = Math.Clamp(JsonHelpers.Int(maxSeasonElement), 1, 100);
            for (var i = 1; i <= max; i++)
            {
                seasons.Add(i);
            }
        }

        seasons.Sort();
        return seasons;
    }

    private static string BuildMovieNfo(MbpItem item, string title, int year)
    {
        var root = new XElement("movie", new XElement("title", title));

        AddIfNotEmpty(root, "plot", item.Description);
        if (year > 1800)
        {
            AddIfNotEmpty(root, "year", year.ToString(CultureInfo.InvariantCulture));
        }

        AddIfNotEmpty(root, "premiered", ParseDate(item.Released));
        var runtime = JsonHelpers.Int(item.Runtime);
        if (runtime > 0)
        {
            AddIfNotEmpty(root, "runtime", runtime.ToString(CultureInfo.InvariantCulture));
        }

        var rating = JsonHelpers.Double(item.ImdbRating);
        if (rating > 0)
        {
            AddIfNotEmpty(root, "rating", rating.ToString("0.0", CultureInfo.InvariantCulture));
        }

        AddIfNotEmpty(root, "mpaa", item.ContentRating);
        AddIfNotEmpty(root, "imdbid", FirstNonEmpty(item.ImdbId, item.Imdb));
        var tmdbId = JsonHelpers.Long(item.TmdbId);
        if (tmdbId > 0)
        {
            AddIfNotEmpty(root, "tmdbid", tmdbId.ToString(CultureInfo.InvariantCulture));
        }

        AddGenres(root, item.Cats);

        var poster = FirstNonEmpty(item.Poster, item.PosterMin, item.PosterOrg);
        if (poster.Length > 0)
        {
            root.Add(new XElement("thumb", new XAttribute("aspect", "poster"), poster));
        }

        var banner = FirstNonEmpty(item.Banner, item.BannerMini);
        if (banner.Length > 0)
        {
            root.Add(new XElement("fanart", new XElement("thumb", banner)));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root).ToString();
    }

    private static string BuildShowNfo(MbpItem item, string title, int year)
    {
        var root = new XElement("tvshow", new XElement("title", title));
        root.Add(new XElement("showtitle", title));

        AddIfNotEmpty(root, "plot", item.Description);
        if (year > 1800)
        {
            AddIfNotEmpty(root, "year", year.ToString(CultureInfo.InvariantCulture));
        }

        AddIfNotEmpty(root, "premiered", ParseDate(item.Released));
        var rating = JsonHelpers.Double(item.ImdbRating);
        if (rating > 0)
        {
            AddIfNotEmpty(root, "rating", rating.ToString("0.0", CultureInfo.InvariantCulture));
        }

        AddIfNotEmpty(root, "mpaa", item.ContentRating);
        AddIfNotEmpty(root, "imdbid", FirstNonEmpty(item.ImdbId, item.Imdb));
        var tmdbId = JsonHelpers.Long(item.TmdbId);
        if (tmdbId > 0)
        {
            AddIfNotEmpty(root, "tmdbid", tmdbId.ToString(CultureInfo.InvariantCulture));
        }

        AddGenres(root, item.Cats);

        var poster = FirstNonEmpty(item.Poster, item.PosterMin, item.PosterOrg);
        if (poster.Length > 0)
        {
            root.Add(new XElement("thumb", new XAttribute("aspect", "poster"), poster));
        }

        var banner = FirstNonEmpty(item.Banner, item.BannerMini);
        if (banner.Length > 0)
        {
            root.Add(new XElement("fanart", new XElement("thumb", banner)));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root).ToString();
    }

    private static string BuildEpisodeNfo(MbpEpisode episode, string episodeTitle, int season, int episodeNumber)
    {
        var root = new XElement("episodedetails", new XElement("title", episodeTitle));
        root.Add(new XElement("season", season.ToString(CultureInfo.InvariantCulture)));
        root.Add(new XElement("episode", episodeNumber.ToString(CultureInfo.InvariantCulture)));

        AddIfNotEmpty(root, "plot", episode.Description);
        AddIfNotEmpty(root, "imdbid", episode.ImdbId);
        var runtime = JsonHelpers.Int(episode.Runtime);
        if (runtime > 0)
        {
            AddIfNotEmpty(root, "runtime", runtime.ToString(CultureInfo.InvariantCulture));
        }

        AddIfNotEmpty(root, "thumb", episode.Thumbs);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root).ToString();
    }

    private static void AddIfNotEmpty(XElement parent, string name, string? value)
    {
        var text = CleanText(value);
        if (text.Length > 0)
        {
            parent.Add(new XElement(name, text));
        }
    }

    private static void AddGenres(XElement parent, string? cats)
    {
        if (string.IsNullOrWhiteSpace(cats))
        {
            return;
        }

        foreach (var genre in cats!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var text = CleanText(genre);
            if (text.Length > 0)
            {
                parent.Add(new XElement("genre", text));
            }
        }
    }

    private static string CleanText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value!.Length);
        foreach (var c in value)
        {
            if (XmlConvert.IsXmlChar(c) || c == '\t' || c == '\n' || c == '\r')
            {
                builder.Append(c);
            }
        }

        return builder.ToString().Trim();
    }

    private static string ParseDate(string? released)
    {
        if (string.IsNullOrWhiteSpace(released))
        {
            return string.Empty;
        }

        if (DateTime.TryParse(released, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || DateTime.TryParse(released, CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.None, out date))
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return string.Empty;
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value!.Trim();
            }
        }

        return string.Empty;
    }

    private static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            builder.Append(Array.IndexOf(invalid, c) >= 0 ? ' ' : c);
        }

        var cleaned = builder.ToString();
        while (cleaned.Contains("  ", StringComparison.Ordinal))
        {
            cleaned = cleaned.Replace("  ", " ", StringComparison.Ordinal);
        }

        cleaned = cleaned.Trim().TrimEnd('.');
        if (cleaned.Length == 0)
        {
            cleaned = "Untitled";
        }

        if (cleaned.Length > 120)
        {
            cleaned = cleaned[..120].Trim();
        }

        return cleaned;
    }

    private async Task DownloadImageAsync(string url, string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }

        try
        {
            using var response = await ImageHttp.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (bytes.Length < 100)
            {
                return;
            }

            var tempPath = path + ".tmp";
            await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, path, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "MovieBoxPro: could not download image {Url}", url);
        }
    }

    private static SyncManifest LoadManifest(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<SyncManifest>(File.ReadAllText(path)) ?? new SyncManifest();
            }
        }
        catch (Exception)
        {
            // A broken manifest only means stale folders are not pruned this time.
        }

        return new SyncManifest();
    }

    private static void SaveManifest(string path, SyncManifest manifest)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), Utf8NoBom);
    }

    private static HttpClient CreateImageHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        return client;
    }
}
