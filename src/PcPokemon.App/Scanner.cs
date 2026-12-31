using System.Text.Json;
using Android.Content;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.App;

/// <param name="Save">Partida; null si el juego nunca se ha guardado.</param>
/// <param name="Rom">Juego que se abre al pulsar Jugar; null si no se encontró.</param>
/// <param name="Problem">Motivo por el que solo se puede ver, o null.</param>
public sealed record GameEntry(GameVersion Version, GameFile? Save, GameFile? Rom, string Trainer, string PlayTime, string Emulator, string? Problem)
{
    public GameInfoEntry Info => GameCatalog.Get(Version);
    /// <summary>Un hack se muestra con el nombre de su archivo, no con el del juego en que se basa.</summary>
    public string Title => Save is null && Problem is not null ? Path.GetFileNameWithoutExtension(Rom!.Name) : Info.Title;
}

public static class Scanner
{
    public static IReadOnlyList<GameEntry> Library { get; private set; } = [];

    /// <summary>Resultado de examinar un archivo; se guarda para no releerlo si no cambió.</summary>
    private sealed record Seen(long Size, long Modified, GameVersion? Version, bool IsSave, string Trainer, string PlayTime, string? Problem, bool OtherGame);

    private static readonly string CachePath = Path.Combine(Application.Context.CacheDir!.AbsolutePath, "scan-v1.json");
    private static readonly HashSet<string> SaveExtensions = new(StringComparer.OrdinalIgnoreCase) { ".sav", ".srm", ".dsv", ".fla", ".sra", ".flash", ".gci", ".raw", ".gcs" };
    private static readonly HashSet<string> SaveNames = new(StringComparer.OrdinalIgnoreCase) { "main", "savedata.bin", "pbrsavedata" };

    public static void Scan(CancellationToken token)
    {
        var old = LoadCache();
        var now = new Dictionary<string, Seen>();
        var saves = new List<(GameFile File, Seen Info)>();
        var roms = new List<(GameFile File, Seen Info)>();

        IEnumerable<GameFile> files = HasStorageAccess() ? FileWalker.WalkStorage(token) : [];
        foreach (var permission in Application.Context.ContentResolver!.PersistedUriPermissions)
            files = files.Concat(FileWalker.WalkTree(permission.Uri!, token));

        foreach (var file in files)
        {
            var ext = Path.GetExtension(file.Name);
            bool isSave = (SaveExtensions.Contains(ext) || SaveNames.Contains(file.Name)) && SaveBytes.IsSizePlausible(file.Size);
            if (!isSave && !RomIdentifier.Extensions.Contains(ext))
                continue;
            var key = file.Document ?? file.Path;
            if (!old.TryGetValue(key, out var seen) || seen.Size != file.Size || seen.Modified != file.Modified)
                seen = isSave ? InspectSave(file) : InspectRom(file);
            now[key] = seen;
            if (seen.IsSave && seen.Version is not null)
                saves.Add((file, seen));
            else if (!seen.IsSave && (seen.Version is not null || seen.OtherGame))
                roms.Add((file, seen));
        }
        if (token.IsCancellationRequested)
            return;

        Library = Match(saves, roms);
        File.WriteAllText(CachePath, JsonSerializer.Serialize(now));
    }

    public static bool HasStorageAccess() => OperatingSystem.IsAndroidVersionAtLeast(30)
        ? Android.OS.Environment.IsExternalStorageManager
        : Application.Context.CheckSelfPermission(Android.Manifest.Permission.WriteExternalStorage) == Android.Content.PM.Permission.Granted;

