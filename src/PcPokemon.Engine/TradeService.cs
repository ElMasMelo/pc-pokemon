using PKHeX.Core;

namespace PcPokemon.Engine;

public readonly record struct Slot(bool Party, int Index);

public sealed record Evolution(ushort FromSpecies, byte FromForm, PKM Result);

/// <summary>Las partidas recibidas nunca se modifican: el resultado trae copias listas para guardar.</summary>
public sealed record TradeOutcome(SaveFile? Source, SaveFile? Dest, string? Error, IReadOnlyList<string> Warnings, IReadOnlyList<Evolution> Evolutions)
{
    public bool Success => Error is null;
    /// <summary>Registros de nivel que cambian al guardar; ver <see cref="LevelLoan"/>.</summary>
    public IReadOnlyDictionary<string, Loan?> Loans { get; init; } = new Dictionary<string, Loan?>();
    internal static TradeOutcome Fail(string error) => new(null, null, error, [], []);
}

/// <summary>Resultado de mover varios: las partidas traen ya todos los que sí pudieron pasar.</summary>
public sealed record BatchOutcome(SaveFile? Source, SaveFile? Dest, IReadOnlyList<(Slot From, int To, PKM Pokemon)> Moved, IReadOnlyList<string> Rejected, IReadOnlyList<string> Warnings)
{
    public IReadOnlyDictionary<string, Loan?> Loans { get; init; } = new Dictionary<string, Loan?>();
}

public static class TradeService
{
    private const string NoFighters = "El equipo se quedaría sin ningún Pokémon que pueda combatir.";

    public static PKM Get(SaveFile sav, Slot slot) => slot.Party ? sav.GetPartySlotAtIndex(slot.Index) : sav.GetBoxSlotAtIndex(slot.Index);

    /// <summary>El Pokémon como sale de su partida: si estaba a nivel 50 temporal, ya con el suyo.</summary>
    public static PKM GetLeaving(SaveFile sav, Slot slot) => LevelLoan.Restore(Get(sav, slot));

    /// <summary>En Let's Go el equipo son punteros a la caja; se opera solo desde la caja.</summary>
    public static bool HasParty(SaveFile sav) => sav.HasParty && sav is not SAV7b;

    /// <summary>Mueve un Pokémon a una casilla vacía. No evoluciona.</summary>
    /// <param name="lower">Que entre a nivel 50 si tiene más.</param>
    public static TradeOutcome Transfer(SaveFile source, Slot from, SaveFile dest, Slot to, bool lower = false)
    {
        if (GetLockError(source, from) is { } locked)
            return TradeOutcome.Fail(locked);
        if (Get(dest, to).Species != 0 || GetLockError(dest, to) is not null)
            return TradeOutcome.Fail("Para traspasar, suéltalo en una casilla vacía.");

        var pk = GetLeaving(source, from);
        var (check, loan) = LevelLoan.Enter(pk, dest, lower);
        if (!check.Allowed)
            return TradeOutcome.Fail(check.Error!);

        Passport.Save(pk, check.Pokemon!);
        var (a, b) = (Copy(source), Copy(dest));
        Place(b, to, check.Pokemon!);
        Take(a, from);
        return Finish(source, a, dest, b, check.Warnings, []) with { Loans = GetLoans((pk, null), (check.Pokemon!, loan)) };
    }

    /// <summary>Saca un Pokémon hacia el banco, que lo guarda tal cual. El resultado solo trae la partida de origen.</summary>
    public static TradeOutcome Deposit(SaveFile source, Slot from, Bank bank)
    {
        var pk = GetLeaving(source, from);
        if ((GetLockError(source, from) ?? TransferRules.GetLeaveError(pk)) is { } error)
            return TradeOutcome.Fail(error);
        if (bank.Contains(BankItem.Of(pk)))
            return TradeOutcome.Fail(Bank.Repeated);
        var a = Copy(source);
        Take(a, from);
        return LosesParty(source, a) ? TradeOutcome.Fail(NoFighters) : new(a, null, null, [], []) { Loans = GetLoans((pk, null)) };
    }

    /// <summary>Trae un Pokémon del banco. El resultado solo trae la partida de destino.</summary>
    public static TradeOutcome Withdraw(PKM pk, SaveFile dest, Slot to, bool lower = false)
    {
        if (Get(dest, to).Species != 0 || GetLockError(dest, to) is not null)
            return TradeOutcome.Fail("Para traspasar, suéltalo en una casilla vacía.");
        var (check, loan) = LevelLoan.Enter(pk, dest, lower);
        if (!check.Allowed)
            return TradeOutcome.Fail(check.Error!);
        Passport.Save(pk, check.Pokemon!);
        var b = Copy(dest);
        Place(b, to, check.Pokemon!);
        return new(null, b, null, check.Warnings, []) { Loans = GetLoans((check.Pokemon!, loan)) };
    }

