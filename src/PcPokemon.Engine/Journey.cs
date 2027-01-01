using PKHeX.Core;
using static PKHeX.Core.GameVersion;

namespace PcPokemon.Engine;

public enum GoalKind { League, Contest, Battle, Care }

/// <param name="Got">Cuánto lleva según sus cintas; null si el juego no deja marca y solo el jugador sabe si lo hizo.</param>
/// <param name="Can">Si esta especie puede intentarlo; null = todas.</param>
public sealed record Goal(string Name, string How, GoalKind Kind, int Total = 1, Func<PKM, int>? Got = null, Func<PKM, bool>? Can = null);

/// <param name="Years">Cuándo salieron: la ruta va en ese orden.</param>
/// <param name="Version">Juego del grupo con el que se comprueba si puede entrar.</param>
public sealed record Stage(string Title, string Years, GameVersion Version, IReadOnlyList<GameVersion> Games, IReadOnlyList<Goal> Goals, string? Note = null)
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
/// <param name="Marked">Para llegar hasta aquí dio el salto de Game Boy a GBA, que nunca fue oficial.</param>
public sealed record JourneyStep(Stage Stage, StepState State, string? Reason, bool Marked, IReadOnlyList<(Goal Goal, int Got)> Goals);

/// <summary>Qué puede conseguir un Pokémon a lo largo de todos los juegos, y en qué orden pasar por ellos.</summary>
public static class Journey
{
    private static Goal Ribbon(string name, string how, GoalKind kind, Func<PKM, bool> has, Func<PKM, bool>? can = null) => new(name, how, kind, 1, z => has(z) ? 1 : 0, can);

