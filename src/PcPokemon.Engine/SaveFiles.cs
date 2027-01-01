using System.Buffers.Binary;
using System.IO.Compression;
using PKHeX.Core;

namespace PcPokemon.Engine;

/// <param name="Name">Nombre del archivo en la lista; su extensión es la que entiende un emulador de PC.</param>
/// <param name="Date">Última vez que se jugó.</param>
public sealed record StoredSave(string Name, DateTime Date, GameVersion Version, string Trainer, string PlayTime, byte[] Data)
{
    /// <summary>Huella del contenido: la misma partida en el teléfono y en la nube es una sola.</summary>
    public string Id { get; } = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Data));
}

/// <summary>
/// Cada emulador envuelve la misma partida a su manera: DeSmuME y los de GBA añaden datos al final, RetroArch junta toda la
/// memoria de N64… Aquí se guarda siempre la partida sola, que es lo que abren los emuladores de PC.
/// </summary>
public static class SaveFiles
{
    private static readonly ISaveHandler[] Wrappers = [new SaveHandlerDeSmuME(), new SaveHandlerARDS(), new SaveHandlerNSO(), new SaveHandlerFooterRTC()];
    private const int HalfGba = 0x10000, FullGba = 0x20000, MaxSize = 0x1000000;

    /// <returns>null si no es una partida de Pokémon compatible o está dañada.</returns>
    public static StoredSave? Read(byte[] data, string name, DateTime date)
    {
        if (data.Length is 0 or > MaxSize || !SaveBytes.IsSizePlausible(data.Length))
            return null;
        try { return Describe(data, name, date); }
        catch (Exception) { return null; } // PKHeX no siempre avisa bien de un archivo a medio crear o de otro juego
    }

    private static StoredSave? Describe(byte[] data, string name, DateTime date)
    {
        if (SaveBytes.Load(data, name)?.Save is not { } sav || !SaveBytes.IsIntact(sav))
            return null;
        var game = GameCatalog.Get(sav);
        if (game.Console == "Otros")
            return null;
        bool n64 = game.Console == "Nintendo 64";
        var plain = Unwrap(data, n64);
        string trainer = n64 || sav is SAV3RSBox ? "" : sav.OT, time = n64 || sav is SAV3RSBox ? "" : $"{sav.PlayedHours}:{sav.PlayedMinutes:00}";
        var ext = game.Console switch
        {
            "GameCube" => plain.Length % 0x2000 == 0x40 ? ".gci" : Path.GetExtension(name),
            "Nintendo 64" => plain.Length == RetroArchN64Srm.SramSize ? ".sra" : ".fla",
            "Nintendo 3DS" or "Wii" => "",
            "Switch" => sav is SAV8BS ? ".bin" : "",
            _ => ".sav",
        };
        var label = $"{game.Title}{(trainer.Length == 0 ? "" : $" - {trainer} {time.Replace(':', 'h')}")} - {date:yyyy-MM-dd HH.mm}{ext}";
        return new(Clean(label), date, game.Version, trainer, time, plain);
    }

    /// <summary>Nombre con el que la busca un emulador de PC.</summary>
    /// <param name="rom">ROM del juego, si se conoce: los de portátiles buscan la partida con su mismo nombre.</param>
    public static string GetPcName(StoredSave save, string? rom) => GameCatalog.Get(save.Version).Console switch
    {
        "Nintendo 3DS" => "main",
        "Switch" => save.Name.EndsWith(".bin", StringComparison.Ordinal) ? "SaveData.bin" : "main",
        "Wii" => "PbrSaveData",
        "GameCube" => save.Name,
        _ => rom is null ? save.Name : Path.GetFileNameWithoutExtension(rom) + Path.GetExtension(save.Name),
    };

    /// <summary>GB, Rubí/Zafiro y Diamante/Perla guardan igual en sus dos ediciones.</summary>
    public static bool Matches(GameVersion save, GameVersion game) => save == game || save.Contains(game) || game.Contains(save);

    /// <summary>Le da la forma del archivo que ya usa el emulador.</summary>
    /// <param name="old">Lo que hay ahora en el destino; vacío si no existe.</param>
    /// <exception cref="InvalidDataException">No encaja en ese juego o emulador.</exception>
    public static byte[] Fit(StoredSave save, byte[] old, string target)
    {
        byte[] result = save.Data;
        if (old.Length == RetroArchN64Srm.Size)
        {
            result = (byte[])old.Clone();
            save.Data.CopyTo(result, save.Data.Length == RetroArchN64Srm.SramSize ? RetroArchN64Srm.SramOffset : RetroArchN64Srm.FlashOffset);
        }
        else if (target.EndsWith(".gci", StringComparison.OrdinalIgnoreCase))
        {
            if (save.Data.Length % 0x2000 != 0x40)
                throw new InvalidDataException("le falta la cabecera .gci. En el Dolphin del PC, expórtala desde el administrador de tarjetas de memoria.");
            if (old.Length >= 4 && !old.AsSpan(0, 4).SequenceEqual(save.Data.AsSpan(0, 4)))
                throw new InvalidDataException("es de otra región, y el juego no la vería.");
        }
        else if (GameCatalog.Get(save.Version).Console is not ("GameCube" or "Nintendo 64"))
        {
            result = [.. save.Data, .. GetFooter(old, target)];
        }
        if (Read(result, target, save.Date) is not { } check || check.Version != save.Version || !check.Data.AsSpan().SequenceEqual(save.Data))
            throw new InvalidDataException("no pasó la comprobación al convertirla.");
        return result;
    }

