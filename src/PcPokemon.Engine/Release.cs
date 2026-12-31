using System.Text.Json;

namespace PcPokemon.Engine;

/// <summary>Última versión publicada en GitHub.</summary>
public sealed record Release(Version Version, string Notes, string ApkUrl, long Size)
{
    /// <returns>null si la publicación no trae una APK o no es más nueva.</returns>
    public static Release? FindNewer(string json, string installed)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!Version.TryParse(root.GetProperty("tag_name").GetString()!.TrimStart('v'), out var latest) || latest <= Version.Parse(installed))
            return null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString()!.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                return new(latest, root.GetProperty("body").GetString() ?? "", asset.GetProperty("browser_download_url").GetString()!, asset.GetProperty("size").GetInt64());
        }
        return null;
    }
}
