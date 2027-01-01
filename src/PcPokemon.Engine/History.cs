using System.Text.Json;
using PKHeX.Core;

namespace PcPokemon.Engine;

/// <param name="Backup">Copia de la partida, relativa a la carpeta del historial.</param>
public sealed record SavedFile(string Title, string Path, string Name, string? Document, string Backup)
{
    internal string Key => Document ?? Path;
}

/// <param name="Name">Nombre con el sello del banco.</param>
public sealed record BankItem(string Name, byte[] Data)
{
    public static BankItem Of(PKM pk) => new(Bank.GetExportName(pk), Bank.Serialize(pk));
    internal bool Same(BankItem other) => Path.GetExtension(Name) == Path.GetExtension(other.Name) && Data.AsSpan().SequenceEqual(other.Data);
}

/// <summary>Un cambio guardado: cómo estaba cada partida antes y qué entró o salió del banco.</summary>
/// <param name="Loans">Registros de nivel como estaban antes; null en cambios de la 1.9 o anterior.</param>
/// <param name="Legacy">Copia de la versión 1.2 o anterior: no se sabe si participó el banco.</param>
public sealed record Change(string Id, DateTime Date, string Title, SavedFile[] Files, BankItem[] Added, BankItem[] Removed, bool Legacy = false, IReadOnlyDictionary<string, Loan?>? Loans = null);

/// <summary>
/// Copias de seguridad agrupadas por cambio. Devolver una sola partida duplicaría o perdería Pokémon,
/// así que siempre se deshace el cambio entero junto con los posteriores que dependen de él.
/// </summary>
public sealed class History(string folder)
{
    /// <summary>Cambios que se conservan de cada partida.</summary>
    private const int Keep = 2;
    private const string Index = "cambio.json";

    /// <summary>Del más antiguo al más nuevo.</summary>
    public IReadOnlyList<Change> List()
    {
        if (!Directory.Exists(folder))
            return [];
        var result = ListLegacy();
        foreach (var dir in Directory.GetDirectories(folder))
        {
            try { result.Add(JsonSerializer.Deserialize<Change>(File.ReadAllBytes(Path.Combine(dir, Index)))!); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { } // copia que no llegó a completarse
        }
        return [.. result.OrderBy(z => z.Id, StringComparer.Ordinal)];
    }

    /// <summary>Las versiones anteriores guardaban cada partida suelta; las dos de un cambio se escribían seguidas.</summary>
    private List<Change> ListLegacy()
    {
        var result = new List<Change>();
        foreach (var path in Directory.GetFiles(folder, "*.bak").Order(StringComparer.Ordinal))
        {
            var note = Path.ChangeExtension(path, ".txt");
            if (!File.Exists(note) || File.ReadAllLines(note) is not { Length: >= 4 } lines)
                continue;
            var file = new SavedFile(lines[0], lines[1], lines[2], lines[3].Length == 0 ? null : lines[3], Path.GetFileName(path));
            var date = File.GetLastWriteTime(path);
            if (result.LastOrDefault() is { Files.Length: 1 } last && date - last.Date < TimeSpan.FromSeconds(3) && last.Files[0].Key != file.Key)
                result[^1] = last with { Title = $"{last.Title} y {file.Title}", Files = [last.Files[0], file] };
            else
                result.Add(new(Path.GetFileNameWithoutExtension(path), date, file.Title, [file], [], [], true));
        }
        return result;
    }

    /// <summary>Guarda el estado anterior. Hay que llamarlo antes de escribir nada.</summary>
    public Change Record(string title, IReadOnlyList<(SavedFile File, byte[] Data)> files, IEnumerable<BankItem> added, IEnumerable<BankItem> removed, IEnumerable<string>? loans = null)
    {
        var id = $"{DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}";
        if (List().LastOrDefault()?.Id is { } last && string.CompareOrdinal(id, last) <= 0)
            id = last + "+"; // el reloj retrocedió: el orden de los cambios no puede alterarse
        Directory.CreateDirectory(Path.Combine(folder, id));
        var saved = files.Select((z, i) => z.File with { Backup = $"{id}/{i}.bak" }).ToArray();
        for (int i = 0; i < saved.Length; i++)
        {
            var path = Path.Combine(folder, saved[i].Backup);
            File.WriteAllBytes(path, files[i].Data);
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(files[i].Data))
                throw new IOException("La copia de seguridad quedó incompleta.");
        }
        var change = new Change(id, DateTime.Now, title, saved, [.. added], [.. removed], Loans: LevelLoan.Snapshot(loans ?? []));
        File.WriteAllBytes(Path.Combine(folder, id, Index), JsonSerializer.SerializeToUtf8Bytes(change));
        return change;
    }

    /// <summary>El cambio y los posteriores que hay que deshacer con él, del más antiguo al más nuevo.</summary>
    public IReadOnlyList<Change> GetPlan(Change change)
    {
        var plan = new List<Change> { change };
        foreach (var next in List().Where(z => string.CompareOrdinal(z.Id, change.Id) > 0))
        {
            if (plan.Exists(z => IsLinked(z, next)))
                plan.Add(next);
        }
        return plan;
    }

