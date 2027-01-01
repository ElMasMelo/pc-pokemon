using PKHeX.Core;
using static PKHeX.Core.GameVersion;

namespace PcPokemon.Engine;

public enum GoalKind { League, Contest, Battle, Care }

/// <param name="Got">Cuánto lleva según sus cintas; null si el juego no deja marca y solo el jugador sabe si lo hizo.</param>
/// <param name="Can">Si esta especie puede intentarlo; null = todas.</param>
public sealed record Goal(string Name, string How, GoalKind Kind, int Total = 1, Func<PKM, int>? Got = null, Func<PKM, bool>? Can = null);

/// <param name="Version">Juego del grupo con el que se comprueba si puede entrar.</param>
public sealed record Stage(string Title, GameVersion Version, IReadOnlyList<GameVersion> Games, IReadOnlyList<Goal> Goals, string? Note = null)
{
    /// <summary>Partida vacía: solo se usa para preguntar a <see cref="TransferRules"/>.</summary>
    public SaveFile Blank => field ??= Version switch
    {
        Stadium => new SAV1Stadium(),
        Stadium2 => new SAV2Stadium(),
        XD => new SAV3XD(),
        _ => BlankSaveFile.Get(Version, "PC"),
    };
}

public enum StepState { Back, Here, Ahead, Unofficial, Closed }

/// <param name="Reason">Por qué está cerrado.</param>
public sealed record JourneyStep(Stage Stage, StepState State, string? Reason, IReadOnlyList<(Goal Goal, int Got)> Goals);

/// <summary>Qué puede conseguir un Pokémon a lo largo de todos los juegos, y en qué orden pasar por ellos.</summary>
public static class Journey
{
    private static Goal Ribbon(string name, string how, GoalKind kind, Func<PKM, bool> has, Func<PKM, bool>? can = null) => new(name, how, kind, 1, z => has(z) ? 1 : 0, can);

