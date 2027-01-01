using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using PKHeX.Core;

namespace PcPokemon.Engine;

/// <summary>
/// Lo que la app sabe de tus Pokémon y no está en las partidas, en un .zip para llevarlo a otro teléfono.
/// La clave del banco nunca va dentro: con ella se podrían sellar Pokémon inventados.
/// </summary>
public static partial class AppData
{
    private const string Passports = "origen/", Travels = "diario.jsonl", Marks = "marcas.json", Levels = "niveles.json";
    private const int MaxEntries = 50_000, MaxText = 8 << 20, MaxPokemon = 1024;

    public static void Export(Stream output, IReadOnlyDictionary<string, string> marks)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        foreach (var path in Directory.Exists(Passport.Folder) ? Directory.GetFiles(Passport.Folder) : [])
            Write(Passports + Path.GetFileName(path), File.ReadAllBytes(path));
        if (File.Exists(Diary.Path))
            Write(Travels, File.ReadAllBytes(Diary.Path));
        Write(Levels, JsonSerializer.SerializeToUtf8Bytes(LevelLoan.All()));
        Write(Marks, JsonSerializer.SerializeToUtf8Bytes(marks));

        void Write(string name, byte[] data)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(data);
        }
    }

    public static bool IsMark(string key) => key.StartsWith("hecho-", StringComparison.Ordinal) || key == "ruta-fijada";

    /// <summary>Añade lo que falte sin reemplazar nada. Solo entran registros de Pokémon legales.</summary>
    /// <returns>Cuántos registros y viajes entraron, cuántos se rechazaron y las marcas que traía.</returns>
    /// <exception cref="InvalidDataException">No es un archivo de esta app o está dañado.</exception>
    public static (int Passports, int Travels, int Rejected, IReadOnlyDictionary<string, string> Marks) Import(Stream input)
    {
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries || zip.GetEntry(Marks) is not { } list)
            throw new InvalidDataException("no es una copia de datos de PC Pokémon.");
        Dictionary<string, string> marks;
        try { marks = JsonSerializer.Deserialize<Dictionary<string, string>>(Read(list, MaxText)) ?? []; }
        catch (JsonException) { throw new InvalidDataException("las marcas están dañadas."); }
        var travels = zip.GetEntry(Travels) is { } diary ? System.Text.Encoding.UTF8.GetString(Read(diary, MaxText)) : "";

        int added = 0, rejected = 0;
        foreach (var entry in zip.Entries.Where(z => z.FullName.StartsWith(Passports, StringComparison.Ordinal)))
        {
            var name = entry.FullName[Passports.Length..];
            if (!PassportName().IsMatch(name) || entry.Length > MaxPokemon)
            {
                rejected++;
                continue;
            }
            var path = Path.Combine(Passport.Folder!, name);
            if (File.Exists(path))
                continue;
            var data = Read(entry, MaxPokemon);
            // Lo que salió de Game Boy lleva la identidad que tuvo después, que no se puede deducir de estos datos.
            if (Bank.TryRead(data, name) is not { } pk || (pk is not GBPKM && !name.StartsWith(Passport.Key(pk), StringComparison.Ordinal)) || !new LegalityAnalysis(pk).Valid)
            {
                rejected++;
                continue;
            }
            Directory.CreateDirectory(Passport.Folder!);
            File.WriteAllBytes(path, data);
            added++;
        }

        if (zip.GetEntry(Levels) is { } levels)
        {
            Dictionary<string, Loan?> loans;
            try { loans = JsonSerializer.Deserialize<Dictionary<string, Loan?>>(Read(levels, MaxText)) ?? []; }
            catch (JsonException) { throw new InvalidDataException("los niveles están dañados."); }
            var mine = LevelLoan.All();
            var valid = loans.Where(z => !mine.ContainsKey(z.Key) && PassportName().IsMatch(z.Key) && IsLoan(z.Value)).ToDictionary();
            rejected += loans.Count(z => !mine.ContainsKey(z.Key)) - valid.Count;
            LevelLoan.Apply(valid);
        }

        var known = Diary.All().ToHashSet();
        var fresh = travels.Split('\n').Select(Diary.Parse).OfType<DiaryEntry>().Where(known.Add).ToList();
        Diary.Append(fresh);
        return (added, fresh.Count, rejected, marks.Where(z => IsMark(z.Key) && z.Key.Length < 200 && z.Value is { Length: < 200 }).ToDictionary());
    }

    private static bool IsLoan(Loan? loan) => loan is { Moves: { Length: <= 4 } moves, Species: > 0 and <= (ushort)Species.MAX_COUNT }
        && loan.Entered < loan.Real && loan.Real <= 1_640_000 && moves.All(z => z is { Old: > 0, PPUps: >= 0 and <= 3 });

    /// <summary>El tamaño que declara un .zip puede ser falso: se corta al leer.</summary>
    private static byte[] Read(ZipArchiveEntry entry, int max)
    {
        using var stream = entry.Open();
        using var result = new MemoryStream();
        var buffer = new byte[8192];
        for (int n; (n = stream.Read(buffer)) > 0;)
        {
            result.Write(buffer, 0, n);
            if (result.Length > max)
                throw new InvalidDataException("un archivo es demasiado grande.");
        }
        return result.ToArray();
    }

    [GeneratedRegex(@"^(GB-[0-9A-F]{4}-[0-9A-F]{4}|[0-9A-F]{8}-[0-9A-F]{8})( \(JP\))?\.[a-z0-9]{2,5}\z")]
    private static partial Regex PassportName();
}
