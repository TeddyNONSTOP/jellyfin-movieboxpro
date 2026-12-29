using System.Globalization;
using System.Security.Cryptography;
using Jellyfin.Plugin.MovieBoxPro.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.MovieBoxPro;

/// <summary>
/// The MovieBoxPro plugin: syncs MovieBoxPro movies and TV shows into Jellyfin libraries.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// The fixed plugin id. It must match meta.json.
    /// </summary>
    public const string PluginGuid = "d4f0a2c1-8e5b-4c2d-9a77-1b3c6e5d9f10";

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Instance of the <see cref="IApplicationPaths"/> interface.</param>
    /// <param name="xmlSerializer">Instance of the <see cref="IXmlSerializer"/> interface.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>
    /// Gets the current plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "MovieBoxPro";

    /// <inheritdoc />
    public override string Description => "Syncs MovieBoxPro movies and TV shows into Jellyfin libraries so every Jellyfin player can play them.";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse(PluginGuid);

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.configPage.html", GetType().Namespace)
            }
        ];
    }

    /// <summary>
    /// Fills in generated defaults (device id, stream key, library folder) when they are missing.
    /// </summary>
    public static void EnsureDefaults()
    {
        var plugin = Instance;
        if (plugin is null)
        {
            return;
        }

        var config = plugin.Configuration;
        var changed = false;

        if (string.IsNullOrWhiteSpace(config.OpenUdid))
        {
            config.OpenUdid = Guid.NewGuid().ToString("N");
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(config.StreamKey))
        {
            config.StreamKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(config.LibraryPath))
        {
            config.LibraryPath = Path.Combine(plugin.ApplicationPaths.DataPath, "movieboxpro");
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(config.ServerGroup))
        {
            config.ServerGroup = "0";
            changed = true;
        }

        if (changed)
        {
            plugin.UpdateConfiguration(config);
        }
    }
}
