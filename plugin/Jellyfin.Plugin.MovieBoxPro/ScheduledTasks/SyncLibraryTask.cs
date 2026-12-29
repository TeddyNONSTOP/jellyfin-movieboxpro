using Jellyfin.Plugin.MovieBoxPro.Sync;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.MovieBoxPro.ScheduledTasks;

/// <summary>
/// Scheduled task that refreshes the MovieBoxPro library files.
/// </summary>
public sealed class SyncLibraryTask : IScheduledTask
{
    private readonly MovieBoxProSyncService _sync;

    /// <summary>
    /// Initializes a new instance of the <see cref="SyncLibraryTask"/> class.
    /// </summary>
    /// <param name="sync">The sync service.</param>
    public SyncLibraryTask(MovieBoxProSyncService sync)
    {
        _sync = sync;
    }

    /// <inheritdoc />
    public string Name => "Sync MovieBoxPro library";

    /// <inheritdoc />
    public string Key => "MovieBoxProSyncLibrary";

    /// <inheritdoc />
    public string Description => "Refreshes the MovieBoxPro movies and TV shows in the plugin library folder.";

    /// <inheritdoc />
    public string Category => "MovieBoxPro";

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return
        [
            new TaskTriggerInfo
            {
                Type = TaskTriggerInfoType.IntervalTrigger,
                IntervalTicks = TimeSpan.FromHours(6).Ticks
            }
        ];
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null || string.IsNullOrWhiteSpace(config.UidV2))
        {
            progress.Report(100);
            return;
        }

        await _sync.RunAsync(progress, cancellationToken).ConfigureAwait(false);
    }
}
