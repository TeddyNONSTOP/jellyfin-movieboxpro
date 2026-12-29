using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MovieBoxPro.Sync;

/// <summary>
/// Runs MovieBoxPro library syncs and keeps track of the current sync state.
/// </summary>
public sealed class MovieBoxProSyncService
{
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<MovieBoxProSyncService> _logger;
    private int _running;
    private double _progress;
    private string _message = string.Empty;

    /// <summary>
    /// Initializes a new instance of the <see cref="MovieBoxProSyncService"/> class.
    /// </summary>
    /// <param name="libraryManager">The Jellyfin library manager.</param>
    /// <param name="logger">The logger.</param>
    public MovieBoxProSyncService(ILibraryManager libraryManager, ILogger<MovieBoxProSyncService> logger)
    {
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets a value indicating whether a sync is running.
    /// </summary>
    public bool IsRunning => Volatile.Read(ref _running) == 1;

    /// <summary>
    /// Gets the progress (0-100) of the running sync.
    /// </summary>
    public double Progress => Volatile.Read(ref _progress);

    /// <summary>
    /// Gets the status message of the running or last sync.
    /// </summary>
    public string Message => Volatile.Read(ref _message);

    /// <summary>
    /// Starts a sync in the background when none is running.
    /// </summary>
    /// <param name="message">A message that explains why the sync did not start.</param>
    /// <returns>True when the sync started.</returns>
    public bool TryStart(out string message)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            message = "A sync is already running.";
            return false;
        }

        message = string.Empty;
        _progress = 0;
        _message = "Starting sync...";

        _ = Task.Run(async () =>
        {
            try
            {
                await RunCoreAsync(null, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
            }
        });

        return true;
    }

    /// <summary>
    /// Runs a sync and waits for it to finish. Used by the scheduled task.
    /// </summary>
    /// <param name="progress">Progress reporter (0-100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The sync result, or null when the sync failed or was skipped.</returns>
    public async Task<SyncResult?> RunAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            _message = "A sync is already running.";
            return null;
        }

        try
        {
            return await RunCoreAsync(progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private async Task<SyncResult?> RunCoreAsync(IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance;
        if (plugin is null)
        {
            return null;
        }

        Plugin.EnsureDefaults();
        var config = plugin.Configuration;
        _message = "Syncing MovieBoxPro library...";

        try
        {
            var relay = new Progress<double>(value =>
            {
                _progress = value;
                progress?.Report(value);
            });

            var syncer = new LibrarySyncer(_libraryManager, _logger, config);
            var result = await syncer.SyncAsync(relay, cancellationToken).ConfigureAwait(false);
            result.Episodes = syncer.LastEpisodeCount;
            result.Message = result.RateLimited
                ? $"MovieBoxPro is limiting requests. Synced {result.Movies} movies and {result.Shows} TV shows ({result.Episodes} episodes) before the stop. Wait a few minutes, then sync again."
                : $"Synced {result.Movies} movies and {result.Shows} TV shows ({result.Episodes} episodes).";

            config.LastSyncUtc = DateTime.UtcNow;
            config.LastSyncMessage = result.Message;
            plugin.UpdateConfiguration(config);

            _message = result.Message;
            _progress = 100;
            return result;
        }
        catch (OperationCanceledException)
        {
            _message = "Sync cancelled.";
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MovieBoxPro sync failed");
            _message = "Sync failed: " + ex.Message;
            config.LastSyncMessage = _message;
            try
            {
                plugin.UpdateConfiguration(config);
            }
            catch (Exception)
            {
                // Ignore configuration save errors here; the original error is already reported.
            }

            return null;
        }
    }
}
