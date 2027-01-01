using PKHeX.Core;

namespace PcPokemon.Engine;

/// <summary>
/// Guarda cómo era cada Pokémon al salir hacia otro formato. Los juegos borran datos al subir de generación
/// (el lugar de encuentro, por ejemplo) y sin ellos no podría volver siendo legal.
/// </summary>
public static class Passport
{
    private static readonly Lock Gate = new(); // la pantalla consulta mientras otro hilo registra

    /// <summary>Carpeta privada de la app, para que nadie edite los registros. Sin ella no se guarda nada.</summary>
    public static string? Folder { get; set; }

    /// <summary>Lo que no cambia nunca: desde Gen 6 la constante de cifrado conserva el PID original.</summary>
    public static string Key(PKM pk) => pk is GBPKM gb ? $"GB-{gb.DV16:X4}-{pk.TID16:X4}" : $"{(pk.Format >= 6 ? pk.EncryptionConstant : pk.PID):X8}-{pk.ID32:X8}";

    private static string PathOf(PKM traveller, PKM format) => Path.Combine(Folder!, $"{Key(traveller)}{(format is SK2 { Japanese: true } ? " (JP)" : "")}.{format.Extension}");

    internal static void Save(PKM before, PKM after)
    {
        if (Folder is null || before.GetType() == after.GetType())
            return;
        Directory.CreateDirectory(Folder);
        lock (Gate)
            File.WriteAllBytes(PathOf(after, before), Bank.Serialize(before));
    }

    /// <summary>Cómo era este Pokémon cuando estuvo en ese formato, siguiendo varios saltos si hizo falta.</summary>
    internal static PKM? Find(PKM pk, SaveFile dest)
    {
        if (Folder is null)
            return null;
        var path = PathOf(pk, dest.BlankPKM);
        byte[] data;
        lock (Gate)
        {
            if (!File.Exists(path))
                return null;
            data = File.ReadAllBytes(path);
        }
        if (Bank.TryRead(data, path) is not { } original || original.GetType() != dest.PKMType)
            return null;
        // En Game Boy dos Pokémon pueden compartir datos: tiene que ser el mismo o una evolución suya.
        bool same = (original.Species, original.Form) == (pk.Species, pk.Form)
            || EvolutionTree.GetEvolutionTree(dest.Context).IsSpeciesDerivedFrom(pk.Species, pk.Form, original.Species, original.Form);
        return same ? original : null;
    }

    /// <summary>Generaciones por las que consta que pasó y cuándo salió de cada una.</summary>
    public static IReadOnlyList<(int Generation, DateTime Left)> GetPast(PKM pk)
        => !Directory.Exists(Folder) ? [] : [.. Directory.GetFiles(Folder, Key(pk) + "*").Select(z => ((int)EntityFileExtension.GetContextFromExtension(Path.GetExtension(z)).Generation, File.GetLastWriteTime(z))).OrderBy(z => z.Item2)];

    /// <summary>Si ya estuvo en ese formato y bajó a uno anterior, recupera las cintas que había ganado allí.</summary>
    internal static void RestoreRibbons(PKM result, PKM traveller, SaveFile dest)
    {
        if (result.Format < 3 || result.GetType() == traveller.GetType() || Find(traveller, dest) is not { } old)
            return;
        bool valid = new LegalityAnalysis(result).Valid;
        var before = result.Clone();
        var has = RibbonInfo.GetRibbonInfo(result).ToDictionary(z => z.Name);
        foreach (var ribbon in RibbonInfo.GetRibbonInfo(old))
        {
            if (ribbon.HasRibbon)
                ReflectUtil.SetValue(result, ribbon.Name, true);
            else if (ribbon.RibbonCount > has[ribbon.Name].RibbonCount)
                ReflectUtil.SetValue(result, ribbon.Name, ribbon.RibbonCount);
        }
        if (valid && !new LegalityAnalysis(result).Valid) // alguna depende de otro dato que no viajó (el afecto en los concursos de Gen 6)
            before.Data.CopyTo(result.Data);
        result.RefreshChecksum();
    }
}
