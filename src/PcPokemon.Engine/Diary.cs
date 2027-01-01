using System.Text.Json;
using PKHeX.Core;

namespace PcPokemon.Engine;

/// <param name="Change">Cambio del historial al que pertenece: deshacerlo borra la anotación.</param>
/// <param name="Key">Identidad antes del viaje.</param>
/// <param name="NewKey">Identidad después: solo cambia al salir de Game Boy.</param>
/// <param name="Ribbons">Cintas que llevaba al salir.</param>
public sealed record DiaryEntry(string Change, DateTime Date, string Key, string NewKey, string From, string To, ushort Species, int Level, int Ribbons);

/// <summary>Los viajes de cada Pokémon, un renglón por movimiento. Es solo para leer: ninguna regla depende de él.</summary>
public static class Diary
{
    private static readonly Lock Gate = new();

    /// <summary>Archivo privado de la app. Sin él no se anota nada.</summary>
    public static string? Path { get; set; }

    public static void Add(string change, DateTime date, PKM before, PKM after, string from, string to)
        => Append([new(change, date, Passport.Key(before), Passport.Key(after), from, to, before.Species, before.CurrentLevel, Journey.Estimate(before, null).Got)]);

    internal static void Append(IEnumerable<DiaryEntry> entries)
    {
        if (Path is null)
            return;
        lock (Gate)
            File.AppendAllLines(Path, entries.Select(z => JsonSerializer.Serialize(z)));
    }

    public static IReadOnlyList<DiaryEntry> All()
    {
        string[] lines;
        lock (Gate)
        {
            if (!File.Exists(Path))
                return [];
            lines = File.ReadAllLines(Path);
        }
        return [.. lines.Select(Parse).OfType<DiaryEntry>()];
    }

    /// <returns>null si el renglón quedó cortado o no es una anotación.</returns>
    internal static DiaryEntry? Parse(string line)
    {
        try { return JsonSerializer.Deserialize<DiaryEntry>(line) is { Change: not null, Key: not null, NewKey: not null, From: not null, To: not null } entry ? entry : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Los viajes de este Pokémon, del primero al último, también los de antes de salir de Game Boy.</summary>
    public static IReadOnlyList<DiaryEntry> Of(PKM pk)
    {
        var result = new List<DiaryEntry>();
        var key = Passport.Key(pk);
        foreach (var entry in All().OrderByDescending(z => z.Date).Where(z => z.NewKey == key))
        {
            result.Add(entry);
            key = entry.Key;
        }
        result.Reverse();
        return result;
    }

    /// <summary>Al deshacer un cambio, ese viaje ya no ocurrió.</summary>
    public static void Remove(IReadOnlyCollection<string> changes)
    {
        if (!File.Exists(Path))
            return;
        var keep = All().Where(z => !changes.Contains(z.Change)).Select(z => JsonSerializer.Serialize(z)).ToList();
        lock (Gate)
        {
            File.WriteAllLines(Path + ".tmp", keep);
            File.Move(Path + ".tmp", Path, true);
        }
    }
}
