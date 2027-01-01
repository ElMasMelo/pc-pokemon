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
    /// <summary>La partida de un juego original no sirve en un hack; una dañada sí se puede reemplazar.</summary>
    public bool CanImport => Problem?.StartsWith("La ROM", StringComparison.Ordinal) != true;
    /// <summary>Una partida suelta, por ejemplo copiada del PC: el emulador no la lee porque no se llama como la ROM.</summary>
    public bool IsLoose => Save is not null && Info.Console is "Game Boy" or "Game Boy Color" or "Game Boy Advance" or "Nintendo DS"
        && (Rom is null || !Scanner.BaseName(Save!.Name).Equals(Scanner.BaseName(Rom.Name), StringComparison.OrdinalIgnoreCase));
    public bool IsUpdateOnly => Problem == Scanner.UpdateOnly;
    public GameInfoEntry Info => GameCatalog.Get(Version);
    /// <summary>Un hack se muestra con el nombre de su archivo, no con el del juego en que se basa.</summary>
    public string Title => Save is null && Problem is not null && !IsUpdateOnly ? Path.GetFileNameWithoutExtension(Rom!.Name) : Info.Title;
}

public static class Scanner
{
    public const string UpdateOnly = "Este archivo es solo la actualización: falta el juego base. Copia también el juego a la misma carpeta; en su nombre, el ID termina en 000 y no en 800.";

    public static IReadOnlyList<GameEntry> Library { get; private set; } = [];

    /// <summary>Resultado de examinar un archivo; se guarda para no releerlo si no cambió.</summary>
    private sealed record Seen(long Size, long Modified, GameVersion? Version, bool IsSave, string Trainer, string PlayTime, string? Problem, bool OtherGame);

    private sealed record Item(GameFile File, Seen Info)
    {
        public bool IsGame => Info.Version is not null;
    }

    /// <param name="Access">Permisos con los que se hizo la búsqueda: si cambian, hay sitios nuevos donde mirar.</param>
    private sealed record Index(string Access, List<Item> Items);

    private static readonly string IndexPath = Path.Combine(Application.Context.FilesDir!.AbsolutePath, "biblioteca-v4.json");
    private static readonly HashSet<string> SaveExtensions = new(StringComparer.OrdinalIgnoreCase) { ".sav", ".srm", ".dsv", ".fla", ".sra", ".flash", ".gci", ".raw", ".gcs" };
    private static readonly HashSet<string> SaveNames = new(StringComparer.OrdinalIgnoreCase) { "main", "savedata.bin", "pbrsavedata" };

    /// <summary>Ya se leyó la última biblioteca, aunque estuviera vacía.</summary>
    public static bool Ready { get; private set; }

    /// <summary>La última biblioteca encontrada, sin tocar el almacenamiento.</summary>
    public static void LoadLast()
    {
        if (Library.Count == 0 && LoadIndex() is { } index)
            Library = Match(index.Items);
        Ready = true;
    }

    /// <summary>La próxima búsqueda será completa: un juego sin partida puede estrenarla en una carpeta que no conocemos.</summary>
    public static void RequestFull() => Prefs.Set("scan-full", "1");

    /// <summary>
    /// Revisa las carpetas donde ya había juegos. Solo recorre todo el almacenamiento si falta alguno,
    /// si cambiaron los permisos o si se pide.
    /// </summary>
    /// <param name="searching">Se llama si hace falta la búsqueda completa.</param>
    public static void Scan(bool full, Action searching, CancellationToken token)
    {
        var access = $"{HasStorageAccess()};{string.Join(";", Trees.Select(z => z.ToString()).Order(StringComparer.Ordinal))}";
        var index = LoadIndex();
        List<Item>? items = null;
        if (!full && Prefs.Get("scan-full") is null && index is not null && index.Access == access)
            items = CheckKnown(index.Items, token);
        if (items is null && !token.IsCancellationRequested)
        {
            searching();
            items = Inspect(WalkAll(token), index?.Items ?? []);
            if (!token.IsCancellationRequested)
                Prefs.Set("scan-full", null);
        }
        if (items is null || token.IsCancellationRequested)
            return;
        Library = Match(items);
        if (index is null || index.Access != access || !index.Items.ToHashSet().SetEquals(items))
            File.WriteAllText(IndexPath, JsonSerializer.Serialize(new Index(access, items)));
    }

    private static IEnumerable<GameFile> WalkAll(CancellationToken token)
    {
        IEnumerable<GameFile> files = HasStorageAccess() ? FileWalker.WalkStorage(token) : [];
        foreach (var tree in Trees)
            files = files.Concat(FileWalker.WalkTree(tree, token));
        return files;
    }

    /// <summary>Carpetas conectadas. El archivo de la nube también tiene permiso guardado, pero no es una carpeta.</summary>
    private static IEnumerable<Android.Net.Uri> Trees => Application.Context.ContentResolver!.PersistedUriPermissions.Select(z => z.Uri!).Where(Android.Provider.DocumentsContract.IsTreeUri);