    /// <summary>Mueve varios de una vez a las primeras casillas libres. Los que no pueden pasar se quedan donde están.</summary>
    /// <param name="source">null si salen del banco.</param>
    /// <param name="dest">null si van al banco.</param>
    /// <param name="start">Casilla desde la que se busca sitio.</param>
    public static BatchOutcome MoveMany(SaveFile? source, Bank? bank, IEnumerable<Slot> slots, SaveFile? dest, int start, bool lower = false)
    {
        var moved = new List<(Slot From, int To, PKM Pokemon)>();
        int before = Count(source), held = Count(dest);
        List<string> rejected = [], warnings = [];
        var loans = new Dictionary<string, Loan?>();
        int next = start;
        // Al sacar uno del equipo los siguientes se corren: se empieza por el final.
        foreach (var slot in slots.OrderBy(z => z.Party).ThenBy(z => z.Party ? -z.Index : z.Index))
        {
            var pk = source is null ? bank!.Get(slot.Index)! : GetLeaving(source, slot);
            int to = dest is null ? bank!.GetFirstFree(next) : FindFree(dest, next);
            if (to < 0)
            {
                rejected.Add($"{Name(pk)}: no queda sitio en las cajas.");
                continue;
            }
            TradeOutcome result;
            try
            {
                result = dest is null ? moved.Exists(z => Bank.AreEqual(z.Pokemon, pk)) ? TradeOutcome.Fail(Bank.Repeated) : Deposit(source!, slot, bank!)
                    : source is null ? Withdraw(pk, dest, new(false, to), lower) : Transfer(source, slot, dest, new(false, to), lower);
            }
            catch (Exception ex) { result = TradeOutcome.Fail($"PKHeX no pudo convertirlo: {ex.Message}"); }
            if (!result.Success)
            {
                rejected.Add($"{Name(pk)}: {result.Error}");
                continue;
            }
            (source, dest) = (result.Source ?? source, result.Dest ?? dest);
            warnings.AddRange(result.Warnings.Select(z => $"{Name(pk)}: {z}"));
            foreach (var (key, loan) in result.Loans)
                loans[key] = loan;
            moved.Add((slot, to, pk));
            next = to + 1;
        }
        if ((source is not null && Count(source) != before - moved.Count) || (dest is not null && Count(dest) != held + moved.Count))
            throw new InvalidDataException("el recuento de Pokémon no coincide, así que no se movió nada.");
        return new(source, dest, moved, rejected, warnings) { Loans = loans };
    }

    /// <summary>En Stadium, Clone pierde lo colocado en las cajas hasta que la partida se escribe.</summary>
    private static SaveFile Copy(SaveFile sav)
    {
        if (sav is SAV_STADIUM)
            SaveBytes.Serialize(sav);
        return sav.Clone();
    }

    private static int Count(SaveFile? sav) => sav is null ? 0 : Collection.Read(sav).Count;

    private static int FindFree(SaveFile sav, int start)
    {
        for (int i = 0; i < sav.SlotCount; i++)
        {
            var slot = new Slot(false, (start + i) % sav.SlotCount);
            if (Get(sav, slot).Species == 0 && GetLockError(sav, slot) is null)
                return slot.Index;
        }
        return -1;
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
    public static TradeOutcome Trade(SaveFile left, Slot leftSlot, SaveFile right, Slot rightSlot, bool lower = false)
    {
        if ((GetLockError(left, leftSlot) ?? GetLockError(right, rightSlot)) is { } locked)
            return TradeOutcome.Fail(locked);

        var (pkL, pkR) = (GetLeaving(left, leftSlot), GetLeaving(right, rightSlot));
        if (pkL.Species == 0 || pkR.Species == 0)
            return TradeOutcome.Fail("Para intercambiar, suéltalo sobre otro Pokémon.");
        var (toRight, loanR) = LevelLoan.Enter(pkL, right, lower);
        if (!toRight.Allowed)
            return TradeOutcome.Fail($"{Name(pkL)}: {toRight.Error}");
        var (toLeft, loanL) = LevelLoan.Enter(pkR, left, lower);
        if (!toLeft.Allowed)
            return TradeOutcome.Fail($"{Name(pkR)}: {toLeft.Error}");

        Passport.Save(pkL, toRight.Pokemon!);
        Passport.Save(pkR, toLeft.Pokemon!);
        var evolutions = new List<Evolution>(2);
        Receive(toRight.Pokemon!, right, pkR, evolutions);
        Receive(toLeft.Pokemon!, left, pkL, evolutions);

        var (a, b) = (Copy(left), Copy(right));
        Set(a, leftSlot, toLeft.Pokemon!);
        Set(b, rightSlot, toRight.Pokemon!);
        string[] warnings = [.. toRight.Warnings.Select(z => $"{Name(pkL)}: {z}"), .. toLeft.Warnings.Select(z => $"{Name(pkR)}: {z}")];
        return Finish(left, a, right, b, warnings, evolutions) with { Loans = GetLoans((pkL, null), (pkR, null), (toRight.Pokemon!, loanR), (toLeft.Pokemon!, loanL)) };
    }

    /// <summary>El que sale cierra su registro; el que entra abre uno o borra el que hubiera quedado de otra vez.</summary>
    private static Dictionary<string, Loan?> GetLoans(params (PKM Pokemon, Loan? Loan)[] entries)
    {
        var all = LevelLoan.All();
        var result = new Dictionary<string, Loan?>();
        foreach (var (pk, loan) in entries)
        {
            var key = LevelLoan.KeyOf(pk);
            if (loan is not null || all.ContainsKey(key))
                result[key] = loan;
        }
        return result;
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

    internal static EvolutionMethod? GetTradeEvolution(PKM pk, SaveFile sav, PKM partner)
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
