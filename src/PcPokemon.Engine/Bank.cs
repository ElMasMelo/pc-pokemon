using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PKHeX.Core;

namespace PcPokemon.Engine;

/// <summary>Cajas propias de la app: un archivo por Pokémon, en su formato original y sin convertir.</summary>
public sealed partial class Bank(string folder)
{
    public const int SlotsPerBox = 30;

    private sealed record Entry(string Path, PKM? Pokemon, string? Problem = null)
    {
        public BankItem? Item { get; } = Pokemon is null ? null : BankItem.Of(Pokemon); // buscar repetidos no debe serializar todo el banco
    }

    private readonly SortedDictionary<int, Entry> _slots = [];

    public const string Repeated = "Ya hay uno idéntico en el banco.";

    /// <summary>Secreto de esta instalación con el que se sellan los archivos; la app lo guarda en privado.</summary>
    public static byte[] Key { get; set; } = RandomNumberGenerator.GetBytes(32);

    public string Folder => folder;
    public int Count => _slots.Values.Count(z => z.Pokemon is not null);
    /// <summary>Siempre queda al menos una caja vacía al final.</summary>
    public int BoxCount => (_slots.Count == 0 ? 0 : _slots.Keys.Max() / SlotsPerBox + 1) + 1;

    /// <param name="adopt">Sella lo que ya había: solo al actualizar desde una versión que aún no ponía sello.</param>
    public static Bank Open(string folder, bool adopt = false)
    {
        Directory.CreateDirectory(folder);
        var bank = new Bank(folder);
        foreach (var path in Directory.GetFiles(folder).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (name.EndsWith(".tmp", StringComparison.Ordinal) || name.Length < 5 || !int.TryParse(name.AsSpan(0, 4), out int slot))
                continue;
            while (bank._slots.ContainsKey(slot)) // dos archivos con el mismo número: ninguno se pierde
                slot++;
            bank._slots[slot] = bank.Inspect(path, slot, adopt);
        }
        return bank;
    }

    /// <summary>Cualquiera puede copiar archivos en la carpeta: sin sello solo vale un Pokémon legal, y nunca uno repetido.</summary>
    private Entry Inspect(string path, int slot, bool adopt)
    {
        if (TryRead(File.ReadAllBytes(path), path) is not { } pk)
            return new(path, null, "Este archivo está dañado o no es de un Pokémon.");
        if (Contains(BankItem.Of(pk)))
            return new(path, null, "Es una copia de otro Pokémon que ya está en el banco.");
        if (IsSealed(Path.GetFileName(path), pk))
            return new(path, pk);
        if (!adopt && !new LegalityAnalysis(pk).Valid)
            return new(path, null, "No se puede comprobar que saliera de tus juegos: no lo guardó esta instalación de la app y no es legal. El archivo sigue en la carpeta del banco.");
        var target = Path.Combine(folder, GetFileName(slot, pk));
        try { File.Move(path, target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(path, pk); } // se intentará la próxima vez
        return new(target, pk);
    }

    private static string GetFileName(int slot, PKM pk) => $"{slot:0000} {GetExportName(pk)}";

    internal static bool AreEqual(PKM a, PKM b) => BankItem.Of(a).Same(BankItem.Of(b));
    internal bool Contains(BankItem item) => Find(item) >= 0;

    /// <returns>Casilla donde está, o -1.</returns>
    internal int Find(BankItem item)
    {
        foreach (var (slot, entry) in _slots)
        {
            if (entry.Item?.Same(item) == true)
                return slot;
        }
        return -1;
    }

    /// <summary>Por qué un archivo del banco no se puede usar, o null.</summary>
    public string? GetProblem(int slot) => _slots.TryGetValue(slot, out var entry) ? entry.Problem : null;
    public int ProblemCount => _slots.Values.Count(z => z.Problem is not null);
    public IEnumerable<(int Slot, PKM Pokemon)> All => _slots.Where(z => z.Value.Pokemon is not null).Select(z => (z.Key, z.Value.Pokemon!));

    public PKM? Get(int slot) => _slots.TryGetValue(slot, out var entry) ? entry.Pokemon : null;

    /// <summary>Un archivo que no se puede leer conserva su casilla para que nada lo reemplace.</summary>
    public bool IsLocked(int slot) => _slots.TryGetValue(slot, out var entry) && entry.Pokemon is null;

    public int GetFirstFree(int from = 0)
    {
        while (_slots.ContainsKey(from))
            from++;
        return from;
    }

    public void Add(int slot, PKM pk)
    {
        if (_slots.ContainsKey(slot))
            throw new IOException("Esa casilla del banco está ocupada.");
        var data = Serialize(pk);
        var path = Path.Combine(folder, GetFileName(slot, pk));
        File.WriteAllBytes(path + ".tmp", data);
        var saved = File.ReadAllBytes(path + ".tmp");
        if (TryRead(saved, path) is not { } check || check.GetType() != pk.GetType() || check.Nickname != pk.Nickname || !Serialize(check).AsSpan().SequenceEqual(data))
        {
            File.Delete(path + ".tmp");
            throw new IOException("El Pokémon no se guardó bien en el banco.");
        }
        File.Move(path + ".tmp", path);
        _slots[slot] = new(path, check);
    }

    public void Remove(int slot)
    {
        File.Delete(_slots[slot].Path);
        _slots.Remove(slot);
    }

    // --- Descargar e importar ---

    /// <summary>Nombre con un sello de los datos: permite reconocer después que nadie los editó.</summary>
    public static string GetExportName(PKM pk) => $"{Describe(pk)} [{Sign(Serialize(pk))}].{pk.Extension}";

    public void ExportAll(Stream output)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        foreach (var (slot, entry) in _slots)
        {
            if (entry.Pokemon is not { } pk)
                continue;
            using var stream = zip.CreateEntry($"{slot:0000} {GetExportName(pk)}").Open();
            stream.Write(Serialize(pk));
        }
    }