    private static bool IsLinked(Change old, Change next) => old.Files.Any(a => next.Files.Any(b => a.Key == b.Key))
        || old.Added.Any(a => next.Removed.Any(a.Same));

    /// <summary>Devuelve todas las partidas y el banco a como estaban antes del cambio.</summary>
    /// <returns>null si salió bien, o el motivo del fallo.</returns>
    public string? Undo(Change change, Func<SavedFile, ISaveSource> open, Bank bank)
    {
        var plan = GetPlan(change);
        List<BankItem> add = [], remove = [];
        foreach (var step in plan.Reverse())
        {
            foreach (var item in step.Added.Where(z => !Cancel(add, z)))
                remove.Add(item);
            foreach (var item in step.Removed.Where(z => !Cancel(remove, z)))
                add.Add(item);
        }

        var files = new List<(SavedFile File, ISaveSource Source, byte[] Now, byte[] Before)>();
        // Igual que con las partidas: de cada registro vale el estado más antiguo.
        var loans = plan.SelectMany(z => z.Loans ?? new Dictionary<string, Loan?>()).DistinctBy(z => z.Key).ToDictionary();
        Change record;
        try
        {
            // El primero de cada partida es el más antiguo: el estado al que hay que volver.
            foreach (var file in plan.SelectMany(z => z.Files).DistinctBy(z => z.Key))
            {
                var source = open(file);
                var before = File.ReadAllBytes(Path.Combine(folder, file.Backup));
                if (SaveBytes.Load(before, file.Path) is null)
                    return $"La copia de {file.Title} está dañada. No se cambió nada.";
                files.Add((file, source, source.Read(), before));
            }
            add.RemoveAll(bank.Contains); // un cambio cortado a la mitad pudo no llegar a sacarlo
            remove.RemoveAll(z => !bank.Contains(z));
            if (add.Exists(z => !Bank.IsTrusted(z)))
                return "El registro de un Pokémon del banco fue modificado. No se cambió nada.";
            record = Record($"Deshacer {change.Title}", [.. files.Select(z => (z.File, z.Now))], add, remove, loans.Keys);
        }
        catch (Exception ex) { return $"No se cambió nada: {ex.Message}"; }

        var placed = new List<int>();
        try
        {
            LevelLoan.Apply(loans);
            foreach (var item in add)
            {
                int slot = bank.GetFirstFree();
                bank.Add(slot, Bank.TryRead(item.Data, item.Name)!);
                placed.Add(slot);
            }
            foreach (var (_, source, _, before) in files)
                SaveTransaction.Write(source, before);
        }
        catch (Exception ex)
        {
            try
            {
                foreach (var (_, source, now, _) in files)
                    SaveTransaction.Write(source, now);
                placed.ForEach(bank.Remove);
                LevelLoan.Apply(record.Loans!);
                Delete(record);
            }
            catch (Exception) { return $"Falló a medias y no se pudo dejar como estaba. Vuelve a intentarlo desde «Deshacer cambios». {ex.Message}"; }
            return $"No se pudo deshacer y todo quedó como estaba: {ex.Message}";
        }
        try
        {
            foreach (var item in remove)
                bank.Remove(bank.Find(item));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $"Las partidas volvieron atrás, pero no se pudo quitar un Pokémon del banco: {ex.Message}"; }
        Prune();
        return null;
    }

    private static bool Cancel(List<BankItem> list, BankItem item) => list.FindIndex(item.Same) is >= 0 and var i && RemoveAt(list, i);

    private static bool RemoveAt(List<BankItem> list, int i)
    {
        list.RemoveAt(i);
        return true;
    }

    /// <summary>
    /// Borra los cambios viejos. Con cada uno caen los anteriores ligados a él: sin el eslabón del medio,
    /// deshacerlos volvería a duplicar. Una copia que no se deja borrar no es un fallo.
    /// </summary>
    public void Prune()
    {
        var all = List();
        var old = all.Where(z => z.Files.Any(f => all.Count(n => string.CompareOrdinal(n.Id, z.Id) > 0 && n.Files.Any(b => b.Key == f.Key)) >= Keep)).ToHashSet();
        foreach (var change in all.Reverse())
        {
            if (old.Contains(change) || old.Any(z => string.CompareOrdinal(change.Id, z.Id) < 0 && IsLinked(change, z)))
            {
                old.Add(change);
                Delete(change);
            }
        }
    }

    public void Delete(Change change)
    {
        try
        {
            if (!change.Legacy)
            {
                File.Delete(Path.Combine(folder, change.Id, Index)); // primero el índice: sin él la copia ya no se ofrece
                Directory.Delete(Path.Combine(folder, change.Id), true);
                return;
            }
            foreach (var file in change.Files)
            {
                File.Delete(Path.Combine(folder, Path.ChangeExtension(file.Backup, ".txt")));
                File.Delete(Path.Combine(folder, file.Backup));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
