using PKHeX.Core;

namespace PcPokemon.Engine;

/// <summary>Dónde aparece una especie dentro de un juego, según los datos de encuentros de PKHeX.</summary>
public static class Habitat
{
    public static IReadOnlyList<string> Find(ushort species, GameVersion version)
    {
        var single = GameUtil.GameVersions.Contains(version) ? version : GameUtil.GameVersions.First(z => version.Contains(z));
        var pk = EntityBlank.GetBlank(single.Context);
        pk.Species = species;
        return Find(pk, version);
    }

    public static IReadOnlyList<string> Find(PKM pk, GameVersion version)
    {
        // Perla sin ROM figura como "Diamante / Perla": se miran las dos.
        GameVersion[] versions = GameUtil.GameVersions.Contains(version) ? [version] : [.. GameUtil.GameVersions.Where(z => version.Contains(z))];
        if (versions.Length == 0)
            return [];
        var blank = pk.Clone();
        blank.IsEgg = false;
        blank.CurrentLevel = 100; // si no, se omiten los lugares con nivel más alto que el suyo
        var places = new Dictionary<string, (int Min, int Max)>();
        foreach (var enc in EncounterMovesetGenerator.GenerateEncounters(blank, ReadOnlyMemory<ushort>.Empty, versions))
        {
            if (enc.Species != pk.Species || enc.IsEgg || enc is MysteryGift)
                continue;
            var place = ((IEncounterTemplate)enc).GetEncounterLocation();
            if (string.IsNullOrWhiteSpace(place))
                continue;
            places[place] = places.TryGetValue(place, out var old) ? (Math.Min(old.Min, enc.LevelMin), Math.Max(old.Max, enc.LevelMax)) : (enc.LevelMin, enc.LevelMax);
        }
        return [.. places.Select(z => z.Value.Min == z.Value.Max ? $"{z.Key}, nivel {z.Value.Min}" : $"{z.Key}, niveles {z.Value.Min} a {z.Value.Max}")];
    }
}
