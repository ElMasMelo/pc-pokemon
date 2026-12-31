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
        if (IsBackwardWithoutRoute(pk, dest))
            return TransferCheck.Blocked("Viene de una versión posterior: no puede pasar hacia atrás a este juego.");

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