    private static Dictionary<string, Seen> LoadCache()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, Seen>>(File.ReadAllText(CachePath)) ?? []; }
        catch (Exception ex) when (ex is IOException or JsonException) { return []; }
    }

    private static Seen InspectSave(GameFile file)
    {
        var none = new Seen(file.Size, file.Modified, null, true, "", "", null, false);
        try
        {
            if (SaveBytes.Load(file.Read(), file.Path)?.Save is not { } sav || GameCatalog.Get(sav).Console == "Otros")
                return none;
            var version = GameCatalog.Get(sav).Version;
            var time = sav is SAV_STADIUM or SAV1StadiumJ or SAV3RSBox ? "" : $"{sav.PlayedHours}:{sav.PlayedMinutes:00}";
            return none with { Version = version, Trainer = sav is SAV_STADIUM or SAV3RSBox ? "" : sav.OT, PlayTime = time, Problem = sav.ChecksumsValid ? null : "La partida está dañada. Solo se puede ver." };
        }
        catch (Exception) { return none; } // archivo ilegible o de otro juego con el mismo tamaño
    }

    private static Seen InspectRom(GameFile file)
    {
        var none = new Seen(file.Size, file.Modified, null, false, "", "", null, false);
        try
        {
            if (RomIdentifier.Identify(file.Name, file.Size, file.OpenRead) is not { } rom)
                return none;
            return none with { Version = rom.Version, OtherGame = rom.Version is null, Problem = rom.Modified ? "La ROM está modificada: sus Pokémon pueden no coincidir con los originales. Solo se puede ver." : null };
        }
        catch (Exception) { return none; }
    }

    private static List<GameEntry> Match(List<(GameFile File, Seen Info)> saves, List<(GameFile File, Seen Info)> roms)
    {
        // Un archivo suelto se abre en más emuladores que uno comprimido.
        roms = [.. roms.OrderBy(z => z.File.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))];
        var byName = roms.ToLookup(z => BaseName(z.File.Name), StringComparer.OrdinalIgnoreCase);
        var usedRoms = new HashSet<GameFile>();
        var result = new List<GameEntry>();
        foreach (var (file, info) in saves)
        {
            var version = info.Version!.Value;
            var rom = byName[BaseName(file.Name)].OrderByDescending(z => Path.GetDirectoryName(z.File.Path) == Path.GetDirectoryName(file.Path)).FirstOrDefault();
            if (rom.File is not null && rom.Info.OtherGame)
                continue; // la ROM con ese nombre no es de Pokémon
            if (rom.File is null) // 3DS, Switch y GameCube no nombran la partida como la ROM
                rom = roms.FirstOrDefault(z => z.Info.Problem is null && z.Info.Version is { } v && (v == version || version.Contains(v)));
            if (rom.File is not null)
            {
                usedRoms.Add(rom.File);
                // GB, RS y RF/VH guardan igual en ambas ediciones: la ROM dice cuál es.
                if (rom.Info.Version is { } exact && (version == exact || version.Contains(exact)))
                    version = exact;
            }
            result.Add(new GameEntry(version, file, rom.File, info.Trainer, info.PlayTime, GetEmulator(file.Path), info.Problem ?? rom.Info?.Problem));
        }
        foreach (var (file, info) in roms)
        {
            if (info.Version is { } version && !usedRoms.Contains(file) && !result.Exists(z => info.Problem is null ? z.Problem is null && z.Version == version : z.Rom?.Name == file.Name))
                result.Add(new GameEntry(version, null, file, "", "", "", info.Problem));
        }
        var order = GameCatalog.Consoles.ToList();
        return [.. result.OrderBy(z => z.Save is null).ThenBy(z => order.IndexOf(z.Info.Console)).ThenBy(z => z.Info.Title, StringComparer.CurrentCulture)];
    }

    /// <summary>"Juego.gba.sav" y "Juego.sav" pertenecen a "Juego.gba".</summary>
    private static string BaseName(string name)
    {
        name = Path.GetFileNameWithoutExtension(name);
        return RomIdentifier.Extensions.Contains(Path.GetExtension(name)) ? Path.GetFileNameWithoutExtension(name) : name;
    }

    private static readonly (string Key, string Name)[] Emulators =
    [
        ("lemuroid", "Lemuroid"), ("retroarch", "RetroArch"), ("pizzaboy", "Pizza Boy"), ("pizza boy", "Pizza Boy"), ("myoldboy", "My OldBoy!"), ("myboy", "My Boy!"),
        ("melonds", "melonDS"), ("drastic", "DraStic"), ("azahar", "Azahar"), ("lime3ds", "Lime3DS"), ("citra", "Citra"), ("dolphin", "Dolphin"),
        ("eden", "Eden"), ("citron", "Citron"), ("sudachi", "Sudachi"), ("suyu", "Suyu"), ("yuzu", "yuzu"), ("mupen64", "Mupen64Plus"), ("m64plus", "Mupen64Plus"),
    ];

    private static string GetEmulator(string path)
    {
        foreach (var (key, name) in Emulators)
        {
            if (path.Contains(key, StringComparison.OrdinalIgnoreCase))
                return name;
        }
        return path.Contains("/sdmc/Nintendo 3DS/", StringComparison.OrdinalIgnoreCase) ? "Emulador de 3DS" : $"Carpeta {Path.GetFileName(Path.GetDirectoryName(path))}";
    }
}
