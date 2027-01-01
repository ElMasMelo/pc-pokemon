using PKHeX.Core;

namespace PcPokemon.Engine;

public enum DexWay { Evolve, Bring, Catch, Other }

/// <param name="From">Índice, en la lista recibida, del Pokémon con el que se consigue; -1 si no hace falta ninguno.</param>
public sealed record DexStep(ushort Species, DexWay Way, int From, string? Place);

/// <summary>Cómo conseguir cada especie que falta en la Pokédex de una partida, por la vía más corta.</summary>
public static class DexPlan
{
    /// <param name="all">Todos los Pokémon del jugador.</param>
    /// <param name="isHere">Si el de ese índice ya está en esta partida.</param>
    public static IReadOnlyList<DexStep> Get(SaveFile sav, IReadOnlyList<PKM> all, Func<int, bool> isHere)
    {
        if (!sav.HasPokeDex)
            return [];
        var here = new Dictionary<ushort, int>();
        var away = new Dictionary<ushort, List<int>>();
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].IsEgg)
                continue;
            if (isHere(i))
                here.TryAdd(all[i].Species, i);
            else if (away.TryGetValue(all[i].Species, out var list))
                list.Add(i);
            else
                away[all[i].Species] = [i];
        }
        return [.. Collection.GetAvailable([sav.Personal]).Where(z => !sav.GetCaught(z)).Select(GetStep).OrderBy(z => z.Way).ThenBy(z => z.Species)];

        DexStep GetStep(ushort species)
        {
            foreach (var previous in Collection.GetPreviousStages(species, sav.Context))
            {
                if (here.TryGetValue(previous, out int from))
                    return new(species, DexWay.Evolve, from, null);
            }
            // Solo por ruta oficial: el plan no propone nada que lo marque como ilegal.
            foreach (int i in away.GetValueOrDefault(species) ?? [])
            {
                if (!Journey.IsUnofficial(all[i], sav) && TransferRules.Check(all[i], sav).Allowed)
                    return new(species, DexWay.Bring, i, null);
            }
            return Habitat.Find(species, sav.Version).FirstOrDefault() is { } place ? new(species, DexWay.Catch, -1, place) : new(species, DexWay.Other, -1, null);
        }
    }
}
