using PKHeX.Core;

namespace PcPokemon.Engine;

/// <summary>Lo que hay repartido entre todas las partidas.</summary>
public static class Collection
{
    public static IReadOnlyList<(Slot Slot, PKM Pokemon)> Read(SaveFile sav)
    {
        var result = new List<(Slot, PKM)>();
        for (int i = 0; TradeService.HasParty(sav) && i < sav.PartyCount; i++)
            Add(new(true, i));
        for (int i = 0; i < sav.SlotCount; i++)
            Add(new(false, i));
        return result;

        void Add(Slot slot)
        {
            if (TradeService.Get(sav, slot) is { Species: not 0 } pk && pk.Species <= sav.MaxSpeciesID)
                result.Add((slot, pk));
        }
    }

    /// <summary>Especies que existen en al menos uno de los juegos.</summary>
    public static IReadOnlyList<ushort> GetAvailable(IEnumerable<IPersonalTable> games)
    {
        var tables = games.Distinct().ToList();
        return [.. Enumerable.Range(1, tables.Count == 0 ? 0 : tables.Max(z => z.MaxSpeciesID)).Select(z => (ushort)z).Where(z => tables.Exists(t => t.IsSpeciesInGame(z)))];
    }

    /// <summary>Especies que pueden evolucionar hasta esta en ese juego.</summary>
    public static IReadOnlyList<ushort> GetPreviousStages(ushort species, EntityContext context)
        => [.. EvolutionTree.GetEvolutionTree(context).Reverse.GetPreEvolutions(species, 0).Select(z => z.Species).Distinct()];

    /// <summary>En qué se convertiría al intercambiarlo ahora con una partida como la suya.</summary>
    /// <returns>La especie, y el compañero que necesita al otro lado si tiene que ser uno concreto.</returns>
    public static (ushort Species, ushort Partner)? GetTradeEvolution(PKM pk, SaveFile sav)
    {
        if (pk.IsEgg || sav is SAV_STADIUM or SAV3RSBox or SAV4BR || TransferRules.GetLeaveError(pk) is not null)
            return null;
        ushort partner = (Species)pk.Species switch { Species.Karrablast => (ushort)Species.Shelmet, Species.Shelmet => (ushort)Species.Karrablast, _ => 0 };
        var other = sav.BlankPKM;
        other.Species = partner;
        return TradeService.GetTradeEvolution(pk, sav, other) is { } evo ? (evo.Species, partner) : null;
    }
}
