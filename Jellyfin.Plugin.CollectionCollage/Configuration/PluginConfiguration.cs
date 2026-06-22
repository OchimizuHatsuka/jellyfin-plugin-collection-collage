using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.CollectionCollage.Configuration;

/// <summary>
/// Plugin settings.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether collage generation is enabled.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether existing collection primary images should be replaced.
    /// </summary>
    public bool ReplaceExistingPrimaryImage { get; set; }

    /// <summary>
    /// Gets or sets the minimum number of member posters required before a collage is generated.
    /// </summary>
    public int MinimumImageCount { get; set; } = 2;

    /// <summary>
    /// Gets or sets the maximum number of member posters used in a collage.
    /// </summary>
    public int MaximumImageCount { get; set; } = 8;

    /// <summary>
    /// Gets or sets the generated poster width.
    /// </summary>
    public int Width { get; set; } = 400;

    /// <summary>
    /// Gets or sets the generated poster height.
    /// </summary>
    public int Height { get; set; } = 600;
}