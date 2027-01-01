using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using PKHeX.Core;
using static PKHeX.Core.GameVersion;

namespace PcPokemon.Engine;

/// <param name="Version">Juego reconocido; null si la ROM no es de un Pokémon compatible.</param>
/// <param name="Modified">El tamaño no coincide con el cartucho original: probablemente es un hack.</param>
/// <param name="UpdateOnly">Es una actualización de Switch: sin el juego base no arranca.</param>
public sealed record RomInfo(GameVersion? Version, bool Modified, bool UpdateOnly = false);

/// <summary>Reconoce el juego por la cabecera de la ROM, no por el nombre del archivo.</summary>
public static partial class RomIdentifier
{
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".gb", ".gbc", ".sgb", ".gba", ".nds", ".dsi", ".n64", ".z64", ".v64", ".iso", ".gcm", ".rvz", ".ciso", ".3ds", ".cci", ".cxi", ".app", ".nsp", ".xci", ".zip" };

    /// <summary>El ID de un juego termina en 000; las actualizaciones, en 800, y los DLC, en otro número. Ninguno de esos arranca solo.</summary>
    [GeneratedRegex(@"\[0100[0-9A-F]{9}(?!000)[0-9A-F]{3}\]", RegexOptions.IgnoreCase)]
    private static partial Regex SwitchAddOn();

    private const int HeaderSize = 0x8200;

    /// <returns>null si no se puede saber qué es.</returns>
    public static RomInfo? Identify(string fileName, long size, Func<Stream> open)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is ".nsp" or ".xci")
        {
            if (SwitchAddOn().IsMatch(fileName) || FromSwitchName(fileName) is not { Version: { } version } rom)
                return SwitchAddOn().IsMatch(fileName) ? null : new(null, false);
            using var package = open();
            return GetTicketTitle(ReadHeader(package)) switch
            {
                null => rom,
                var id when id.EndsWith("000", StringComparison.Ordinal) => rom,
                var id when id.EndsWith("800", StringComparison.Ordinal) => new(version, false, true),
                _ => null, // DLC
            };
        }
        using var stream = open();
        if (ext != ".zip")
            return Identify(ext, size, ReadHeader(stream));

        // ZipArchive necesita saltar al final; los proveedores de Android a veces no lo permiten.
        if (!stream.CanSeek)
            return null;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = zip.Entries.FirstOrDefault(z => Extensions.Contains(Path.GetExtension(z.Name)) && !z.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (entry is null)
            return null;
        using var inner = entry.Open();
        return Identify(Path.GetExtension(entry.Name).ToLowerInvariant(), entry.Length, ReadHeader(inner));
    }

    private static byte[] ReadHeader(Stream stream)
    {
        var data = new byte[HeaderSize];
        stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
        return data;
    }

    /// <summary>El contenido va cifrado, pero el índice del paquete nombra su tíquet con el ID de lo que trae: el nombre del archivo puede engañar.</summary>
    private static string? GetTicketTitle(ReadOnlySpan<byte> h)
    {
        if (!h.StartsWith("PFS0"u8))
            return null;
        var match = TicketName().Match(Encoding.ASCII.GetString(h));
        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"(0100[0-9a-f]{12})[0-9a-f]{16}\.(?:tik|cert)", RegexOptions.IgnoreCase)]
    private static partial Regex TicketName();

    public static RomInfo? Identify(string ext, long size, ReadOnlySpan<byte> h) => ext switch
    {
        ".gb" or ".gbc" or ".sgb" => new(GameBoy(Ascii(h, 0x134, 15)), false),
        ".gba" => new(Advance(Ascii(h, 0xAC, 3)), size > 0x1000000),
        ".nds" or ".dsi" => new(DS(Ascii(h, 0x0C, 3)), false),
        ".n64" or ".z64" or ".v64" => new(N64(h), false),
        ".iso" or ".gcm" => new(GameCube(Ascii(h, 0, 3)), false),
        ".rvz" => new(GameCube(Ascii(h, 0x58, 3)), false),
        ".ciso" => new(GameCube(Ascii(h, 0x8000, 3)), false),
        ".3ds" or ".cci" => new(N3DS(Ascii(h, 0x4150, 10)), false),
        ".cxi" or ".app" => new(N3DS(Ascii(h, 0x150, 10)), false),
        _ => null,
    };

    private static string Ascii(ReadOnlySpan<byte> h, int offset, int length) => Encoding.ASCII.GetString(h.Slice(offset, length)).TrimEnd('\0');

    private static GameVersion? GameBoy(string title) => title switch
    {
        _ when title.StartsWith("POKEMON RED") => RD,
        _ when title.StartsWith("POKEMON BLUE") => BU,
        _ when title.StartsWith("POKEMON GREEN") => GN,
        _ when title.StartsWith("POKEMON YEL") => YW,
        _ when title.StartsWith("POKEMON_GLD") => GD,
        _ when title.StartsWith("POKEMON_SLV") => SI,
        _ when title.StartsWith("PM_CRYSTAL") => C,
        _ => null,
    };

    private static GameVersion? Advance(string code) => code switch { "AXV" => R, "AXP" => S, "BPE" => E, "BPR" => FR, "BPG" => LG, _ => null };

    private static GameVersion? DS(string code) => code switch
    {
        "ADA" => D, "APA" => P, "CPU" => Pt, "IPK" => HG, "IPG" => SS, "IRB" => B, "IRA" => W, "IRE" => B2, "IRD" => W2, _ => null,
    };

    private static GameVersion? GameCube(string code) => code switch { "GC6" => COLO, "GXX" => XD, "GPX" => RSBOX, _ => null };

    private static GameVersion? N3DS(string code) => code.Length < 9 ? null : code[6..9] switch
    {
        "EKJ" => X, "EK2" => Y, "ECR" => OR, "ECL" => AS, "BND" => SN, "BNE" => MN, "A2A" => US, "A2B" => UM, _ => null,
    };

    private static GameVersion? N64(ReadOnlySpan<byte> h)
    {
        // Los tres formatos de volcado solo cambian el orden de los bytes.
        Span<byte> id = stackalloc byte[4];
        int flip = h[0] switch { 0x37 => 1, 0x40 => 3, _ => 0 };
        for (int i = 0; i < 4; i++)
            id[i] = h[(0x3B + i) ^ flip];
        return Encoding.ASCII.GetString(id) switch
        {
            "NPSJ" => StadiumJ,
            "NP3E" or "NP3P" or "NP3J" or "NP3D" or "NP3F" or "NP3I" or "NP3S" or "NP3U" => Stadium2,
            var s when s.StartsWith("NPO") || s is "NP2J" => Stadium,
            _ => null,
        };
    }

    private static readonly (string Id, GameVersion Version, string[] Names)[] SwitchTitles =
    [
        ("010003F003A34000", GP, ["go pikachu", "go, pikachu"]), ("0100187003A36000", GE, ["go eevee", "go, eevee"]),
        ("0100ABF008968000", SW, ["sword", "espada"]), ("01008DB008C2C000", SH, ["shield", "escudo"]),
        ("0100000011D90000", BD, ["brilliant diamond", "diamante brillante"]), ("010018E011D92000", SP, ["shining pearl", "perla reluciente"]),
        ("01001F5010DFA000", PLA, ["arceus"]), ("0100A3D008C5C000", SL, ["scarlet", "escarlata"]), ("01008F6008C5E000", VL, ["violet", "purpura", "púrpura"]),
        ("0100F43008C44000", ZA, ["z-a", "legends za"]),
    ];

    /// <summary>Las ROMs de Switch van cifradas: solo queda el nombre.</summary>
    private static RomInfo? FromSwitchName(string name)
    {
        if (FromTitleId(name) is { } byId)
            return new(byId, false);
        if (!name.Contains("pok", StringComparison.OrdinalIgnoreCase))
            return new(null, false);
        foreach (var (_, version, names) in SwitchTitles)
        {
            if (names.Any(z => name.Contains(z, StringComparison.OrdinalIgnoreCase)))
                return new(version, false);
        }
        return new(null, false);
    }

    private static readonly Dictionary<GameVersion, string> Titles3DS = new()
    {
        [X] = "00055d00", [Y] = "00055e00", [OR] = "0011c400", [AS] = "0011c500", [SN] = "00164800", [MN] = "00175e00", [US] = "001b5000", [UM] = "001b5100",
    };

    /// <summary>El archivo es donde un emulador de 3DS o Switch guarda ese juego, aunque todavía no haya una partida dentro.</summary>
    public static bool IsSavePath(string path, GameVersion version) => Titles3DS.TryGetValue(version, out var id)
        ? path.EndsWith($"/title/00040000/{id}/data/00000001/main", StringComparison.OrdinalIgnoreCase)
        : path.Contains("/save/", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(path) is "main" or "SaveData.bin" && FromTitleId(path) == version;

    /// <summary>Los emuladores de Switch guardan cada partida en una carpeta con el ID del juego.</summary>
    public static GameVersion? FromTitleId(string path)
    {
        foreach (var (id, version, _) in SwitchTitles)
        {
            if (path.Contains(id, StringComparison.OrdinalIgnoreCase))
                return version;
        }
        return null;
    }
}