    // Lo que se repite en varios juegos: la cinta es la misma, así que basta conseguirla una vez. Solo cambia dónde la dan.
    private static Goal Effort(string where) => Ribbon("Cinta Esfuerzo", $"Súbele los puntos de esfuerzo al máximo (510 en total) y enséñaselo a quien los mira {where}.", GoalKind.Care, z => z is IRibbonSetCommon3 { RibbonEffort: true });
    private static Goal Footprint(string how) => Ribbon("Cinta Huella", how, GoalKind.Care, z => z is IRibbonSetCommon4 { RibbonFootprint: true });
    private static Goal Friends(string how) => Ribbon("Cinta Afecto o Amistad", how, GoalKind.Care, z => z is IRibbonSetCommon6 { RibbonBestFriends: true });
    private static Goal Daily(string where) => new("Cintas de los siete días", $"Ponlo primero en el equipo. {where} Lunes, Alerta; martes, Impacto; miércoles, Abatimiento; jueves, Descuido; viernes, Relax; sábado, Cabezada; domingo, Sonrisa.", GoalKind.Care, 7,
        z => z is IRibbonSetCommon4 r ? Count(r.RibbonAlert, r.RibbonShock, r.RibbonDowncast, r.RibbonCareless, r.RibbonRelax, r.RibbonSnooze, r.RibbonSmile) : 0);
    private static Goal Bought(string where) => new("Cintas Maravilla, Realeza y Realeza Maravilla", $"Se compran {where} por 10 000, 100 000 y 999 999.", GoalKind.Care, 3,
        z => z is IRibbonSetCommon4 r ? Count(r.RibbonGorgeous, r.RibbonRoyal, r.RibbonGorgeousRoyal) : 0);
    private static Goal Champion(string region) => Ribbon("Cinta Campeón", $"Gana la Liga Pokémon de {region} con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon3 { RibbonChampionG3: true });
    private static Goal Masters(string how) => new("Cintas Estrella de los cinco concursos", how, GoalKind.Contest, 5,
        z => z is IRibbonSetCommon6 r ? Count(r.RibbonMasterCoolness, r.RibbonMasterBeauty, r.RibbonMasterCuteness, r.RibbonMasterCleverness, r.RibbonMasterToughness) : 0);
    private static Goal Ability(string tower) => new("Cintas Habilidad", $"{tower}: en individual, vence al Amo Torre en los combates 21 y 49. Las otras tres piden llegar a 50 victorias seguidas en doble, en múltiple y en múltiple con otra consola.", GoalKind.Battle, 5, GetTower4, CanFight);
    private static Goal Maison(string where) => new("Cintas Figura y As del Combate", $"Mansión Batalla, {where}: vence a una dama en el combate 20 y, en modo súper, en el combate 50.", GoalKind.Battle, 2,
        z => z is IRibbonSetCommon6 r ? Count(r.RibbonBattlerSkillful, r.RibbonBattlerExpert) : 0, CanFight);
    private static Goal Tower(string how) => Ribbon("Cinta Maestro de la Torre", how, GoalKind.Battle, z => z is IRibbonSetCommon8 { RibbonTowerMaster: true });
    private static readonly Goal Sinnoh = Ribbon("Cinta Campeón de Sinnoh", "Gana la Liga Pokémon de Sinnoh con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon4 { RibbonChampionSinnoh: true });
    private static readonly Goal Star = Ribbon("Cinta Estelar de los Concursos", "Llega sola al reunir las cinco cintas Estrella.", GoalKind.Contest, z => z is IRibbonSetCommon6 { RibbonContestStar: true });

    private static Goal Untracked(string name, string how) => new(name, how, GoalKind.League);

    /// <summary>En orden de salida. Dónde se da cada cinta: wikidex.net/wiki/Cinta.</summary>
    public static readonly IReadOnlyList<Stage> Stages =
    [
        new("Rojo, Azul y Amarillo", "1996 a 1998", RD, [RD, BU, GN, YW], [Untracked("Liga de Kanto", "Entra con él en el Salón de la Fama.")], "Aquí aún no había cintas: es para que su historia empiece por el principio."),
        new("Pokémon Stadium", "1998 a 2000", Stadium, [Stadium, StadiumJ], [Untracked("Castillo de los Líderes", "Supera a los líderes, al Alto Mando y al campeón con él en el equipo.")]),
        new("Oro, Plata y Cristal", "1999 y 2000", C, [GD, SI, C], [Untracked("Liga de Johto", "Entra con él en el Salón de la Fama."), Untracked("Rojo, en el Monte Plateado", "Consigue las 16 medallas y véncelo.")], "Aquí aún no había cintas."),
        new("Pokémon Stadium 2", "2000", Stadium2, [Stadium2], [Untracked("Castillo de los Líderes 2", "Supera a los líderes de Johto y de Kanto con él en el equipo.")]),
        new("Rubí, Zafiro y Esmeralda", "2002 a 2004", E, [R, S, E],
        [
            Champion("Hoenn"),
            new("Cintas de concurso de Hoenn", "Gana los cuatro niveles (normal, alto, avanzado y experto) de Carisma, Belleza, Dulzura, Ingenio y Dureza. En Esmeralda todos están en Ciudad Calagua; en Rubí y Zafiro, en Pueblo Verdegal, Pueblo Pardal, Ciudad Portual y Ciudad Calagua. Dale antes Pokécubos para subir esa cualidad.", GoalKind.Contest, 20, GetContests3),
            Ribbon("Cinta Artista", "Gana un concurso de nivel experto en Ciudad Calagua con muy buena puntuación y acepta que cuelguen su cuadro en el museo.", GoalKind.Contest, z => z is IRibbonSetCommon3 { RibbonArtist: true }),
            new("Cintas Ganador y Victoria", "Torre Batalla: supera una racha de 56 combates, una vez en nivel 50 y otra en nivel 100 o abierto.", GoalKind.Battle, 2, GetTower3, CanFight),
            Effort("en el mercado de Ciudad Portual"),
        ], "Haz la cinta Ganador antes de que pase del nivel 50: después ya no puede entrar a ese desafío. Si ya pasó, al llevarlo allí marca «Que entre a nivel 50»."),
        new("Rojo Fuego y Verde Hoja", "2004", FR, [FR, LG], [Champion("Kanto")], "Es la misma cinta Campeón de Hoenn: si ya la tiene, no hace falta repetirla."),
        new("Colosseum y XD", "2003 a 2005", XD, [COLO, XD],
        [
            Ribbon("Cinta Planeta", "Supera los 100 combates seguidos del Monte Batalla con él en el equipo.", GoalKind.Battle, z => z is IRibbonSetEvent3 { RibbonEarth: true }),
            Ribbon("Cinta Nacional", "Se la dan al purificarlo. Solo la consiguen los Pokémon oscuros de estos juegos.", GoalKind.Care, z => z is IRibbonSetEvent3 { RibbonNational: true }, z => z is IShadowCapture { ShadowID: not 0 } or IRibbonSetEvent3 { RibbonNational: true }),
        ]),
        new("Diamante, Perla y Platino", "2006 a 2008", Pt, [D, P, Pt],
        [
            Sinnoh,
            new("Cintas de superconcurso de Sinnoh", "Gana los cuatro niveles (normal, difícil, superior y experto) de Carisma, Belleza, Dulzura, Ingenio y Dureza en Ciudad Corazón. Dale antes pokochos para subir esa cualidad.", GoalKind.Contest, 20, GetContests4, z => RibbonRules.IsAllowedContest4(z.Species, z.Form)),
            Ability("Torre Batalla de Sinnoh"),
            Daily("Se la pides a Olga, en Ciudad Marina: una al día."),
            Bought("en el Sindicato de las Cintas"),
            Footprint("Con la amistad al máximo, llévaselo al doctor Pisada, en la casa de la playa de la Ruta 213."),
            Effort("en el mercado de Ciudad Marina"),
        ], "La cinta Habilidad Mundial exigía el Wi-Fi de Nintendo, que ya no existe: por eso no se cuenta."),
        new("HeartGold y SoulSilver", "2009", HG, [HG, SS],
        [
            Ribbon("Cinta Leyenda", "Vence a Rojo en la cima del Monte Plateado con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon4 { RibbonLegend: true }),
            Untracked("Liga de Johto (HeartGold)", "Aquí la Liga no da cinta."),
            Ability("Torre Batalla de Johto"),
            Daily("Te la da cada hermano de la semana, cuando ya los encontraste a todos: Luna (Ruta 40), Marta (Ruta 29), Miguel (Lago de la Furia), Josué (Ruta 36), Vicky (Ruta 32), Sabino (Ciudad Endrino) y Domingo (Ruta 37)."),
            Effort("en una casa de Ciudad Endrino"),
        ]),
        new("Negro y Blanco", "2010", B, [B, W], [Untracked("Liga de Teselia", "Aquí la Liga no da cinta.")], "En Teselia no se consiguen cintas."),
        new("Negro 2 y Blanco 2", "2012", B2, [B2, W2], [Untracked("Liga de Teselia (segunda parte)", "Aquí la Liga no da cinta.")], "En Teselia no se consiguen cintas."),
        new("X e Y", "2013", X, [X, Y],
        [
            Ribbon("Cinta Campeón de Kalos", "Gana la Liga Pokémon de Kalos con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon6 { RibbonChampionKalos: true }),
            Maison("en Ciudad Batik"),
            Ribbon("Cinta Ejercicio", "Consigue todas las medallas del Superentrenamiento, incluido el secreto, y enséñaselo al Criapokémon del Café Quintaesencia, en Ciudad Luminalia.", GoalKind.Care, z => z is IRibbonSetCommon6 { RibbonTraining: true }),
            Friends("Sube su cariño a cinco corazones en el Poké Recreo y habla con Clem en la Torre Prisma."),
            Daily("Te la da un turista en los hoteles: Petroglifo, Vánitas, Crómlech, Témpera, Mosaico, Relieve y otra vez Témpera, de lunes a domingo."),
            Footprint("Cuando haya subido 30 niveles desde que se encontró, habla con el chico de una casa de Ciudad Yantra."),
            Effort("en el Club de Fans de Pokémon de Ciudad Romantis"),
        ], "Al entrar aquí, las cintas de concurso y de Torre Batalla anteriores se convierten en las de Recuerdo. Serán doradas solo si las trae todas: consíguelas antes de pasar."),
        new("Rubí Omega y Zafiro Alfa", "2014", OR, [OR, AS],
        [
            Ribbon("Cinta Campeón de Hoenn", "Gana la Liga Pokémon de Hoenn con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon6 { RibbonChampionG6Hoenn: true }),
            Masters("Gana el nivel maestro de un Gran Concurso de Carisma, Belleza, Dulzura, Ingenio y Dureza."), Star,
            Maison("en el Resort Batalla"),
            Ribbon("Cinta Ejercicio", "Consigue todas las medallas del Superentrenamiento, incluido el secreto, y enséñaselo al karateka que está debajo del Centro Pokémon de Pueblo Azuliza.", GoalKind.Care, z => z is IRibbonSetCommon6 { RibbonTraining: true }),
            Friends("Sube su cariño a cinco corazones en el Poké Recreo y habla con la chica del apartamento 2 de Malvalona Hills, en Ciudad Malvalona."),
            Daily("Te la da la señorita de las cintas, en el apartamento 2 de Malvalona Hills: una por día y a todo el equipo."),
            Bought("en la tienda de cintas de Ciudad Malvalona"),
            Footprint("Cuando haya subido 30 niveles desde que se encontró, habla con el hombre de una cabaña del Resort Batalla."),
            Effort("en el mercado de Ciudad Portual"),
        ]),
        new("Sol, Luna, Ultrasol y Ultraluna", "2016 y 2017", US, [SN, MN, US, UM],
        [
            Ribbon("Cinta Campeón de Alola", "Gana la Liga Pokémon de Alola con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon7 { RibbonChampionAlola: true }),
            Ribbon("Cinta Maestro Battle Royale", "Gana un Battle Royale de rango maestro en el Estadio Royale.", GoalKind.Battle, z => z is IRibbonSetCommon7 { RibbonBattleRoyale: true }, CanFight),
            new("Cintas As y Maestro del Árbol", "Árbol de Combate: gana el combate 20 seguido en modo normal y el 50 en modo súper.", GoalKind.Battle, 2, z => z is IRibbonSetCommon7 r ? Count(r.RibbonBattleTreeGreat, r.RibbonBattleTreeMaster) : 0, CanFight),
            Friends("Sube su cariño a cinco corazones en el Poké Relax y habla con la chica del Centro Cultural de Ciudad Malíe."),
            Footprint("Enséñaselo al Criapokémon del Resort Hanohano."),
            Effort("en el Estadio Royale"),
        ]),
        new("Let's Go, Pikachu! y Eevee!", "2018", GP, [GP, GE], [Untracked("Liga de Kanto (Let's Go)", "Entra con él en el Salón de la Fama.")]),
        new("Espada y Escudo", "2019", SW, [SW, SH],
        [
            Ribbon("Cinta Campeón de Galar", "Gana la Liga de Galar o, si ya la ganaste, un torneo en el estadio de Ciudad Puntera con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon8 { RibbonChampionGalar: true }),
            Tower("Torre Batalla de Ciudad Puntera: vence a Lionel en el rango más alto con él en el equipo."),
            Friends("Con la amistad al máximo, ponlo primero y habla con el niño de la casa al este del estadio de Ciudad Artejo."),
            Effort("en una casa de Ciudad Artejo"),
        ], "La cinta Rango Maestro exige combates en línea, que un emulador no tiene: por eso no se cuenta."),
        new("Diamante Brillante y Perla Reluciente", "2021", BD, [BD, SP],
        [
            Sinnoh,
            Masters("Gana el nivel experto de una Gala Superconcurso de Carisma, Belleza, Dulzura, Ingenio y Dureza en Ciudad Corazón."), Star,
            Ribbon("Cinta Estrella Rutilante", "Con la cinta Estelar de los Concursos ya puesta, gana el concurso Brillante (o Reluciente) en Ciudad Corazón.", GoalKind.Contest, z => z is IRibbonSetCommon8 { RibbonTwinklingStar: true }),
            Tower("Torre Batalla de Sinnoh: vence a Jericor en la clase maestra, rango 10."),
            Daily("Se la pides a Olga, en Ciudad Marina: una al día."),
            Bought("en el Sindicato de las Cintas"),
            Footprint("Cuando haya subido 30 niveles desde que se encontró, llévaselo al doctor Pisada, en la casa de la playa de la Ruta 213."),
            Friends("Con la amistad al máximo, ponlo primero y habla con la chica del Club de Fans de Pokémon de Ciudad Corazón."),
            Effort("en el mercado de Ciudad Marina"),
        ]),
        new("Leyendas: Arceus", "2022", PLA, [PLA], [Ribbon("Cinta Hisui", "Hazle una foto en el estudio fotográfico de Villa Jubileo.", GoalKind.Care, z => z is IRibbonSetCommon8 { RibbonHisui: true })]),
        new("Escarlata y Púrpura", "2022", SL, [SL, VL],
        [
            Ribbon("Cinta Campeón de Paldea", "Gana la Liga de Paldea o, si ya la superaste, la Gran Pugna Académica con él en el equipo.", GoalKind.League, z => z is IRibbonSetCommon9 { RibbonChampionPaldea: true }),
            Friends("Con la amistad al máximo, enséñaselo a la chica de la plaza central de Ciudad Cántara."),
            Effort("en el parque de la plaza sur de Ciudad Leudal"),
        ]),
        new("Leyendas: Z-A", "2025", ZA, [ZA], [Untracked("Royale Z-A", "Llega al final del Royale con él en el equipo.")], "No da cintas y de aquí ya no se vuelve a otro juego: déjalo para el final."),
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

    /// <summary>Ruta en orden de salida de los juegos: pregunta a las mismas reglas que usa el traspaso.</summary>
    /// <param name="kind">Solo ese tipo de objetivo; null = todos.</param>
    /// <param name="officialOnly">No contar con el salto de Game Boy a GBA, que deja al Pokémon marcado como ilegal.</param>
    public static IReadOnlyList<JourneyStep> Plan(PKM pk, GoalKind? kind, bool officialOnly = false)
    {
        var traveller = pk.Clone();
        if (traveller.Format != 1) // en Gen 1 ese byte es el ratio de captura
            traveller.HeldItem = 0; // el objeto se puede quitar en cualquier momento: no decide la ruta
        var steps = new List<JourneyStep>();
        bool marked = false;
        foreach (var stage in Stages)
        {
            var goals = stage.Goals.Where(z => (kind is null || z.Kind == kind) && (z.Can is null || z.Can(pk))).ToList();
            if (!officialOnly && !marked && stage.Blank.Generation > traveller.Format && IsUnofficial(traveller, stage.Blank)
                && TransferRules.Check(traveller, stage.Blank).Pokemon is { } bridged)
                (traveller, marked) = (bridged, true); // desde aquí viaja convertido: los juegos siguientes lo reciben así
            if (goals.Count == 0)
                continue;
            var (state, reason) = GetState(traveller, stage.Blank);
            if (marked && state == StepState.Here)
                state = StepState.Ahead; // el de verdad sigue en Game Boy
            steps.Add(new(stage, state, reason, marked && state != StepState.Closed, [.. goals.Select(z => (z, z.Got?.Invoke(pk) ?? 0))]));
        }
        return steps;
    }

    /// <summary>El próximo juego de la ruta donde queda algo por hacer, solo con lo pendiente. Primero hacia adelante; volver atrás, solo cuando no queda más.</summary>
    /// <param name="isDone">Lo que el jugador marcó a mano.</param>
    public static JourneyStep? GetNext(IEnumerable<JourneyStep> plan, Func<Goal, bool> isDone) => plan
        .Where(z => z.State is StepState.Back or StepState.Here or StepState.Ahead)
        .OrderBy(z => z.State == StepState.Back)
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

    /// <summary>Cintas que tiene y las que podría reunir por la ruta en orden, contando que aún pueda volver a su generación de origen, para ordenar a muchos Pokémon de una vez.</summary>
    public static (int Got, int Possible) Estimate(PKM pk, GoalKind? kind)
    {
        // shortcut: no comprueba si sus movimientos le dejan volver; la ruta exacta la da Plan
        int got = 0, possible = 0;
        var open = Stages.Where(z => IsAhead(pk, z.Blank)).SelectMany(z => z.Goals).Select(z => z.Name).ToHashSet();
        foreach (var goal in Stages.SelectMany(z => z.Goals).DistinctBy(z => z.Name))
        {
            if (goal.Got is null || (kind is not null && goal.Kind != kind) || (goal.Can is not null && !goal.Can(pk)))
                continue;
            int have = goal.Got(pk);
            got += have;
            possible += open.Contains(goal.Name) ? goal.Total : have;
        }
        return (got, possible);
    }

    private static bool IsAhead(PKM pk, SaveFile dest)
    {
        if (!dest.Personal.IsPresentInGame(pk.Species, pk.Form))
            return false;
        if (pk.GetType() == dest.PKMType)
            return true;
        if (dest.Context == EntityContext.Gen7b || pk.Context == EntityContext.Gen9a)
            return false;
        return dest.Generation >= (pk.Format <= 2 ? 1 : Math.Max(pk.Generation, pk.Format >= 7 && pk.Generation <= 2 ? 7 : 3)); // de Game Boy por ruta oficial se entra en la séptima
    }
}