    /// <summary>Importa un Pokémon o un .zip del banco.</summary>
    /// <returns>Cuántos entraron y por qué se rechazaron los demás.</returns>
    public (int Added, IReadOnlyList<string> Rejected) Import(string name, byte[] data)
    {
        if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return ImportOne(name, data) is { } error ? (0, [$"{name}: {error}"]) : (1, []);

        int added = 0;
        var rejected = new List<string>();
        using var zip = new ZipArchive(new MemoryStream(data));
        foreach (var file in zip.Entries.Where(z => z.Name.Length != 0))
        {
            string? error = "no es un archivo de Pokémon.";
            if (file.Length <= 1024)
            {
                using var stream = file.Open();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                error = ImportOne(file.Name, copy.ToArray());
            }
            if (error is null)
                added++;
            else
                rejected.Add($"{file.Name}: {error}");
        }
        return (added, rejected);
    }

    private string? ImportOne(string name, byte[] data)
    {
        if (TryRead(data, name) is not { } pk)
            return "no es un archivo de Pokémon o está dañado.";
        if (Contains(BankItem.Of(pk)))
            return "ya está en el banco.";
        // Evita Pokémon inventados: o salió de esta app sin cambios, o PKHeX lo da por legal.
        if (!IsSealed(name, pk) && !new LegalityAnalysis(pk).Valid)
            return "no es legal y no salió de esta instalación de la app, así que podría estar editado.";
        Add(GetFirstFree(), pk);
        return null;
    }

    [GeneratedRegex(@"\[([0-9A-F]{16})\]")]
    private static partial Regex Seal();

    private static bool IsSealed(string name, PKM pk) => Seal().Match(name) is { Success: true } m && m.Groups[1].Value == Sign(Serialize(pk));

    internal static bool IsTrusted(BankItem item) => TryRead(item.Data, item.Name) is { } pk && (IsSealed(item.Name, pk) || new LegalityAnalysis(pk).Valid);

    private static string Sign(byte[] data) => Convert.ToHexString(HMACSHA256.HashData(Key, data), 0, 8);

    public static byte[] Serialize(PKM pk)
    {
        var buffer = new byte[1024];
        int size = pk.Clone().WriteDecryptedDataStored(buffer);
        return buffer[..size];
    }

    internal static PKM? TryRead(byte[] data, string name)
    {
        try
        {
            var pk = EntityFormat.GetFromBytes(data, EntityFileExtension.GetContextFromExtension(Path.GetExtension(name)));
            // Los bytes de Stadium 2 valen en los dos alfabetos y PKHeX supone japonés: decide la marca del nombre.
            if (pk is SK2 { Japanese: true } sk2 && !name.Contains("(JP)") && sk2.IsPossible(false))
                sk2.SwapLanguage();
            return pk is { Species: not 0, Valid: true, ChecksumValid: true } && pk.Species <= pk.MaxSpeciesID ? pk : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException) { return null; }
    }

    private static string Describe(PKM pk) => string.Concat($"{(pk.IsEgg ? "Huevo" : GameInfo.Strings.Species[pk.Species])} nv{pk.CurrentLevel}{(pk is SK2 { Japanese: true } ? " (JP)" : "")}".Split(Path.GetInvalidFileNameChars())).Replace(":", "");
}