    // Lo que se repite en varios juegos: la cinta es la misma, así que basta conseguirla una vez.
    private static readonly Goal Effort = Ribbon("Cinta Esfuerzo", "Súbele los EV al máximo (510) y habla con quien premia el esfuerzo.", GoalKind.Care, z => z is IRibbonSetCommon3 { RibbonEffort: true });
    private static readonly Goal Footprint = Ribbon("Cinta Huella", "Amistad al máximo, o 30 niveles ganados desde que lo encontraste según el juego, y habla con quien estudia las huellas.", GoalKind.Care, z => z is IRibbonSetCommon4 { RibbonFootprint: true });
    private static readonly Goal Friends = Ribbon("Cinta Amistad", "Dale todo el cariño posible y enséñaselo a quien premia la amistad.", GoalKind.Care, z => z is IRibbonSetCommon6 { RibbonBestFriends: true });
    private static readonly Goal Daily = new("Cintas de los siete días", "Una por cada día de la semana: Alerta, Impacto, Abatimiento, Descuido, Relax, Cabezada y Sonrisa.", GoalKind.Care, 7,
        z => z is IRibbonSetCommon4 r ? Count(r.RibbonAlert, r.RibbonShock, r.RibbonDowncast, r.RibbonCareless, r.RibbonRelax, r.RibbonSnooze, r.RibbonSmile) : 0);
    private static readonly Goal Bought = new("Cintas Maravilla, Realeza y Realeza Maravilla", "Se compran por 10 000, 100 000 y 999 999.", GoalKind.Care, 3,
        z => z is IRibbonSetCommon4 r ? Count(r.RibbonGorgeous, r.RibbonRoyal, r.RibbonGorgeousRoyal) : 0);
    private static readonly Goal Sinnoh = Ribbon("Campeón de Sinnoh", "Gana la Liga Pokémon con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon4 { RibbonChampionSinnoh: true });
    private static readonly Goal Masters = new("Concursos de rango experto", "Gana el rango máximo de Carisma, Belleza, Dulzura, Ingenio y Dureza.", GoalKind.Contest, 5,
        z => z is IRibbonSetCommon6 r ? Count(r.RibbonMasterCoolness, r.RibbonMasterBeauty, r.RibbonMasterCuteness, r.RibbonMasterCleverness, r.RibbonMasterToughness) : 0);
    private static readonly Goal Star = Ribbon("Estelar de Concursos", "Llega sola al ganar los cinco concursos de rango experto.", GoalKind.Contest, z => z is IRibbonSetCommon6 { RibbonContestStar: true });
    private static readonly Goal Maison = new("Figura y As del Combate", "Llévalo en el equipo en la Mansión Batalla: vence a una dama a los 20 combates y, en modo súper, a los 50.", GoalKind.Battle, 2,
        z => z is IRibbonSetCommon6 r ? Count(r.RibbonBattlerSkillful, r.RibbonBattlerExpert) : 0, CanFight);
    private static readonly Goal Tower = Ribbon("Maestro de la Torre", "Supera la Torre Batalla hasta vencer a su líder en el rango más alto.", GoalKind.Battle, z => z is IRibbonSetCommon8 { RibbonTowerMaster: true });

    private static Goal Untracked(string name, string how) => new(name, how, GoalKind.League);

    /// <summary>En orden de viaje. Los de Switch se pueden visitar en cualquier orden, salvo Z-A, que va al final.</summary>
    public static readonly IReadOnlyList<Stage> Stages =
    [
        new("Rojo, Azul y Amarillo", RD, [RD, BU, GN, YW], [Untracked("Liga de Kanto", "Entra con él en el Salón de la Fama.")]),
        new("Pokémon Stadium", Stadium, [Stadium, StadiumJ], [Untracked("Castillo de los Líderes", "Supera a los líderes, al Alto Mando y al campeón con él en el equipo.")]),
        new("Oro, Plata y Cristal", C, [GD, SI, C], [Untracked("Liga de Johto", "Entra con él en el Salón de la Fama."), Untracked("Rojo, en el Monte Plateado", "Consigue las 16 medallas y véncelo.")]),
        new("Pokémon Stadium 2", Stadium2, [Stadium2], [Untracked("Castillo de los Líderes 2", "Supera a los líderes de Johto y de Kanto con él en el equipo.")]),
        new("Rubí, Zafiro y Esmeralda", E, [R, S, E],
        [
            Ribbon("Campeón", "Gana la Liga de Hoenn con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon3 { RibbonChampionG3: true }),
            new("Concursos de Hoenn", "Cinco categorías con cuatro rangos cada una: normal, alto, avanzado y experto.", GoalKind.Contest, 20, GetContests3),
            Ribbon("Cinta Artista", "Gana un concurso de rango experto con puntuación muy alta y deja que lo pinten para el museo.", GoalKind.Contest, z => z is IRibbonSetCommon3 { RibbonArtist: true }),
            new("Cintas Ganador y Victoria", "Completa el desafío de la Torre Batalla en nivel 50 y en nivel abierto. La primera exige que no pase del nivel 50.", GoalKind.Battle, 2, GetTower3, CanFight),
            Effort,
        ], "Hazlo antes de que pase del nivel 50: después ya no puede ganar la cinta Ganador."),
        new("Rojo Fuego y Verde Hoja", FR, [FR, LG], [Untracked("Liga de Kanto (Rojo Fuego)", "Da la misma cinta Campeón que Hoenn, así que no queda marca de cuál ganó.")]),
        new("Colosseum y XD", XD, [COLO, XD],
        [
            Ribbon("Cinta Planeta", "Supera los 100 combates del Monte Batalla sin cambiar de equipo.", GoalKind.Battle, z => z is IRibbonSetEvent3 { RibbonEarth: true }),
            Ribbon("Cinta Nacional", "Purifica a este Pokémon oscuro.", GoalKind.Care, z => z is IRibbonSetEvent3 { RibbonNational: true }, z => z is IShadowCapture { ShadowID: not 0 } or IRibbonSetEvent3 { RibbonNational: true }),
        ]),
        new("Diamante, Perla y Platino", Pt, [D, P, Pt],
        [
            Sinnoh,
            new("Superconcursos de Sinnoh", "Cinco categorías con cuatro rangos cada una.", GoalKind.Contest, 20, GetContests4, z => RibbonRules.IsAllowedContest4(z.Species, z.Form)),
            new("Cintas de Habilidad", "Torre Batalla: 21 y 49 victorias seguidas en individual, y 50 en doble, múltiple y cooperativo.", GoalKind.Battle, 5, GetTower4, CanFight),
            Daily, Bought, Footprint, Effort,
        ], "La cinta Habilidad Mundial exigía el Wi-Fi de Nintendo, que ya no existe: por eso no se cuenta."),
        new("HeartGold y SoulSilver", HG, [HG, SS],
        [
            Ribbon("Cinta Leyenda", "Vence a Rojo en la cima del Monte Plateado con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon4 { RibbonLegend: true }),
            Untracked("Liga de Johto (HeartGold)", "Aquí la Liga no da cinta."),
            Daily, Effort,
        ]),
        new("Negro y Blanco", B, [B, W], [Untracked("Liga de Teselia", "Aquí la Liga no da cinta.")]),
        new("Negro 2 y Blanco 2", B2, [B2, W2], [Untracked("Liga de Teselia (segunda parte)", "Aquí la Liga no da cinta.")]),
        new("X e Y", X, [X, Y],
        [
            Ribbon("Campeón de Kalos", "Gana la Liga Pokémon con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon6 { RibbonChampionKalos: true }),
            Maison,
            Ribbon("Cinta Ejercicio", "Completa todo el Superentrenamiento, incluido el secreto.", GoalKind.Care, z => z is IRibbonSetCommon6 { RibbonTraining: true }),
            Friends, Daily, Footprint, Effort,
        ], "Las cintas de concursos y de Torre Batalla anteriores se convierten aquí en las de Recuerdo. Serán doradas solo si las trae todas."),
        new("Rubí Omega y Zafiro Alfa", OR, [OR, AS],
        [
            Ribbon("Campeón de Hoenn", "Gana la Liga Pokémon con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon6 { RibbonChampionG6Hoenn: true }),
            Masters, Star, Maison, Bought, Daily, Footprint, Friends, Effort,
        ]),
        new("Sol, Luna, Ultrasol y Ultraluna", US, [SN, MN, US, UM],
        [
            Ribbon("Campeón de Alola", "Gana la Liga Pokémon con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon7 { RibbonChampionAlola: true }),
            Ribbon("Maestro Battle Royale", "Gana un Battle Royale de rango maestro.", GoalKind.Battle, z => z is IRibbonSetCommon7 { RibbonBattleRoyale: true }, CanFight),
            new("As y Maestro del Árbol", "Árbol de Combate: vence a Rojo o Azul en modo normal y en modo súper.", GoalKind.Battle, 2, z => z is IRibbonSetCommon7 r ? Count(r.RibbonBattleTreeGreat, r.RibbonBattleTreeMaster) : 0, CanFight),
            Friends, Footprint, Effort,
        ]),
        new("Let's Go, Pikachu! y Eevee!", GP, [GP, GE], [Untracked("Liga de Kanto (Let's Go)", "Entra con él en el Salón de la Fama.")]),
        new("Espada y Escudo", SW, [SW, SH],
        [
            Ribbon("Campeón de Galar", "Gana la Copa del Campeón con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon8 { RibbonChampionGalar: true }),
            Tower, Friends, Effort,
        ], "La cinta Rango Maestro exige combates en línea, que un emulador no tiene: por eso no se cuenta."),
        new("Diamante Brillante y Perla Reluciente", BD, [BD, SP],
        [
            Sinnoh, Masters, Star,
            Ribbon("Estrella Rutilante", "Con la cinta Estelar de Concursos ya puesta, gana el concurso Rutilante.", GoalKind.Contest, z => z is IRibbonSetCommon8 { RibbonTwinklingStar: true }),
            Tower, Daily, Bought, Footprint, Friends, Effort,
        ]),
        new("Leyendas: Arceus", PLA, [PLA], [Ribbon("Cinta Hisui", "Hazle fotos en el estudio de fotografía de Villa Jubileo.", GoalKind.Care, z => z is IRibbonSetCommon8 { RibbonHisui: true })]),
        new("Escarlata y Púrpura", SL, [SL, VL],
        [
            Ribbon("Campeón de Paldea", "Gana la Liga o, si ya la superaste, el Torneo de la Academia.", GoalKind.League, z => z is IRibbonSetCommon9 { RibbonChampionPaldea: true }),
            Friends, Effort,
        ]),
        new("Leyendas: Z-A", ZA, [ZA], [Untracked("Royale Z-A", "Llega al final del Royale con él en el equipo.")], "No da cintas y de aquí ya no se vuelve a otro juego: déjalo para el final."),
    ];

    private static int Count(params ReadOnlySpan<bool> flags)
    {
        int n = 0;
        foreach (bool flag in flags)
            n += flag ? 1 : 0;
        return n;
    }

    private static bool CanFight(PKM pk) => RibbonRules.IsAllowedBattleFrontier(pk.Species);

    private static int GetContests3(PKM pk) => pk switch
    {
        IRibbonSetOnly3 r => r.RibbonCountG3Cool + r.RibbonCountG3Beauty + r.RibbonCountG3Cute + r.RibbonCountG3Smart + r.RibbonCountG3Tough,
        IRibbonSetUnique4 r => Count(r.RibbonG3Cool, r.RibbonG3CoolSuper, r.RibbonG3CoolHyper, r.RibbonG3CoolMaster, r.RibbonG3Beauty, r.RibbonG3BeautySuper, r.RibbonG3BeautyHyper, r.RibbonG3BeautyMaster,
            r.RibbonG3Cute, r.RibbonG3CuteSuper, r.RibbonG3CuteHyper, r.RibbonG3CuteMaster, r.RibbonG3Smart, r.RibbonG3SmartSuper, r.RibbonG3SmartHyper, r.RibbonG3SmartMaster,
            r.RibbonG3Tough, r.RibbonG3ToughSuper, r.RibbonG3ToughHyper, r.RibbonG3ToughMaster),
        // shortcut: desde Gen 6 solo queda la suma de las dos regiones y se reparte primero a Hoenn, hasta que se guarde el recuento previo en el pasaporte
        IRibbonSetMemory6 r when pk.Generation == 3 => Math.Min(20, (int)r.RibbonCountMemoryContest),
        _ => 0,
    };

    private static int GetContests4(PKM pk) => pk switch
    {
        IRibbonSetUnique4 r => Count(r.RibbonG4Cool, r.RibbonG4CoolGreat, r.RibbonG4CoolUltra, r.RibbonG4CoolMaster, r.RibbonG4Beauty, r.RibbonG4BeautyGreat, r.RibbonG4BeautyUltra, r.RibbonG4BeautyMaster,
            r.RibbonG4Cute, r.RibbonG4CuteGreat, r.RibbonG4CuteUltra, r.RibbonG4CuteMaster, r.RibbonG4Smart, r.RibbonG4SmartGreat, r.RibbonG4SmartUltra, r.RibbonG4SmartMaster,
            r.RibbonG4Tough, r.RibbonG4ToughGreat, r.RibbonG4ToughUltra, r.RibbonG4ToughMaster),
        IRibbonSetMemory6 r => r.RibbonCountMemoryContest - GetContests3(pk),
        _ => 0,
    };

    private static int GetTower3(PKM pk) => pk switch
    {
        IRibbonSetUnique3 r => Count(r.RibbonWinning, r.RibbonVictory),
        IRibbonSetMemory6 r when pk.Generation == 3 => Math.Min(2, (int)r.RibbonCountMemoryBattle),
        _ => 0,
    };

    private static int GetTower4(PKM pk) => pk switch
    {
        IRibbonSetUnique4 r => Count(r.RibbonAbility, r.RibbonAbilityGreat, r.RibbonAbilityDouble, r.RibbonAbilityMulti, r.RibbonAbilityPair),
        IRibbonSetMemory6 r => Math.Min(5, r.RibbonCountMemoryBattle - GetTower3(pk)),
        _ => 0,
    };

    /// <summary>Ruta exacta: pregunta a las mismas reglas que usa el traspaso.</summary>
    /// <param name="kind">Solo ese tipo de objetivo; null = todos.</param>
    public static IReadOnlyList<JourneyStep> Plan(PKM pk, GoalKind? kind)
    {
        var traveller = pk.Clone();
        if (traveller.Format != 1) // en Gen 1 ese byte es el ratio de captura
            traveller.HeldItem = 0; // el objeto se puede quitar en cualquier momento: no decide la ruta
        var steps = new List<JourneyStep>();
        var seen = new HashSet<Goal>();
        foreach (var stage in Stages)
        {
            var goals = stage.Goals.Where(z => (kind is null || z.Kind == kind) && (z.Can is null || z.Can(pk)) && !seen.Contains(z)).ToList();
            if (goals.Count == 0)
                continue;
            var (state, reason) = GetState(traveller, stage.Blank);
            if (state != StepState.Closed)
                seen.UnionWith(goals); // lo repetido se propone en el primer juego donde se puede
            steps.Add(new(stage, state, reason, [.. goals.Select(z => (z, z.Got?.Invoke(pk) ?? 0))]));
        }
        return steps;
    }

    /// <summary>El primer juego de la ruta oficial donde queda algo por hacer, solo con lo pendiente.</summary>
    /// <param name="isDone">Lo que el jugador marcó a mano.</param>
    public static JourneyStep? GetNext(IEnumerable<JourneyStep> plan, Func<Goal, bool> isDone) => plan
        .Where(z => z.State is StepState.Back or StepState.Here or StepState.Ahead)
        .Select(z => z with { Goals = [.. z.Goals.Where(g => g.Got < g.Goal.Total && !isDone(g.Goal))] })
        .FirstOrDefault(z => z.Goals.Count != 0);

    private static (StepState, string?) GetState(PKM pk, SaveFile dest)
    {
        if (pk.GetType() == dest.PKMType && dest.Personal.IsPresentInGame(pk.Species, pk.Form))
            return (StepState.Here, null);
        var check = TransferRules.Check(pk, dest);
        if (!check.Allowed)
            return (StepState.Closed, check.Error);
        if (IsUnofficial(pk, dest))
            return (StepState.Unofficial, null);
        return (dest.Generation < pk.Format ? StepState.Back : StepState.Ahead, null);
    }

    internal static bool IsUnofficial(PKM pk, SaveFile dest) => (pk.Format <= 2 && dest.Generation is >= 3 and < 7) || (pk.Format == 3 && dest.Generation <= 2);

    /// <summary>Cintas que tiene y las que podría reunir por ruta oficial, contando que aún pueda volver a su generación de origen, para ordenar a muchos Pokémon de una vez.</summary>
    public static (int Got, int Possible) Estimate(PKM pk, GoalKind? kind)
    {
        // shortcut: no comprueba si sus movimientos le dejan volver; la ruta exacta la da Plan
        int got = 0, possible = 0;
        foreach (var goal in Stages.SelectMany(z => z.Goals).Distinct())
        {
            if (goal.Got is null || (kind is not null && goal.Kind != kind) || (goal.Can is not null && !goal.Can(pk)))
                continue;
            int have = goal.Got(pk);
            got += have;
            possible += Stages.Any(z => z.Goals.Contains(goal) && IsAhead(pk, z.Blank)) ? goal.Total : have;
        }
        return (got, possible);
    }

    private static bool IsAhead(PKM pk, SaveFile dest)
    {
        if (!dest.Personal.IsPresentInGame(pk.Species, pk.Form) || IsUnofficial(pk, dest))
            return false;
        if (pk.GetType() == dest.PKMType)
            return true;
        if (dest.Context == EntityContext.Gen7b || pk.Context == EntityContext.Gen9a)
            return false;
        return dest.Generation >= (pk.Format <= 2 ? 1 : pk.Generation);
    }
}
