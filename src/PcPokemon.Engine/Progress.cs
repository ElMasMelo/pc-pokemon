using System.Numerics;
using PKHeX.Core;

namespace PcPokemon.Engine;

/// <param name="Badges">null si PKHeX no sabe leerlas en ese juego.</param>
/// <param name="League">null si el juego no deja constancia legible.</param>
public sealed record GameProgress(int? Badges, int BadgeTotal, bool? League, int Seen, int Caught, int Species, int Hours);

public sealed record Achievement(string Title, string Goal, int Got, int Total)
{
    public bool Done => Got >= Total;
}

/// <summary>Cuánto lleva una partida y los logros de la app. Todo se calcula leyéndola: no hay nada que marcar a mano ni se escribe en ella.</summary>
public static class Progress
{
    public static GameProgress Get(SaveFile sav)
    {
        var (badges, total) = GetBadges(sav);
        int species = sav.HasPokeDex ? Collection.GetAvailable([sav.Personal]).Count : 0;
        return new(badges, total, GetLeague(sav), sav.HasPokeDex ? sav.SeenCount : 0, sav.HasPokeDex ? sav.CaughtCount : 0, species, GetHours(sav));
    }

    private static int GetHours(SaveFile sav)
    {
        try { return sav.PlayedHours; }
        catch (ArgumentOutOfRangeException) { return 0; } // Z-A recién empezada aún no tiene ese dato
    }

    private static (int?, int) GetBadges(SaveFile sav)
    {
        static int Bits(int value) => BitOperations.PopCount((uint)value);
        return sav switch
        {
            SAV1 s => (Bits(s.Badges), 8),
            SAV2 s => (Bits(s.Badges), 16),
            SAV3 s => (Bits(s.Badges), 8),
            SAV4HGSS s => (Bits(s.Badges) + Bits(s.Badges16), 16),
            SAV4Sinnoh s => (Bits(s.Badges), 8),
            SAV5 s => (Bits(s.Misc.Badges), 8),
            SAV6XY or SAV6AO => (Bits(((SAV6)sav).Badges), 8),
            SAV8SWSH s => (Bits(s.Badges), 8),
            SAV8BS s => (s.MyStatus.BadgeCount, 8),
            _ => (null, 0),
        };
    }

    private static bool? GetLeague(SaveFile sav) => sav switch
    {
        SAV1 s => s.HallOfFameCount is > 0 and < 255,
        SAV3 s => s.GetRecord((int)RecID3Emerald.ENTERED_HOF) is > 0 and < 10_000,
        SAV4Sinnoh s => s.GameClear,
        SAV4HGSS s => s.GameClear,
        SAV6XY s => HasEntry(s.HallOfFame),
        SAV6AO s => HasEntry(s.HallOfFame),
        SAV8SWSH s => s.Blocks.FameTime.TimeStamp > 0,
        SAV8BS s => s.MyStatus.GameClear,
        _ => null,
    };

    private static bool HasEntry(HallOfFame6 hall) => new HallFame6Index(hall.GetEntry(0)[^4..].ToArray()).HasData;

