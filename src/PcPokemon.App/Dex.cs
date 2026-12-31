using System.Text.Json;
using PKHeX.Core;

namespace PcPokemon.App;

/// <param name="Text">Descripción de la Pokédex; de ese juego si existe en español.</param>
public sealed record DexInfo(string Genus, string Text);

/// <summary>Textos de la Pokédex en español, de PokeAPI. Cada especie se descarga una vez.</summary>
public static class Dex
{
    private static readonly string Folder = Directory.CreateDirectory(Path.Combine(Application.Context.FilesDir!.AbsolutePath, "dex")).FullName;

    public static async Task<DexInfo?> GetAsync(ushort species, GameVersion version)
    {
        var path = Path.Combine(Folder, $"{species}.json");
        if (!await Web.DownloadAsync($"https://pokeapi.co/api/v2/pokemon-species/{species}/", path))
            return null;
        return await Task.Run(() => Parse(path, version));
    }

    private static DexInfo? Parse(string path, GameVersion version)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            static bool Spanish(JsonElement z) => z.GetProperty("language").GetProperty("name").GetString() == "es";
            var genus = doc.RootElement.GetProperty("genera").EnumerateArray().Where(Spanish).Select(z => z.GetProperty("genus").GetString()).FirstOrDefault() ?? "";
            var texts = doc.RootElement.GetProperty("flavor_text_entries").EnumerateArray().Where(Spanish)
                .Select(z => (Game: z.GetProperty("version").GetProperty("name").GetString(), Text: z.GetProperty("flavor_text").GetString() ?? "")).ToList();
            var own = texts.FirstOrDefault(z => z.Game == GetName(version)).Text ?? texts.LastOrDefault().Text ?? "";
            return new(genus, string.Join(' ', own.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or IOException or InvalidOperationException)
        {
            File.Delete(path);
            return null;
        }
    }

    private static string GetName(GameVersion version) => version switch
    {
        GameVersion.RD or GameVersion.RBY => "red", GameVersion.BU or GameVersion.GN => "blue", GameVersion.YW => "yellow",
        GameVersion.GD or GameVersion.GS => "gold", GameVersion.SI => "silver", GameVersion.C => "crystal",
        GameVersion.R or GameVersion.RS => "ruby", GameVersion.S => "sapphire", GameVersion.E => "emerald", GameVersion.FR or GameVersion.FRLG => "firered", GameVersion.LG => "leafgreen",
        GameVersion.D or GameVersion.DP => "diamond", GameVersion.P => "pearl", GameVersion.Pt => "platinum", GameVersion.HG => "heartgold", GameVersion.SS => "soulsilver",
        GameVersion.B => "black", GameVersion.W => "white", GameVersion.B2 => "black-2", GameVersion.W2 => "white-2",
        GameVersion.X => "x", GameVersion.Y => "y", GameVersion.OR => "omega-ruby", GameVersion.AS => "alpha-sapphire",
        GameVersion.SN => "sun", GameVersion.MN => "moon", GameVersion.US => "ultra-sun", GameVersion.UM => "ultra-moon", GameVersion.GP => "lets-go-pikachu", GameVersion.GE => "lets-go-eevee",
        GameVersion.SW => "sword", GameVersion.SH => "shield", GameVersion.BD => "brilliant-diamond", GameVersion.SP => "shining-pearl", GameVersion.PLA => "legends-arceus",
        GameVersion.SL => "scarlet", GameVersion.VL => "violet", _ => "",
    };

    /// <summary>Altura en metros y peso en kilos; los juegos anteriores a Gen 5 no los traen en sus datos.</summary>
    public static (double Height, double Weight) GetSize(ushort species)
    {
        foreach (var table in new IPersonalTable[] { PersonalTable.USUM, PersonalTable.SV, PersonalTable.SWSH, PersonalTable.LA, PersonalTable.ZA })
        {
            if (table.IsSpeciesInGame(species) && table[species, 0] is { Height: > 0 } info)
                return (info.Height / 100d, info.Weight / 10d);
        }
        return default;
    }
}