    /// <summary>Dónde leerá el emulador una partida nueva de este juego.</summary>
    /// <returns>null si aún no creó el archivo y no se sabe dónde lo hará.</returns>
    public static GameFile? FindTarget(GameEntry game, CancellationToken token = default)
    {
        if (game.Save is not null && !game.IsLoose)
            return game.Save;
        if (game.Rom is not { } rom)
            return null;
        bool IsTarget(GameFile file) => RomIdentifier.IsSavePath(file.Path, game.Version)
            || (SaveExtensions.Contains(Path.GetExtension(file.Name)) && BaseName(file.Name).Equals(BaseName(rom.Name), StringComparison.OrdinalIgnoreCase));
        if (FileWalker.ListSiblings(rom).Concat(WalkAll(token)).FirstOrDefault(IsTarget) is { } found)
            return found;
        var chosen = Launcher.GetChosen(game);
        if (chosen is not null && Launcher.GetRetroArchSave(game, chosen) is { } path)
            return new(path, Path.GetFileName(path), 0, 0, null);
        // melonDS la busca junto a la ROM; los demás usan carpetas que dependen de sus ajustes.
        return rom.Document is null && chosen?.Name.StartsWith("melon", StringComparison.Ordinal) == true
            ? new(Path.ChangeExtension(rom.Path, ".sav"), Path.ChangeExtension(rom.Name, ".sav"), 0, 0, null) : null;
    }

    /// <returns>null si falta algún juego y hay que buscar en todas partes.</returns>
    private static List<Item>? CheckKnown(List<Item> known, CancellationToken token)
    {
        var folders = known.Where(z => z.IsGame).DistinctBy(z => FolderOf(z.File)).ToList();
        if (folders.Count == 0)
            return null;
        var files = new List<GameFile>();
        foreach (var item in folders)
        {
            if (token.IsCancellationRequested)
                return null;
            files.AddRange(FileWalker.ListSiblings(item.File));
        }
        var found = files.Select(KeyOf).ToHashSet();
        if (known.Exists(z => z.IsGame && !found.Contains(KeyOf(z.File))))
            return null;
        var visited = folders.Select(z => FolderOf(z.File)).ToHashSet();
        return [.. Inspect(files, known), .. known.Where(z => !visited.Contains(FolderOf(z.File)))];
    }

    private static string KeyOf(GameFile file) => file.Document ?? file.Path;
    private static string FolderOf(GameFile file) => $"{(file.Document is null ? "" : Android.Net.Uri.Parse(file.Document)!.Authority)}{Path.GetDirectoryName(file.Path)}";

    /// <summary>Solo se abren los archivos nuevos o que cambiaron.</summary>
    private static List<Item> Inspect(IEnumerable<GameFile> files, List<Item> known)
    {
        var old = known.DistinctBy(z => KeyOf(z.File)).ToDictionary(z => KeyOf(z.File));
        var result = new List<Item>();
        foreach (var file in files)
        {
            var ext = Path.GetExtension(file.Name);
            bool isSave = (SaveExtensions.Contains(ext) || SaveNames.Contains(file.Name)) && SaveBytes.IsSizePlausible(file.Size);
            if (!isSave && !RomIdentifier.Extensions.Contains(ext))
                continue;
            var seen = old.TryGetValue(KeyOf(file), out var item) && item.Info.Size == file.Size && item.Info.Modified == file.Modified ? item.Info : isSave ? InspectSave(file) : InspectRom(file);
            result.Add(new(file, seen));
        }
        return result;
    }

    public static bool HasStorageAccess() => OperatingSystem.IsAndroidVersionAtLeast(30)
        ? Android.OS.Environment.IsExternalStorageManager
        : Application.Context.CheckSelfPermission(Android.Manifest.Permission.WriteExternalStorage) == Android.Content.PM.Permission.Granted;

    private static Index? LoadIndex()
    {
        try { return JsonSerializer.Deserialize<Index>(File.ReadAllText(IndexPath)); }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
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
            return none with { Version = version, Trainer = sav is SAV_STADIUM or SAV3RSBox ? "" : sav.OT, PlayTime = time, Problem = SaveBytes.IsIntact(sav) ? null : "La partida está dañada. Solo se puede ver." };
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
            return none with { Version = rom.Version, OtherGame = rom.Version is null, Problem = rom.UpdateOnly ? UpdateOnly : rom.Modified ? "La ROM está modificada: sus Pokémon pueden no coincidir con los originales. Solo se puede ver." : null };
        }
        catch (Exception) { return none; }
    }

    private static List<GameEntry> Match(List<Item> items)
    {
        var saves = items.Where(z => z.Info.IsSave && z.IsGame).Select(z => (z.File, z.Info)).ToList();
        var roms = items.Where(z => !z.Info.IsSave && (z.IsGame || z.Info.OtherGame)).Select(z => (z.File, z.Info)).ToList();
        // Un archivo suelto se abre en más emuladores que uno comprimido.
        roms = [.. roms.OrderBy(z => z.File.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ThenBy(z => z.Info.Problem == UpdateOnly)];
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
            if (info.Version is { } version && !usedRoms.Contains(file) && !result.Exists(z => info.Problem == UpdateOnly ? z.Version == version : info.Problem is null ? z.Problem is null && z.Version == version : z.Rom?.Name == file.Name))
                result.Add(new GameEntry(version, null, file, "", "", "", info.Problem));
        }
        var order = GameCatalog.Consoles.ToList();
        return [.. result.OrderBy(z => z.Save is null).ThenBy(z => order.IndexOf(z.Info.Console)).ThenBy(z => z.Info.Title, StringComparer.CurrentCulture)];
    }

    /// <summary>"Juego.gba.sav" y "Juego.sav" pertenecen a "Juego.gba".</summary>
    internal static string BaseName(string name)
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
