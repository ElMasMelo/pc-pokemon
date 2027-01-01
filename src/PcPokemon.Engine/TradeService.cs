using PKHeX.Core;

namespace PcPokemon.Engine;

public readonly record struct Slot(bool Party, int Index);

public sealed record Evolution(ushort FromSpecies, byte FromForm, PKM Result);

/// <summary>Las partidas recibidas nunca se modifican: el resultado trae copias listas para guardar.</summary>
public sealed record TradeOutcome(SaveFile? Source, SaveFile? Dest, string? Error, IReadOnlyList<string> Warnings, IReadOnlyList<Evolution> Evolutions)
{
    public bool Success => Error is null;
    internal static TradeOutcome Fail(string error) => new(null, null, error, [], []);
}

public static class TradeService
{
    private const string NoFighters = "El equipo se quedaría sin ningún Pokémon que pueda combatir.";

    public static PKM Get(SaveFile sav, Slot slot) => slot.Party ? sav.GetPartySlotAtIndex(slot.Index) : sav.GetBoxSlotAtIndex(slot.Index);

    /// <summary>En Let's Go el equipo son punteros a la caja; se opera solo desde la caja.</summary>
    public static bool HasParty(SaveFile sav) => sav.HasParty && sav is not SAV7b;

    /// <summary>Mueve un Pokémon a una casilla vacía. No evoluciona.</summary>
    public static TradeOutcome Transfer(SaveFile source, Slot from, SaveFile dest, Slot to)
    {
        if (GetLockError(source, from) is { } locked)
            return TradeOutcome.Fail(locked);
        if (Get(dest, to).Species != 0 || GetLockError(dest, to) is not null)
            return TradeOutcome.Fail("Para traspasar, suéltalo en una casilla vacía.");

        var check = TransferRules.Check(Get(source, from), dest);
        if (!check.Allowed)
            return TradeOutcome.Fail(check.Error!);

        Passport.Save(Get(source, from), check.Pokemon!);
        var (a, b) = (source.Clone(), dest.Clone());
        Place(b, to, check.Pokemon!);
        Take(a, from);
        return Finish(source, a, dest, b, check.Warnings, []);
    }

    /// <summary>Saca un Pokémon hacia el banco, que lo guarda tal cual. El resultado solo trae la partida de origen.</summary>
    public static TradeOutcome Deposit(SaveFile source, Slot from)
    {
        if ((GetLockError(source, from) ?? TransferRules.GetLeaveError(Get(source, from))) is { } error)
            return TradeOutcome.Fail(error);
        var a = source.Clone();
        Take(a, from);
        return LosesParty(source, a) ? TradeOutcome.Fail(NoFighters) : new(a, null, null, [], []);
    }

    /// <summary>Trae un Pokémon del banco. El resultado solo trae la partida de destino.</summary>
    public static TradeOutcome Withdraw(PKM pk, SaveFile dest, Slot to)
    {
        if (Get(dest, to).Species != 0 || GetLockError(dest, to) is not null)
            return TradeOutcome.Fail("Para traspasar, suéltalo en una casilla vacía.");
        var check = TransferRules.Check(pk, dest);
        if (!check.Allowed)
            return TradeOutcome.Fail(check.Error!);
        Passport.Save(pk, check.Pokemon!);
        var b = dest.Clone();
        Place(b, to, check.Pokemon!);
        return new(null, b, null, check.Warnings, []);
    }

    private static void Place(SaveFile sav, Slot to, PKM pk)
    {
        if (to.Party)
            to = to with { Index = sav.PartyCount }; // El equipo no admite huecos.
        Set(sav, to, pk);
    }

    private static void Take(SaveFile sav, Slot from)
    {
        if (from.Party)
            sav.DeletePartySlot(from.Index);
        else
            sav.SetBoxSlotAtIndex(sav.BlankPKM, from.Index);
    }

    /// <summary>Intercambia dos Pokémon y aplica las evoluciones por intercambio.</summary>
    public static TradeOutcome Trade(SaveFile left, Slot leftSlot, SaveFile right, Slot rightSlot)
    {
        if ((GetLockError(left, leftSlot) ?? GetLockError(right, rightSlot)) is { } locked)
            return TradeOutcome.Fail(locked);

        var (pkL, pkR) = (Get(left, leftSlot), Get(right, rightSlot));
        if (pkL.Species == 0 || pkR.Species == 0)
            return TradeOutcome.Fail("Para intercambiar, suéltalo sobre otro Pokémon.");
        var toRight = TransferRules.Check(pkL, right);
        if (!toRight.Allowed)
            return TradeOutcome.Fail($"{Name(pkL)}: {toRight.Error}");
        var toLeft = TransferRules.Check(pkR, left);
        if (!toLeft.Allowed)
            return TradeOutcome.Fail($"{Name(pkR)}: {toLeft.Error}");

        Passport.Save(pkL, toRight.Pokemon!);
        Passport.Save(pkR, toLeft.Pokemon!);
        var evolutions = new List<Evolution>(2);
        Receive(toRight.Pokemon!, right, pkR, evolutions);
        Receive(toLeft.Pokemon!, left, pkL, evolutions);

        var (a, b) = (left.Clone(), right.Clone());
        Set(a, leftSlot, toLeft.Pokemon!);
        Set(b, rightSlot, toRight.Pokemon!);
        string[] warnings = [.. toRight.Warnings.Select(z => $"{Name(pkL)}: {z}"), .. toLeft.Warnings.Select(z => $"{Name(pkR)}: {z}")];
        return Finish(left, a, right, b, warnings, evolutions);
    }

