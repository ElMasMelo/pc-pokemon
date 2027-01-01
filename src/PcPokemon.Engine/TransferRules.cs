using PKHeX.Core;

namespace PcPokemon.Engine;

/// <param name="Pokemon">Convertido al formato destino, o null si está bloqueado.</param>
/// <param name="Error">Motivo del bloqueo.</param>
/// <param name="Warnings">Avisos que el usuario debe aceptar.</param>
public sealed record TransferCheck(PKM? Pokemon, string? Error, IReadOnlyList<string> Warnings)
{
    public bool Allowed => Pokemon is not null;
    public static TransferCheck Blocked(string reason) => new(null, reason, []);
}

/// <summary>Único lugar que decide si un Pokémon puede pasar a otra partida.</summary>
public static class TransferRules
{
    // RecentTrainerCache de PKHeX es global: la conversión no puede correr en paralelo.
    private static readonly Lock Gate = new();

    public static TransferCheck Check(PKM source, SaveFile dest)
    {
        lock (Gate)
            return CheckInternal(source, dest);
    }

    /// <summary>Motivo por el que un Pokémon no puede salir de su partida, vaya a donde vaya.</summary>
    public static string? GetLeaveError(PKM pk)
    {
        if (pk.Species == 0)
            return "La casilla está vacía.";
        if (!pk.Valid)
            return "Los datos de este Pokémon están dañados.";
        if (TradeRestrictions.IsUntradable(pk.Species, pk.Form, pk is IFormArgument f ? f.FormArgument : 0, pk.Format))
            return $"{GameInfo.Strings.Species[pk.Species]} no se puede intercambiar en esta forma.";
        if (TradeRestrictions.IsUntradableHeld(pk.Context, pk.HeldItem))
            return "Lleva un objeto que no se puede intercambiar.";
        return IsMail(pk) ? "Lleva una carta. Quítasela dentro del juego antes de pasarlo." : null;
    }

    private static TransferCheck CheckInternal(PKM source, SaveFile dest)
    {
        if (GetLeaveError(source) is { } leave)
            return TransferCheck.Blocked(leave);

        var strings = GameInfo.Strings;
        var name = strings.Species[source.Species];

        // Las conversiones de PKHeX parten del objeto recibido; se trabaja siempre sobre una copia.
        var pk = source.Clone();
        bool sameFormat = pk.GetType() == dest.PKMType;

        if (!dest.Personal.IsPresentInGame(pk.Species, pk.Form))
            return TransferCheck.Blocked($"{name} no existe en ese juego.");
        if (pk.IsEgg && !sameFormat)
            return TransferCheck.Blocked("Un huevo no puede pasar a otra generación. Primero hazlo nacer.");
        bool backward = IsBackwardWithoutRoute(pk, dest);
        if (backward || NeedsBridge(pk, dest))
        {
            var back = Return(pk, dest, name);
            if (back.Allowed || backward)
                return back;
        }

        var warnings = new List<string>();
        PKM result;
        if (NeedsBridge(pk, dest))
        {
            var bridged = Bridge(pk, dest, out var error);
            if (bridged is null)
                return TransferCheck.Blocked(error ?? "No se puede convertir a ese juego.");
            result = bridged;
            warnings.Add("Este paso nunca existió oficialmente: el Pokémon quedará marcado como ilegal.");
        }
        else
        {
            RecentTrainerCache.SetRecentTrainer(dest);
            if (!EntityConverter.TryMakePKMCompatible(pk, dest.BlankPKM, out var status, out result))
                return TransferCheck.Blocked(Describe(status, name));
            if (dest is ILangDeviantSave lang && !EntityConverter.IsCompatibleGB(result, lang.Japanese, pk.Japanese))
                return TransferCheck.Blocked(Describe(EntityConverterResult.IncompatibleLanguageGB, name));
            if (dest is SAV2 s2 && pk is GBPKM && s2.Korean != pk.Korean)
                return TransferCheck.Blocked("Las partidas coreanas de Oro/Plata solo intercambian entre ellas.");
        }

        Passport.RestoreRibbons(result, pk, dest);

        // PK1 guarda el objeto en el ratio de captura, así que ahí no se pierde.
        if (pk.HeldItem != 0 && result.HeldItem == 0 && result.Format != 1)
            return TransferCheck.Blocked("Su objeto no existe en ese juego y se perdería. Quítaselo antes de pasarlo.");

        int movesBefore = CountMoves(pk), movesAfter = CountMoves(result);
        if (movesAfter == 0)
            return TransferCheck.Blocked("Ninguno de sus movimientos existe en ese juego.");
        if (movesAfter < movesBefore)
        {
            // La Cápsula del Tiempo real rechaza estos Pokémon en vez de borrarles movimientos.
            if (pk.Format == 2 && result.Format == 1)
                return TransferCheck.Blocked("Conoce un movimiento que no existe en ese juego.");
            warnings.Add("Olvidará los movimientos que no existen en ese juego.");
        }

        var errata = dest.EvaluateCompatibility(result, "es");
        if (errata.Count != 0)
            return TransferCheck.Blocked(string.Join("\n", errata));

        if (warnings.Count == 0 && !new LegalityAnalysis(source).Valid)
            warnings.Add("PKHeX no lo reconoce como legal en su partida actual.");
        return new TransferCheck(result, null, warnings);
    }

