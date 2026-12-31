using PKHeX.Core;

namespace PcPokemon.Engine;

/// <summary>Conversión Gen 1/2 &lt;-&gt; Gen 3, que nunca existió oficialmente. Todo se deriva del Pokémon original, sin azar.</summary>
public static class ClassicBridge
{
    public static PK2? ToGen2(PK3 pk, bool japanese, out string? error)
    {
        error = Check(pk);
        if (error is not null)
            return null;
        if (pk.Japanese != japanese)
        {
            error = "Una partida es japonesa y la otra no: en Game Boy no se pueden mezclar.";
            return null;
        }

        var r = new PK2(japanese)
        {
            Species = pk.Species,
            EXP = pk.EXP,
            TID16 = pk.TID16,
            CurrentFriendship = pk.CurrentFriendship,
            OriginalTrainerName = pk.OriginalTrainerName,
            // La experiencia de stat de GB aporta sqrt(x)/4; elevar al cuadrado conserva el mismo efecto.
            EV_HP = pk.EV_HP * pk.EV_HP,
            EV_ATK = pk.EV_ATK * pk.EV_ATK,
            EV_DEF = pk.EV_DEF * pk.EV_DEF,
            EV_SPE = pk.EV_SPE * pk.EV_SPE,
            EV_SPC = Math.Max(pk.EV_SPA, pk.EV_SPD) * Math.Max(pk.EV_SPA, pk.EV_SPD),
        };
        r.DV16 = GetDVs(pk, r);
        r.Nickname = pk.Nickname;
        if (!pk.IsNicknamed || r.Nickname.Length == 0)
            r.ClearNickname();
        if (r.OriginalTrainerName.Length == 0)
        {
            error = "El nombre del entrenador original no se puede escribir en Game Boy.";
            return null;
        }
        CopyMoves(pk, r, r.MaxMoveID);
        r.Stat_Level = r.CurrentLevel;
        r.ResetPartyStats();
        return r;
    }

    private static ushort GetDVs(PK3 pk, PK2 target)
    {
        int def = pk.IV_DEF / 2, spe = pk.IV_SPE / 2, spc = pk.IV_SPA / 2, atk = pk.IV_ATK / 2;
        if (pk.IsShiny) // En Gen 2 el brillo depende solo de los DVs.
            (def, spe, spc, atk) = (10, 10, 10, atk | 2);

        // El género también sale del DV de Ataque: se usa el más cercano que lo conserve.
        foreach (var candidate in Enumerable.Range(0, 16).OrderBy(z => Math.Abs(z - atk)))
        {
            if (pk.IsShiny && (candidate & 2) == 0)
                continue;
            target.DV16 = (ushort)(candidate << 12 | def << 8 | spe << 4 | spc);
            if (target.Gender == pk.Gender)
                return target.DV16;
        }
        return (ushort)(atk << 12 | def << 8 | spe << 4 | spc);
    }

    public static PK3? ToGen3(PK2 pk, GameVersion version, out string? error)
    {
        error = Check(pk);
        if (error is not null)
            return null;

        var language = pk.Japanese ? (int)LanguageID.Japanese : pk.Korean ? (int)LanguageID.English : pk.Language;
        var r = new PK3
        {
            Species = pk.Species,
            Language = language,
            EXP = pk.EXP,
            TID16 = pk.TID16,
            IV_HP = pk.IV_HP * 2 + 1,
            IV_ATK = pk.IV_ATK * 2 + 1,
            IV_DEF = pk.IV_DEF * 2 + 1,
            IV_SPE = pk.IV_SPE * 2 + 1,
            IV_SPA = pk.IV_SPA * 2 + 1,
            IV_SPD = pk.IV_SPD * 2 + 1,
            Ball = (byte)Ball.Poke,
            MetLocation = 254, // "Intercambio" en los juegos de GBA
            Version = version is >= GameVersion.S and <= GameVersion.LG ? version : GameVersion.FR,
            OriginalTrainerGender = pk.OriginalTrainerGender,
        };
        r.MetLevel = r.CurrentLevel;
        r.OriginalTrainerFriendship = r.PersonalInfo.BaseFriendship;
        r.PID = GetPID(pk, r);
        r.OriginalTrainerName = pk.OriginalTrainerName;
        if (r.OriginalTrainerName.Length == 0)
        {
            error = "El nombre del entrenador original no se puede escribir en Game Boy Advance.";
            return null;
        }
        r.Nickname = pk.Nickname;
        r.IsNicknamed = pk.IsNicknamed;
        if (!pk.IsNicknamed || r.Nickname.Length == 0)
            r.ClearNickname();
        CopyMoves(pk, r, r.MaxMoveID);
        r.ResetPartyStats();
        r.RefreshChecksum();
        return r;
    }

    /// <summary>Mismo original, mismo PID. Conserva género y brillo; la naturaleza es la que asigna el Transportador oficial.</summary>
    private static uint GetPID(PK2 pk, PK3 r)
    {
        var nature = pk.EXP % 25;
        var ratio = r.PersonalInfo.Gender;
        uint seed = (uint)(pk.TID16 << 16 | pk.DV16) ^ pk.EXP;
        while (true)
        {
            seed = seed * 0x41C64E6D + 0x6073;
            var low = seed >> 16;
            seed = seed * 0x41C64E6D + 0x6073;
            var high = seed >> 16;
            if (pk.IsShiny)
                high = low ^ pk.TID16 ^ (high & 7);
            var pid = high << 16 | low;
            if (pid % 25 == nature && EntityGender.GetFromPIDAndRatio(pid, ratio) == pk.Gender && (high ^ low ^ pk.TID16) < 8 == pk.IsShiny)
                return pid;
        }
    }

    private static string? Check(PKM pk)
    {
        if (pk.Species == (int)Species.Unown)
            return "Unown cambiaría de letra en este paso.";
        return pk.HeldItem != 0 ? "Lleva un objeto. Quítaselo dentro del juego antes de pasarlo." : null;
    }

    private static void CopyMoves(PKM from, PKM to, int max)
    {
        int slot = 0;
        for (int i = 0; i < 4; i++)
        {
            var move = from.GetMove(i);
            if (move == 0 || move > max)
                continue;
            to.SetMove(slot, move);
            switch (slot++)
            {
                case 0: to.Move1_PPUps = GetPPUps(from, i); break;
                case 1: to.Move2_PPUps = GetPPUps(from, i); break;
                case 2: to.Move3_PPUps = GetPPUps(from, i); break;
                case 3: to.Move4_PPUps = GetPPUps(from, i); break;
            }
        }
        to.HealPP();
    }

    private static int GetPPUps(PKM pk, int i) => i switch { 0 => pk.Move1_PPUps, 1 => pk.Move2_PPUps, 2 => pk.Move3_PPUps, _ => pk.Move4_PPUps };
}
