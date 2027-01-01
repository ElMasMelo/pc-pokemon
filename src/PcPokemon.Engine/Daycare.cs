using PKHeX.Core;

namespace PcPokemon.Engine;

/// <param name="Partner">Índice en la lista recibida.</param>
/// <param name="Egg">Especie que sale del huevo.</param>
/// <param name="Moves">Movimientos huevo que la cría puede heredar de esta pareja.</param>
public sealed record Couple(int Partner, ushort Egg, IReadOnlyList<ushort> Moves);

/// <summary>Con cuáles de los tuyos puede criar un Pokémon y qué heredaría la cría.</summary>
public static class Daycare
{
    private const int DittoGroup = 13, NoEggs = 15;

    public static bool IsAvailable(SaveFile sav) => sav.Generation >= 2 && sav is not (SAV_STADIUM or SAV3Colosseum or SAV3XD or SAV3RSBox or SAV4BR or SAV7b or SAV8LA or SAV9ZA);

    public static IReadOnlyList<Couple> GetCouples(PKM pk, IReadOnlyList<PKM> others, GameVersion version)
    {
        var result = new List<Couple>();
        for (int i = 0; i < others.Count; i++)
        {
            if (GetMother(pk, others[i]) is not { } mother)
                continue;
            var father = ReferenceEquals(mother, pk) ? others[i] : pk;
            var (egg, form) = EvolutionTree.GetEvolutionTree(pk.Context).GetBaseSpeciesForm(mother.Species, mother.Form);
            var single = GameUtil.GameVersions.Contains(version) ? version : GameUtil.GameVersions.First(z => version.Contains(z));
            var known = new HashSet<ushort>();
            Add(father);
            if (pk.Format >= 6) // antes solo los enseñaba el padre
                Add(mother);
            ushort[] moves = [.. GameData.GetLearnSource(single).GetEggMoves(egg, form).ToArray().Where(known.Contains)];
            result.Add(new(i, egg, moves));

            void Add(PKM parent)
            {
                // Ditto no enseña nada, y antes de Gen 6 una hembra con él tampoco.
                if (parent.Format < 6 && parent.Gender == 1)
                    return;
                known.UnionWith([parent.Move1, parent.Move2, parent.Move3, parent.Move4]);
            }
        }
        return [.. result.OrderByDescending(z => z.Moves.Count).ThenByDescending(z => GetPerfect(others[z.Partner]))];
    }

    /// <summary>IV en 31, o DV en 15 en Game Boy.</summary>
    public static int GetPerfect(PKM pk) => pk is GBPKM gb ? new[] { gb.IV_ATK, gb.IV_DEF, gb.IV_SPA, gb.IV_SPE }.Count(z => z == 15) : pk.FlawlessIVCount;

    /// <returns>El que decide la especie de la cría, o null si no pueden criar.</returns>
    private static PKM? GetMother(PKM a, PKM b)
    {
        if (a.IsEgg || b.IsEgg || a.GetType() != b.GetType() || a.PersonalInfo.IsEggGroup(NoEggs) || b.PersonalInfo.IsEggGroup(NoEggs))
            return null;
        bool dittoA = a.PersonalInfo.IsEggGroup(DittoGroup), dittoB = b.PersonalInfo.IsEggGroup(DittoGroup);
        if (dittoA || dittoB)
            return dittoA && dittoB ? null : dittoA ? b : a;
        if (!a.PersonalInfo.SharesCommonEggGroup(b.PersonalInfo))
            return null;
        return (a.Gender, b.Gender) switch { (1, 0) => a, (0, 1) => b, _ => null };
    }
}
