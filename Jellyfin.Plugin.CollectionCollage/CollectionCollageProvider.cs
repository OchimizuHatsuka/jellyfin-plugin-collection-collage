using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CollectionCollage.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CollectionCollage;

/// <summary>
/// Generates a primary image for box sets by composing member item posters.
/// </summary>
public class CollectionCollageProvider : ICustomMetadataProvider<BoxSet>, IPreRefreshProvider, IForcedProvider, IHasItemChangeMonitor, IHasOrder
{
    private readonly IApplicationPaths _applicationPaths;
    private readonly IImageProcessor _imageProcessor;
    private readonly IProviderManager _providerManager;
    private readonly ILogger<CollectionCollageProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="CollectionCollageProvider"/> class.
    /// </summary>
    /// <param name="applicationPaths">Application paths.</param>
    /// <param name="imageProcessor">Image processor.</param>
    /// <param name="providerManager">Provider manager.</param>
    /// <param name="logger">Logger.</param>
    public CollectionCollageProvider(
        IApplicationPaths applicationPaths,
        IImageProcessor imageProcessor,
        IProviderManager providerManager,
        ILogger<CollectionCollageProvider> logger)
    {
        _applicationPaths = applicationPaths;
        _imageProcessor = imageProcessor;
        _providerManager = providerManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Collection Collage";

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public async Task<ItemUpdateType> FetchAsync(BoxSet item, MetadataRefreshOptions options, CancellationToken cancellationToken)
    {
        var configuration = GetConfiguration();
        if (!configuration.Enabled)
        {
            return ItemUpdateType.None;
        }

        if (HasPrimaryImage(item) && !configuration.ReplaceExistingPrimaryImage)
        {
            return ItemUpdateType.None;
        }

        if (!_imageProcessor.SupportsImageCollageCreation)
        {
            _logger.LogWarning("Image collage creation is not supported by the configured image encoder.");
            return ItemUpdateType.None;
        }

        var inputPaths = GetInputPaths(item, configuration);
        if (inputPaths.Count < GetMinimumImageCount(configuration))
        {
            return ItemUpdateType.None;
        }

        var outputPath = Path.Combine(
            _applicationPaths.TempDirectory,
            Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture) + ".png");

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        try
        {
            _imageProcessor.CreateImageCollage(
                new ImageCollageOptions
                {
                    Height = GetHeight(configuration),
                    Width = GetWidth(configuration),
                    OutputPath = outputPath,
                    InputPaths = inputPaths
                },
                item.Name);

            if (!File.Exists(outputPath))
            {
                return ItemUpdateType.None;
            }

            await _providerManager.SaveImage(
                item,
                outputPath,
                "image/png",
                ImageType.Primary,
                null,
                false,
                cancellationToken).ConfigureAwait(false);

            SaveInputSignature(item, inputPaths, configuration);

            return ItemUpdateType.ImageUpdate;
        }
        finally
        {
            TryDelete(outputPath);
        }
    }

    /// <inheritdoc />
    public bool HasChanged(BaseItem item, IDirectoryService directoryService)
    {
        if (item is not BoxSet boxSet)
        {
            return false;
        }

        var configuration = GetConfiguration();
        if (!configuration.Enabled)
        {
            return false;
        }

        var inputPaths = GetInputPaths(boxSet, configuration);
        if (inputPaths.Count < GetMinimumImageCount(configuration))
        {
            return false;
        }

        var primaryImage = boxSet.GetImageInfo(ImageType.Primary, 0);
        if (primaryImage is null)
        {
            return true;
        }

        if (!configuration.ReplaceExistingPrimaryImage)
        {
            return false;
        }

        if (!primaryImage.IsLocalFile || string.IsNullOrWhiteSpace(primaryImage.Path) || !File.Exists(primaryImage.Path))
        {
            return true;
        }

        var savedSignature = ReadInputSignature(boxSet);
        var currentSignature = GetInputSignature(inputPaths, configuration);

        // Plugins upgraded from a version without signatures regenerate once. This
        // also fixes collections whose old collage predates newly added members.
        return !string.Equals(savedSignature, currentSignature, StringComparison.Ordinal);
    }