    public static IReadOnlyList<Achievement> GetAchievements(SaveFile sav, IReadOnlyList<PKM> all)
    {
        var p = Get(sav);
        var list = new List<Achievement>();
        var pokemon = all.Where(z => !z.IsEgg).ToList();
        var species = pokemon.Select(z => z.Species).ToHashSet();

        if (p.Badges is { } badges)
        {
            Add("Primer paso", "Gana tu primera medalla.", badges, 1);
            Add("A medio camino", $"Gana {p.BadgeTotal / 2} medallas.", badges, p.BadgeTotal / 2);
            Add("Vitrina llena", $"Gana las {p.BadgeTotal} medallas.", badges, p.BadgeTotal);
        }
        if (p.League is { } league)
            Add("Salón de la Fama", "Vence al campeón de la Liga.", league ? 1 : 0, 1);

        if (p.Species != 0)
        {
            Add("Libreta nueva", "Registra 10 especies capturadas.", p.Caught, 10);
            Add("Buen ojo", "Ve 100 especies distintas.", p.Seen, 100);
            Add("Media enciclopedia", "Captura la mitad de las especies del juego.", p.Caught, p.Species / 2);
            Add("Hazte con todos", $"Captura las {p.Species} especies del juego.", p.Caught, p.Species);
            var mascot = GameCatalog.Get(sav).Mascot;
            if (sav.Personal.IsSpeciesInGame((ushort)mascot))
                Add("Salido de la portada", $"Consigue a {GameInfo.Strings.Species[(int)mascot]}.", sav.GetCaught((ushort)mascot) || species.Contains((ushort)mascot) ? 1 : 0, 1);
        }

        if (GetStarter(sav.Version) is > 0 and var first)
            Add("Los tres primeros", "Reúne a las tres familias iniciales de la región.", Enumerable.Range(0, 3).Count(i => Enumerable.Range(first + i * 3, 3).Any(z => species.Contains((ushort)z))), 3);
        ushort[] eevees = [.. new ushort[] { 134, 135, 136, 196, 197, 470, 471, 700 }.Where(sav.Personal.IsSpeciesInGame)];
        if (eevees.Length > 2)
            Add("Familia Eevee", $"Reúne las {eevees.Length} evoluciones de Eevee.", eevees.Count(species.Contains), eevees.Length);
        int types = sav.Generation switch { 1 => 15, <= 5 => 17, _ => 18 };
        Add("Arcoíris", $"Ten Pokémon de los {types} tipos.", Math.Min(types, pokemon.SelectMany(z => new[] { (int)z.PersonalInfo.Type1, (int)z.PersonalInfo.Type2 }).Distinct().Count()), types);
        Add("Caja llena", $"Guarda {sav.BoxSlotCount} Pokémon.", all.Count, sav.BoxSlotCount);

        if (sav.Generation >= 2)
        {
            Add("Primer destello", "Consigue un Pokémon variocolor.", pokemon.Count(z => z.IsShiny), 1);
            Add("Cielo estrellado", "Reúne 10 variocolor.", pokemon.Count(z => z.IsShiny), 10);
        }
        Add("Tope de nivel", "Lleva un Pokémon al nivel 100.", pokemon.Select(z => (int)z.CurrentLevel).DefaultIfEmpty().Max(), 100);
        Add("Equipo de élite", "Ten seis Pokémon de nivel 50 o más.", pokemon.Count(z => z.CurrentLevel >= 50), 6);
        Add("Joya en bruto", sav.Generation <= 2 ? "Consigue un Pokémon con todos los DV al máximo." : "Consigue un Pokémon con los seis IV en 31.",
            pokemon.Any(z => z is GBPKM gb ? gb.DV16 == 0xFFFF : z.FlawlessIVCount == 6) ? 1 : 0, 1);
        if (sav.Generation >= 3 && sav is not (SAV7b or SAV8LA))
            Add("Entrenamiento completo", "Sube los EV de un Pokémon al máximo.", pokemon.Select(z => z.EVTotal).DefaultIfEmpty().Max(), 508);
        if (sav.Generation >= 3)
        {
            Add("Cruce de caminos", "Ten Pokémon nacidos en otros tres juegos.", pokemon.Where(z => z.Version != sav.Version && !sav.Version.Contains(z.Version)).Select(z => z.Version).Distinct().Count(), 3);
            Add("Condecorado", "Ten un Pokémon con 10 cintas.", pokemon.Select(z => Journey.Estimate(z, null).Got).DefaultIfEmpty().Max(), 10);
        }
        if (sav.Generation >= 4)
            Add("Veterano", "Ten un Pokémon que venga de una generación anterior.", pokemon.Count(z => z.Generation < sav.Generation), 1);
        Add("Diez horas", "Juega 10 horas.", p.Hours, 10);
        Add("Cien horas", "Juega 100 horas.", p.Hours, 100);
        return list;

        void Add(string title, string goal, int got, int total) => list.Add(new(title, goal, Math.Min(got, total), total));
    }

    private static int GetStarter(GameVersion version) => version.Generation switch
    {
        1 => 1,
        2 => 152,
        3 => GameVersion.FRLG.Contains(version) || version == GameVersion.FRLG ? 1 : GameVersion.CXD.Contains(version) ? 0 : 252,
        4 => GameVersion.HGSS.Contains(version) ? 152 : 387,
        5 => 495,
        6 => GameVersion.ORAS.Contains(version) ? 252 : 650,
        7 => GameVersion.Gen7b.Contains(version) ? 1 : 722,
        8 => GameVersion.BDSP.Contains(version) ? 387 : version == GameVersion.PLA ? 0 : 810,
        9 => version == GameVersion.ZA ? 0 : 906,
        _ => 0,
    };
}