    private static string Name(PKM pk) => GameInfo.Strings.Species[pk.Species];

    private static string? GetLockError(SaveFile sav, Slot slot) => !slot.Party && sav.IsBoxSlotOverwriteProtected(slot.Index)
        ? "El juego tiene bloqueada esa casilla (equipo de combate o Pokémon en uso)." : null;

    private static void Set(SaveFile sav, Slot slot, PKM pk)
    {
        if (slot.Party)
        {
            pk.ResetPartyStats();
            sav.SetPartySlotAtIndex(pk, slot.Index);
        }
        else
        {
            sav.SetBoxSlotAtIndex(pk, slot.Index);
        }
    }

    private static TradeOutcome Finish(SaveFile oldA, SaveFile a, SaveFile oldB, SaveFile b, IReadOnlyList<string> warnings, IReadOnlyList<Evolution> evolutions)
    {
        if (LosesParty(oldA, a) || LosesParty(oldB, b))
            return TradeOutcome.Fail(NoFighters);
        return new(a, b, null, warnings, evolutions);
    }

    private static bool LosesParty(SaveFile before, SaveFile after) => HasParty(before) && !before.IsPartyAllEggs() && after.IsPartyAllEggs();

    private static void Receive(PKM pk, SaveFile sav, PKM partner, List<Evolution> evolutions)
    {
        if (sav is SAV_STADIUM or SAV3RSBox or SAV4BR || pk.IsEgg)
            return; // Son almacenes: depositar ahí no es un intercambio.
        if (pk.Format is >= 2 and <= 5) // Desde Gen 6 lo hace UpdateHandler al escribir la casilla.
            pk.CurrentFriendship = pk.PersonalInfo.BaseFriendship;

        if (GetTradeEvolution(pk, sav, partner) is not { } evo)
            return;
        var (species, form) = (pk.Species, pk.Form);
        Evolve(pk, evo);
        evolutions.Add(new(species, form, pk));
    }

    private static EvolutionMethod? GetTradeEvolution(PKM pk, SaveFile sav, PKM partner)
    {
        if (HasEverstone(pk) && !(pk.Species == (int)Species.Kadabra && pk.Format >= 4))
            return null;
        foreach (var evo in EvolutionTree.GetEvolutionTree(sav.Context).Forward.GetForward(pk.Species, pk.Form).Span)
        {
            bool match = evo.Method switch
            {
                EvolutionType.Trade => GetGen2Item(pk, evo.Species) is var item && (item == 0 || item == pk.HeldItem),
                EvolutionType.TradeHeldItem => pk.HeldItem == evo.Argument,
                EvolutionType.TradeShelmetKarrablast => !HasEverstone(partner)
                    && (pk.Species, partner.Species) is ((int)Species.Shelmet, (int)Species.Karrablast) or ((int)Species.Karrablast, (int)Species.Shelmet),
                _ => false,
            };
            if (match && evo.Species != 0 && sav.Personal.IsPresentInGame(evo.Species, evo.GetDestinationForm(pk.Form)))
                return evo;
        }
        return null;
    }

    /// <summary>La tabla de Gen 2 de PKHeX no indica el objeto que exige cada evolución.</summary>
    private static int GetGen2Item(PKM pk, ushort evolved) => pk.Format != 2 ? 0 : (Species)evolved switch
    {
        Species.Politoed or Species.Slowking => 82, // Roca del Rey
        Species.Steelix or Species.Scizor => 143, // Revestimiento Metálico
        Species.Kingdra => 151, // Escama Dragón
        Species.Porygon2 => 172, // Mejora
        _ => 0,
    };

    private static bool HasEverstone(PKM pk) => pk.HeldItem != 0 && pk.HeldItem == pk.Format switch { 1 => -1, 2 => 112, 3 => 195, _ => 229 };

    private static void Evolve(PKM pk, EvolutionMethod evo)
    {
        bool consumesItem = evo.Method == EvolutionType.TradeHeldItem || GetGen2Item(pk, evo.Species) != 0;
        ChangeSpecies(pk, evo.Species, evo.GetDestinationForm(pk.Form));
        if (consumesItem)
            pk.HeldItem = 0;
        pk.ResetPartyStats();
        pk.RefreshChecksum();
    }

    internal static void ChangeSpecies(PKM pk, ushort species, byte form)
    {
        bool nicknamed = pk.IsNicknamed;
        int ability = pk.Format >= 3 ? pk.PersonalInfo is IPersonalAbility pi ? pi.GetIndexOfAbility(pk.Ability) : -1 : -1;
        pk.Species = species;
        pk.Form = form;
        if (ability >= 0 && pk is not G3PKM) // En Gen 3 la habilidad sale sola del bit guardado.
            pk.RefreshAbility(ability);
        if (!nicknamed)
            pk.ClearNickname();
    }
}