    private static byte[] Unwrap(byte[] data, bool n64)
    {
        if (n64)
        {
            if (data.Length != RetroArchN64Srm.Size)
                return data;
            var flash = data.AsSpan(RetroArchN64Srm.FlashOffset, RetroArchN64Srm.FlashSize);
            return SaveUtil.TryGetSaveFile(flash.ToArray(), out _) ? flash.ToArray() : data.AsSpan(RetroArchN64Srm.SramOffset, RetroArchN64Srm.SramSize).ToArray();
        }
        foreach (var wrapper in Wrappers)
        {
            if (wrapper.IsRecognized(data.Length) && wrapper.TrySplit((byte[])data.Clone()) is { } split)
                return split.Data.ToArray();
        }
        if (data.Length != HalfGba || SaveBytes.Load(data, "")?.Save is not SAV3)
            return data;
        var full = new byte[FullGba]; // algunos emuladores solo escriben la mitad usada del chip
        full.AsSpan(HalfGba).Fill(0xFF);
        data.CopyTo(full, 0);
        return full;
    }

    /// <summary>Lo que el emulador añade al final (reloj, datos de DeSmuME) se conserva: es suyo, no de la partida.</summary>
    private static byte[] GetFooter(byte[] old, string target)
    {
        foreach (var wrapper in Wrappers)
        {
            if (wrapper is SaveHandlerDeSmuME or SaveHandlerFooterRTC && wrapper.IsRecognized(old.Length) && wrapper.TrySplit((byte[])old.Clone()) is { } split)
                return split.Footer.ToArray();
        }
        return old.Length == 0 && target.EndsWith(".dsv", StringComparison.OrdinalIgnoreCase) ? CreateDsvFooter() : [];
    }

    /// <summary>Formato de desmume/src/mc.cpp para una memoria flash de 512 KB.</summary>
    private static byte[] CreateDsvFooter()
    {
        const int size = 0x80000;
        var numbers = new byte[24];
        int[] values = [size, size, 0, 3, size, 0];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(numbers.AsSpan(i * 4), values[i]);
        return [.. "|<--Snip above here to create a raw sav by excluding this DeSmuME savedata footer:"u8, .. numbers, .. "|-DESMUME SAVE-|"u8];
    }

    private static string Clean(string name) => string.Concat(name.Select(z => z < ' ' || "\\/:*?\"<>|".Contains(z) ? '-' : z));
}

/// <summary>Lista de partidas dentro de un solo .zip: es lo que se guarda en Drive u otra nube, y en el PC se abre tal cual.</summary>
public static class SaveArchive
{
    /// <summary>Sin este archivo, un .zip cualquiera elegido por error se tomaría por la nube de partidas y se escribiría en él.</summary>
    private const string Marker = "LEEME.txt";
    private const long MaxEntry = 0x1000000;

    /// <summary>Las partidas van sin sus datos, para no tener todas en memoria a la vez; se leen con <see cref="Get"/>.</summary>
    /// <param name="zip">Vacío si la nube se acaba de crear.</param>
    public static (List<StoredSave> Saves, int Unknown) List(byte[] zip)
    {
        var saves = new List<StoredSave>();
        int unknown = 0;
        if (zip.Length == 0)
            return (saves, 0);
        using var archive = Open(zip);
        foreach (var entry in archive.Entries.Where(z => z.Name.Length != 0 && z.FullName != Marker))
        {
            if (entry.Length <= MaxEntry && SaveFiles.Read(Extract(entry), entry.Name, entry.LastWriteTime.DateTime) is { } save)
                saves.Add(save with { Name = entry.FullName, Data = [] });
            else
                unknown++;
        }
        return (saves, unknown);
    }

    public static byte[] Get(byte[] zip, string name)
    {
        using var archive = Open(zip);
        return SaveFiles.Read(Extract(archive.GetEntry(name) ?? throw new FileNotFoundException("esa partida ya no está en la nube.")), name, default)?.Data
            ?? throw new InvalidDataException("esa partida está dañada en la nube.");
    }

    /// <returns>El .zip nuevo. Lo demás que contenga no se toca.</returns>
    public static byte[] Add(byte[] zip, StoredSave save) => Edit(zip, archive =>
    {
        if (archive.Entries.Any(z => Extract(z).AsSpan().SequenceEqual(save.Data)))
            return;
        var entry = archive.CreateEntry(GetFreeName(save.Name, z => archive.GetEntry(z) is not null));
        entry.LastWriteTime = save.Date.Year is >= 1980 and < 2108 ? save.Date : DateTime.Now; // límites del formato .zip
        using var stream = entry.Open();
        stream.Write(save.Data);
    });

    public static byte[] Remove(byte[] zip, string name) => Edit(zip, archive => archive.GetEntry(name)?.Delete());

    public static string GetFreeName(string name, Func<string, bool> exists)
    {
        var result = name;
        for (int i = 2; exists(result); i++)
            result = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
        return result;
    }

    private static ZipArchive Open(byte[] zip)
    {
        var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        if (archive.GetEntry(Marker) is null)
            throw new InvalidDataException("ese .zip no es un espacio de partidas de PC Pokémon.");
        return archive;
    }

    private static byte[] Edit(byte[] zip, Action<ZipArchive> change)
    {
        if (zip.Length != 0)
            Open(zip).Dispose();
        using var stream = new MemoryStream();
        stream.Write(zip);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            if (archive.GetEntry(Marker) is null)
            {
                using var note = new StreamWriter(archive.CreateEntry(Marker).Open());
                note.Write("Partidas guardadas por PC Pokémon.\r\n\r\nPara jugar en el PC, copia la partida y ponle el nombre que espera tu emulador.\r\nPuedes añadir aquí tus partidas de PC y cargarlas desde la app. No borres este archivo.\r\n");
            }
            change(archive);
        }
        return stream.ToArray();
    }

    private static byte[] Extract(ZipArchiveEntry entry)
    {
        using var input = entry.Open();
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }
}