    private static bool HasPrimaryImage(BaseItem item)
    {
        return item.GetImageInfo(ImageType.Primary, 0) is not null;
    }

    private static int GetMinimumImageCount(PluginConfiguration configuration)
    {
        return Math.Clamp(configuration.MinimumImageCount, 1, 32);
    }

    private static int GetMaximumImageCount(PluginConfiguration configuration)
    {
        return Math.Clamp(configuration.MaximumImageCount, GetMinimumImageCount(configuration), 32);
    }

    private static int GetWidth(PluginConfiguration configuration)
    {
        return Math.Clamp(configuration.Width, 100, 3000);
    }

    private static int GetHeight(PluginConfiguration configuration)
    {
        return Math.Clamp(configuration.Height, 100, 3000);
    }

    private static PluginConfiguration GetConfiguration()
    {
        return Plugin.Instance?.Configuration ?? new PluginConfiguration();
    }

    private static IReadOnlyList<string> GetInputPaths(BoxSet boxSet, PluginConfiguration configuration)
    {
        return boxSet.Children
            .Concat(boxSet.GetLinkedChildren())
            .Select(GetPreferredImageOwner)
            .Where(item => item is not null)
            .Select(item => GetLocalPrimaryImagePath(item!))
            .OfType<string>()
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(GetMaximumImageCount(configuration))
            .ToArray();
    }

    private static BaseItem? GetPreferredImageOwner(BaseItem item)
    {
        if (item is Episode episode && episode.Series is not null && episode.Series.HasImage(ImageType.Primary))
        {
            return episode.Series;
        }

        if (item is Season season && season.Series is not null && season.Series.HasImage(ImageType.Primary))
        {
            return season.Series;
        }

        if (item.HasImage(ImageType.Primary))
        {
            return item;
        }

        var parent = item.GetOwner() ?? item.GetParent();
        if (parent is MusicAlbum && parent.HasImage(ImageType.Primary))
        {
            return parent;
        }

        return null;
    }

    private static string? GetLocalPrimaryImagePath(BaseItem item)
    {
        var image = item.GetImageInfo(ImageType.Primary, 0);
        if (image is null || !image.IsLocalFile || string.IsNullOrWhiteSpace(image.Path))
        {
            return null;
        }

        return File.Exists(image.Path) ? image.Path : null;
    }

    private static string GetInputSignature(
        IReadOnlyList<string> inputPaths,
        PluginConfiguration configuration)
    {
        var value = new StringBuilder()
            .Append(GetWidth(configuration))
            .Append('x')
            .Append(GetHeight(configuration))
            .Append('|')
            .Append(GetMaximumImageCount(configuration));

        foreach (var path in inputPaths)
        {
            var file = new FileInfo(path);
            value.Append('\n')
                .Append(Path.GetFullPath(path))
                .Append('|')
                .Append(file.Length)
                .Append('|')
                .Append(file.LastWriteTimeUtc.Ticks);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToString())));
    }

    private static string GetSignaturePath(BoxSet boxSet)
    {
        var dataFolder = Plugin.Instance?.DataFolderPath
            ?? throw new InvalidOperationException("The plugin data folder is not available.");

        return Path.Combine(dataFolder, "collage-signatures", boxSet.Id.ToString("N", CultureInfo.InvariantCulture) + ".txt");
    }

    private static string? ReadInputSignature(BoxSet boxSet)
    {
        try
        {
            var path = GetSignaturePath(boxSet);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void SaveInputSignature(
        BoxSet boxSet,
        IReadOnlyList<string> inputPaths,
        PluginConfiguration configuration)
    {
        try
        {
            var path = GetSignaturePath(boxSet);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, GetInputSignature(inputPaths, configuration));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
