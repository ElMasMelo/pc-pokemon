using System.Text.Json;
using PKHeX.Core;

namespace PcPokemon.Engine;

/// <param name="Old">Movimiento que tenía con su nivel real.</param>
/// <param name="New">El que lo sustituye mientras está a nivel 50; 0 si el hueco quedó vacío.</param>
public sealed record LoanMove(ushort Old, ushort New, int PPUps);

/// <param name="Real">Experiencia que recupera al salir.</param>
/// <param name="Entered">Experiencia con la que entró.</param>
public sealed record Loan(ushort Species, byte Form, uint Real, uint Entered, LoanMove[] Moves);

/// <summary>
/// Nivel 50 temporal: el Pokémon entra bajado a un juego y la app recuerda el suyo para devolvérselo al sacarlo.
/// Nunca sube a nadie por encima del nivel que ya tenía.
/// </summary>
public static class LevelLoan
{
    public const byte Level = 50;
    private static readonly Lock Gate = new();

    /// <summary>Archivo privado de la app. Sin él no se puede bajar a nadie.</summary>
    public static string? Path { get; set; }

    // shortcut: en Game Boy dos Pokémon de la misma familia con iguales DVs y entrenador comparten registro; si pasara, añadir la casilla.
    public static string KeyOf(PKM pk) => $"{Passport.Key(pk)}.{pk.Extension}";

    public static Dictionary<string, Loan?> All()
    {
        lock (Gate)
            return File.Exists(Path) ? JsonSerializer.Deserialize<Dictionary<string, Loan?>>(File.ReadAllBytes(Path)) ?? [] : [];
    }

    /// <summary>Cómo está ahora cada registro, para poder volver atrás.</summary>
    internal static Dictionary<string, Loan?> Snapshot(IEnumerable<string> keys)
    {
        var all = All();
        return keys.Distinct().ToDictionary(z => z, all.GetValueOrDefault);
    }

    /// <summary>Guarda cada registro, o lo quita si es null.</summary>
    public static void Apply(IReadOnlyDictionary<string, Loan?> changes)
    {
        if (changes.Count == 0 || Path is null)
            return;
        lock (Gate)
        {
            var all = All();
            foreach (var (key, loan) in changes)
            {
                if (loan is null)
                    all.Remove(key);
                else
                    all[key] = loan;
            }
            File.WriteAllBytes(Path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(all));
            File.Move(Path + ".tmp", Path, true);
        }
    }

    /// <summary>El registro de este Pokémon, si entró bajado y sigue en ese juego.</summary>
    public static Loan? Find(PKM pk)
    {
        // Con menos experiencia que al entrar es una partida más vieja: ese nivel todavía no era suyo.
        if (pk.Species == 0 || !All().TryGetValue(KeyOf(pk), out var loan) || loan is null || pk.EXP < loan.Entered)
            return null;
        return (pk.Species, pk.Form) == (loan.Species, loan.Form)
            || EvolutionTree.GetEvolutionTree(pk.Context).IsSpeciesDerivedFrom(pk.Species, pk.Form, loan.Species, loan.Form) ? loan : null;
    }

    /// <summary>Nivel que recuperará al salir, o null si el que tiene ya es el suyo.</summary>
    public static byte? GetRealLevel(PKM pk) => Find(pk) is { } loan && loan.Real > pk.EXP ? Experience.GetLevel(loan.Real, pk.PersonalInfo.EXPGrowth) : null;

    /// <summary>El Pokémon tal como sale del juego: con su nivel real y los movimientos que dejó en espera.</summary>
    public static PKM Restore(PKM pk)
    {
        if (Find(pk) is not { } loan)
            return pk;
        var result = pk.Clone();
        if (loan.Real > pk.EXP)
            SetEXP(result, Math.Min(loan.Real, Experience.GetEXP(Experience.MaxLevel, pk.PersonalInfo.EXPGrowth))); // pudo llegar en un archivo importado
        result.RefreshChecksum();

        var full = result.Clone();
        foreach (var move in loan.Moves)
        {
            int slot = full.GetMoveIndex(move.New); // pudo cambiarlo de sitio; si ya no está, se respeta el que le enseñaste
            if (slot >= 0 && !full.HasMove(move.Old))
                SetMove(full, slot, move.Old, move.PPUps);
        }
        full.RefreshChecksum();
        return GetProblems(full).IsSubsetOf(GetProblems(result)) ? full : result;
    }

