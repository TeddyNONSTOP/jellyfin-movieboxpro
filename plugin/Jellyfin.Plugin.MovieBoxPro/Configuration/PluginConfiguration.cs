using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.MovieBoxPro.Configuration;

/// <summary>
/// Plugin configuration.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets the MovieBoxPro session token (uid_v2).</summary>
    public string UidV2 { get; set; } = string.Empty;

    /// <summary>Gets or sets the MovieBoxPro numeric user id.</summary>
    public string Uid { get; set; } = string.Empty;

    /// <summary>Gets or sets the MovieBoxPro user name.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Gets or sets the device id sent to MovieBoxPro as open_udid. Keep it stable per account.</summary>
    public string OpenUdid { get; set; } = string.Empty;

    /// <summary>Gets or sets the MovieBoxPro server group id.</summary>
    public string ServerGroup { get; set; } = "0";

    /// <summary>Gets or sets the secret key that protects the stream redirect endpoint.</summary>
    public string StreamKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the Jellyfin server address that players use. It is written into .strm files.</summary>
    public string ServerBaseUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the folder where the plugin writes Movies and Shows sub folders.</summary>
    public string LibraryPath { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether movies are synced.</summary>
    public bool SyncMovies { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether TV shows are synced.</summary>
    public bool SyncShows { get; set; } = true;

    /// <summary>Gets or sets the number of list pages (24 titles each) to sync per content type.</summary>
    public int PagesPerList { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether full details are fetched for every title.</summary>
    public bool FetchDetails { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Jellyfin runs a library scan after sync.</summary>
    public bool RefreshLibrary { get; set; } = true;

    /// <summary>Gets or sets the time of the last successful sync (UTC).</summary>
    public DateTime? LastSyncUtc { get; set; }

    /// <summary>Gets or sets the result message of the last sync.</summary>
    public string LastSyncMessage { get; set; } = string.Empty;
}