    /// <summary>Era clásica: Game Boy, Color, Advance, Nintendo 64 y GameCube.</summary>
    private static bool IsClassic(byte generation) => generation <= 3;

    private static bool NeedsBridge(PKM pk, SaveFile dest) => (pk.Format <= 2 && dest.Generation is >= 3 and < 7)
                                                           || (pk.Format == 3 && dest.Generation <= 2);

    private static bool IsBackwardWithoutRoute(PKM pk, SaveFile dest)
    {
        if (IsClassic(pk.Format) && IsClassic(dest.Generation))
            return false;
        if (pk.GetType() == dest.PKMType)
            return false;
        // Let's Go solo recibe de Let's Go, y lo que entra a Leyendas Z-A ya no vuelve a juegos anteriores.
        if (dest.Context == EntityContext.Gen7b || pk.Context == EntityContext.Gen9a)
            return true;
        if (pk.Format >= 8 && dest.Generation >= 8)
            return false; // HOME permite moverse entre los juegos de Switch en ambos sentidos.
        return pk.Format > dest.Generation;
    }

    /// <summary>Vuelta a un juego anterior: solo si allí sigue siendo legal con todo lo que tiene ahora.</summary>
    private static TransferCheck Return(PKM pk, SaveFile dest, string name)
    {
        var strings = GameInfo.Strings;
        // En Gen 1 no hay objetos: lo que llevaba al salir sigue en su registro.
        bool keepsItem = pk.Format == 1;
        if (!keepsItem && pk.HeldItem != 0 && !(pk.Format >= 4 && dest.Generation >= 4 && dest.HeldItems.Contains((ushort)pk.HeldItem)))
            return TransferCheck.Blocked("Para volver a ese juego, quítale antes el objeto que lleva.");
        ushort[] moves = [pk.Move1, pk.Move2, pk.Move3, pk.Move4];
        if (Array.Find(moves, z => z > dest.MaxMoveID) is > 0 and var newer)
            return TransferCheck.Blocked($"Conoce {strings.Move[newer]}, que no existe en ese juego. Si lo olvida, podría volver.");

        var original = Passport.Find(pk, dest);
        if (original is null && (pk.Format < 3 || dest.Generation < 3))
            return TransferCheck.Blocked("Viene de una versión posterior y la app no tiene registro de que saliera de ahí.");
        var result = original ?? dest.BlankPKM;
        if (original is null)
        {
            pk.TransferPropertiesWithReflection(result);
            if (pk.Format >= 6 && result.Format <= 5)
                result.PID = pk.EncryptionConstant; // al subir a Gen 6 el PID pudo cambiar; el original quedó aquí
            if (!pk.IsNicknamed)
                result.ClearNickname(); // hasta Gen 4 los nombres van en mayúsculas
        }
        else
        {
            if (result.Species != pk.Species || result.Form != pk.Form)
                TradeService.ChangeSpecies(result, pk.Species, pk.Form);
            result.EXP = pk.EXP;
            result.SetMoves(moves);
            (result.Move1_PPUps, result.Move2_PPUps, result.Move3_PPUps, result.Move4_PPUps) = (pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps);
            if (pk.IsNicknamed && pk.Nickname != result.Nickname)
                (result.IsNicknamed, result.Nickname) = (true, pk.Nickname);
            if (pk.Format >= 3 && result.Format >= 3 && result is not PB7) // Game Boy cuenta los EVs de otra forma y Let's Go no los usa
                (result.EV_HP, result.EV_ATK, result.EV_DEF, result.EV_SPA, result.EV_SPD, result.EV_SPE) = (pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE);
        }
        if (!keepsItem && result.Format != 1) // en Gen 1 ese byte es el ratio de captura
            result.HeldItem = pk.HeldItem;
        result.HealPP();
        result.ResetPartyStats();
        bool rebuilt = original is null && !new LegalityAnalysis(result).Valid && RebuildMet(pk, result);
        result.RefreshChecksum();

        if (dest is ILangDeviantSave lang && !EntityConverter.IsCompatibleGB(result, lang.Japanese, result.Japanese))
            return TransferCheck.Blocked(Describe(EntityConverterResult.IncompatibleLanguageGB, name));
        var legality = new LegalityAnalysis(result);
        if (!legality.Valid)
        {
            int bad = Array.FindIndex(legality.Info.Moves, z => !z.Valid);
            return TransferCheck.Blocked(bad >= 0 && moves[bad] != 0 ? $"Conoce {strings.Move[moves[bad]]}, que {name} no puede aprender en ese juego. Si lo olvida, podría volver."
                : original is null ? "Viene de una versión posterior y allí no sería legal: sus datos son de un juego más nuevo."
                : "Ya tiene algo de una versión posterior que en ese juego no es legal.");
        }
        var errata = dest.EvaluateCompatibility(result, "es");
        return errata.Count != 0 ? TransferCheck.Blocked(string.Join("\n", errata))
            : new(result, null, ["Vuelve a un juego anterior con su nivel y sus movimientos. Las cintas que ganó en el juego más nuevo no existen allí: la app las anota y las recupera cuando regrese.",
                .. rebuilt ? ["El juego nuevo borró dónde se encontró. Se repone el lugar que corresponde a su origen."] : Array.Empty<string>()]);
    }