    /// <summary>Convierte al formato de destino y, si se pide, lo baja al nivel más bajo desde 50 que allí siga siendo legal.</summary>
    /// <returns>El registro que hay que guardar si entra bajado.</returns>
    internal static (TransferCheck Check, Loan? Loan) Enter(PKM pk, SaveFile dest, bool lower)
    {
        var full = TransferRules.Check(pk, dest);
        if (!lower || full.Pokemon is not { IsEgg: false } real || real.CurrentLevel <= Level || Path is null)
            return (full, null);

        var problems = GetProblems(real);
        // Si PKHeX ya no lo daba por legal no revisa las evoluciones: el mínimo lo pone la tabla.
        int min = problems.Count == 0 ? Level : Math.Max(Level, GetEvolutionLevel(real));
        int top = real.CurrentLevel - 1;
        if (min <= top && TryLower((byte)top) is not null) // si no puede bajar ni uno, tampoco más
        {
            for (int level = min; level <= top; level++)
            {
                if (TryLower((byte)level) is not { } result)
                    continue;
                var notes = new List<string>(full.Warnings);
                var strings = GameInfo.Strings;
                if (level > Level)
                    notes.Add($"Entrará a nivel {level}, el mínimo con el que sigue siendo legal.");
                foreach (var move in result.Moves)
                    notes.Add($"Mientras esté allí no tendrá {strings.Move[move.Old]}, que se aprende después{(move.New == 0 ? "" : $"; en su lugar usará {strings.Move[move.New]}")}.");
                return (full with { Pokemon = result.Pokemon, Warnings = notes }, new(real.Species, real.Form, real.EXP, result.Pokemon.EXP, result.Moves));
            }
        }
        var reason = min > top ? "su evolución pide ese nivel" : "allí dejaría de ser legal con menos nivel del que ya tiene registrado";
        return (full with { Warnings = [.. full.Warnings, $"Entrará con su nivel {real.CurrentLevel}: {reason}."] }, null);

        (PKM Pokemon, LoanMove[] Moves)? TryLower(byte level)
        {
            var low = pk.Clone();
            SetLevel(low, level, pk.EXP);
            // Se baja antes de convertir: muchos formatos anotan como nivel de encuentro el que trae al entrar.
            var result = TransferRules.Check(low, dest).Pokemon;
            if (result is null) // al volver a un juego anterior los movimientos se revisan antes de poder cambiarlos
                SetLevel(result = real.Clone(), level, real.EXP);
            if (result is IObedienceLevel obey && obey.ObedienceLevel > level)
                obey.ObedienceLevel = level;
            var moves = FixMoves(result, real);
            result.RefreshChecksum();
            return GetProblems(result).IsSubsetOf(problems) ? (result, moves) : null;
        }
    }

    /// <summary>Cambia los movimientos que solo se aprenden con más nivel por los últimos que ya tendría.</summary>
    private static LoanMove[] FixMoves(PKM pk, PKM real)
    {
        var changed = new List<LoanMove>();
        var was = new LegalityAnalysis(real).Info.Moves.Select(z => z.Valid).ToArray();
        var learnset = GameData.GetLearnSource(pk.Context.GetSingleGameVersion()).GetLearnset(pk.Species, pk.Form);
        var known = new ushort[4];
        learnset.SetEncounterMoves(pk.CurrentLevel, known);
        for (int i = 3; i >= 0; i--)
        {
            if (pk.GetMove(i) is not (not 0 and var old) || IsValid(i) || !was[i])
                continue;
            int ups = GetPPUps(pk, i);
            ushort chosen = 0;
            foreach (var move in known.Reverse().Where(z => z != 0 && !pk.HasMove(z)))
            {
                SetMove(pk, i, move, 0);
                if (!IsValid(i))
                    continue;
                chosen = move;
                break;
            }
            if (chosen == 0)
                SetMove(pk, i, 0, 0);
            changed.Add(new(old, chosen, ups));
        }
        pk.FixMoves(); // sin huecos en medio
        return [.. changed];

        bool IsValid(int i) => new LegalityAnalysis(pk).Info.Moves[i].Valid;
    }

    private static HashSet<(CheckIdentifier, LegalityCheckResultCode)> GetProblems(PKM pk)
    {
        var la = new LegalityAnalysis(pk);
        if (la.Valid)
            return [];
        var result = la.Results.Where(z => !z.Valid).Select(z => (z.Identifier, z.Result)).ToHashSet();
        if (la.Info.Moves.Any(z => !z.Valid))
            result.Add((CheckIdentifier.CurrentMove, default));
        return result;
    }

    private static int GetEvolutionLevel(PKM pk)
    {
        var tree = EvolutionTree.GetEvolutionTree(pk.Context);
        int level = 0;
        for (var link = tree.Reverse.GetReverse(pk.Species, pk.Form).First; !link.IsEmpty; link = tree.Reverse.GetReverse(link.Species, link.Form).First)
            level = Math.Max(level, link.Method.Level);
        return level;
    }

    private static void SetLevel(PKM pk, byte level, uint real)
    {
        pk.CurrentLevel = level;
        if (pk.Format <= 2)
            pk.EXP += (real % 25 + 25 - pk.EXP % 25) % 25; // al salir de Game Boy la naturaleza depende de la experiencia: que sea la misma
        SetEXP(pk, pk.EXP);
        pk.RefreshChecksum();
    }

    private static void SetEXP(PKM pk, uint exp)
    {
        pk.EXP = exp;
        pk.ResetPartyStats();
        if (pk is ICombatPower power)
            power.ResetCP();
    }

    private static void SetMove(PKM pk, int slot, ushort move, int ups)
    {
        pk.SetMove(slot, move);
        switch (slot)
        {
            case 0: pk.Move1_PPUps = ups; break;
            case 1: pk.Move2_PPUps = ups; break;
            case 2: pk.Move3_PPUps = ups; break;
            default: pk.Move4_PPUps = ups; break;
        }
        pk.HealPPIndex(slot);
    }

    private static int GetPPUps(PKM pk, int slot) => slot switch { 0 => pk.Move1_PPUps, 1 => pk.Move2_PPUps, 2 => pk.Move3_PPUps, _ => pk.Move4_PPUps };
}