    /// <summary>Sin registro de la app: el origen sigue en sus datos (juego, entrenador, PID) y de ahí sale el encuentro que le corresponde.</summary>
    private static bool RebuildMet(PKM pk, PKM result)
    {
        var la = new LegalityAnalysis(pk);
        if (!la.Valid)
            return false;
        if (EncounterSuggestion.TryGetSuggestedTransferLocation(result) is not 0 and var transfer) // de GBA a DS: entró por el Parque Compi
        {
            (result.MetLocation, result.MetLevel) = (transfer, pk.MetLevel);
            return new LegalityAnalysis(result).Valid;
        }
        // Varios encuentros pueden encajar con lo que queda del original: vale el primero que allí resulte legal.
        foreach (var enc in EncounterGenerator.GetEncounters(pk, la.Info).Take(10))
        {
            if (result is PK4 p4 && enc is IGroundTypeTile tile)
                p4.GroundTile = tile.GroundTile.GetIndex();
            if (result is PK5 p5)
                (p5.HiddenAbility, p5.NSparkle) = (pk.AbilityNumber == 4, enc is EncounterStatic5N);
            bool egg = enc.IsEgg;
            result.MetLocation = egg ? EncounterSuggestion.GetSuggestedEggMetLocation(result) : ((ILocation)enc).Location;
            int min = egg ? EncounterSuggestion.GetSuggestedEncounterEggMetLevel(result) : enc.LevelMin;
            for (int level = min; level <= (egg ? min : Math.Min(enc.LevelMax, pk.CurrentLevel)); level++)
            {
                result.MetLevel = (byte)level;
                for (int bit = 0; bit < (result is G3PKM ? 2 : 1); bit++)
                {
                    if (result is G3PKM g3)
                        g3.AbilityBit = bit == 1; // en GBA la habilidad sale de este dato, no de su número
                    if (new LegalityAnalysis(result).Valid)
                        return true;
                }
            }
        }
        return false;
    }

    private static PKM? Bridge(PKM pk, SaveFile dest, out string? error)
    {
        PKM? mid;
        if (pk.Format == 3)
        {
            var pk3 = (PK3)EntityConverter.ConvertToType(pk, typeof(PK3), out _)!;
            mid = ClassicBridge.ToGen2(pk3, ((ILangDeviantSave)dest).Japanese, out error);
        }
        else
        {
            var pk2 = (PK2)EntityConverter.ConvertToType(pk, typeof(PK2), out _)!;
            if (pk.Format == 1)
                pk2.HeldItem = 0; // En Gen 1 no hay objetos; ese byte es el ratio de captura.
            mid = ClassicBridge.ToGen3(pk2, dest.Version, out error);
        }
        if (mid is null)
            return null;
        RecentTrainerCache.SetRecentTrainer(dest);
        var result = EntityConverter.ConvertToType(mid, dest.PKMType, out var status);
        if (result is null)
            error = Describe(status, GameInfo.Strings.Species[pk.Species]);
        return result;
    }

    private static int CountMoves(PKM pk) => Enumerable.Range(0, 4).Count(i => pk.GetMove(i) != 0);

    private static bool IsMail(PKM pk) => pk.Format switch
    {
        2 => pk.HeldItem is 0x9E or (>= 0xB5 and <= 0xBD),
        3 => SAV3.IsMail(pk.HeldItem),
        4 or 5 => pk.HeldItem is >= 137 and <= 148,
        _ => false,
    };

    private static string Describe(EntityConverterResult result, string name) => result switch
    {
        EntityConverterResult.IncompatibleSpecies => $"{name} no puede entrar a ese juego.",
        EntityConverterResult.IncompatibleForm => $"Esta forma de {name} no puede salir de su juego.",
        EntityConverterResult.IncompatibleLanguageGB => "Una partida es japonesa y la otra no: en Game Boy no se pueden mezclar.",
        _ => "No hay forma de pasar un Pokémon entre estos dos juegos.",
    };
}
