using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.Tests;

public class TradeTests
{
    private static readonly Slot First = new(false, 0);

    internal static SaveFile Sav(GameVersion v, string ot = "ROJO") => v switch
    {
        GameVersion.Stadium => Stadium(),
        GameVersion.Stadium2 => new SAV2Stadium(),
        GameVersion.R or GameVersion.S or GameVersion.E or GameVersion.FR or GameVersion.LG => Gba(v, ot),
        _ => BlankSaveFile.Get(v, ot),
    };

    private static SAV1Stadium Stadium()
    {
        var data = new byte[0x20000];
        for (int i = 1; i <= 10; i++) // firma al final de cada equipo registrado
            "POKE"u8.CopyTo(data.AsSpan(i * 0x160 - 6));
        return new SAV1Stadium(data);
    }

    /// <summary>Las partidas en blanco de GBA de PKHeX no tienen sectores: se arma un archivo de 128 KB como el real.</summary>
    private static SaveFile Gba(GameVersion v, string ot)
    {
        var data = new byte[0x20000];
        for (int i = 0; i < 28; i++)
        {
            data[i * 0x1000 + 0xFF4] = (byte)(i % 14);
            BitConverter.GetBytes(0x08012025).CopyTo(data, i * 0x1000 + 0xFF8);
            if (i % 14 != 0)
                continue;
            data[i * 0x1000 + 6] = 0xFF; // occidental
            data[i * 0x1000 + 0xAC] = (byte)(v is GameVersion.FR or GameVersion.LG ? 1 : v is GameVersion.E ? 2 : 0);
            data[i * 0x1000 + 0xF00] = (byte)(v is GameVersion.E ? 1 : 0);
        }
        var sav = SaveUtil.GetSaveFile(data)!;
        sav.Version = v;
        sav.OT = ot;
        sav.TID16 = 12345;
        return sav;
    }

    internal static PKM Put(SaveFile sav, Species species, int item = 0, Slot? slot = null, ushort move = 33)
    {
        var pk = sav.BlankPKM;
        pk.Species = (ushort)species;
        pk.Language = 2;
        pk.CurrentLevel = 40;
        pk.OriginalTrainerName = "AZUL";
        pk.TID16 = 777;
        pk.Move1 = move; // Placaje existe en todos los juegos
        pk.HealPP();
        pk.HeldItem = item;
        if (pk is PK3 or PK4 or PK5) pk.PID = 0x12345678;
        if (pk is not GBPKM) { pk.Version = sav.Version; pk.RefreshAbility(0); }
        pk.ClearNickname();
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        var s = slot ?? First;
        if (s.Party) sav.SetPartySlotAtIndex(pk, s.Index); else sav.SetBoxSlotAtIndex(pk, s.Index);
        return TradeService.Get(sav, s);
    }

    private static SaveFile Reload(SaveFile sav)
    {
        // DS y Switch en blanco no traen firmas ni bloques válidos: ahí solo se comprueba la copia en memoria.
        if (sav is SAV4 || sav.Generation >= 8)
            return sav.Clone();
        var bytes = SaveBytes.Serialize(sav);
        var loaded = SaveBytes.Load(bytes, "x.sav")?.Save ?? sav switch
        {
            SAV1 => new SAV1(bytes, LanguageID.English, sav.Version),
            SAV2 => new SAV2(bytes, LanguageID.English, sav.Version),
            _ => (SaveFile)Activator.CreateInstance(sav.GetType(), (Memory<byte>)bytes)!,
        };
        Assert.IsType(sav.GetType(), loaded);
        Assert.True(loaded.ChecksumsValid, loaded.ChecksumInfo);
        return loaded;
    }

    private static int Count(SaveFile sav) => Enumerable.Range(0, sav.SlotCount).Count(i => sav.GetBoxSlotAtIndex(i).Species != 0)
                                            + (TradeService.HasParty(sav) ? sav.PartyCount : 0);

    [Theory]
    [InlineData(GameVersion.E, Species.Charmander, GameVersion.Stadium, true)]
    [InlineData(GameVersion.E, Species.Treecko, GameVersion.Stadium, false)]
    [InlineData(GameVersion.SW, Species.Charmander, GameVersion.Stadium, false)]
    [InlineData(GameVersion.E, Species.Treecko, GameVersion.FR, true)]
    [InlineData(GameVersion.FR, Species.Charmander, GameVersion.E, true)]
    [InlineData(GameVersion.E, Species.Totodile, GameVersion.C, true)]
    [InlineData(GameVersion.E, Species.Totodile, GameVersion.Stadium2, true)]
    [InlineData(GameVersion.RD, Species.Pidgey, GameVersion.E, true)]
    [InlineData(GameVersion.C, Species.Pidgey, GameVersion.D, true)]
    [InlineData(GameVersion.RD, Species.Pidgey, GameVersion.Stadium, true)]
    [InlineData(GameVersion.C, Species.Totodile, GameVersion.RD, false)]
    [InlineData(GameVersion.D, Species.Pidgey, GameVersion.E, false)]
    [InlineData(GameVersion.E, Species.Pidgey, GameVersion.D, true)]
    [InlineData(GameVersion.D, Species.Pidgey, GameVersion.B, true)]
    [InlineData(GameVersion.B, Species.Pidgey, GameVersion.X, true)]
    [InlineData(GameVersion.X, Species.Pidgey, GameVersion.SN, true)]
    [InlineData(GameVersion.X, Species.Pidgey, GameVersion.B, false)]
    [InlineData(GameVersion.E, Species.Charmander, GameVersion.CXD, true)]
    public void RouteFollowsRule(GameVersion from, Species species, GameVersion to, bool allowed)
    {
        var a = Sav(from);
        var pk = Put(a, species);
        var b = to == GameVersion.CXD ? BlankSaveFile.Get(SaveFileType.XD, GameVersion.XD) : Sav(to);
        var check = TransferRules.Check(pk, b);
        Assert.True(check.Allowed == allowed, check.Error ?? "permitido");
        if (allowed)
            Assert.Equal((ushort)species, check.Pokemon!.Species);
    }

    [Theory]
    [InlineData(GameVersion.RD, Species.Haunter, 0, Species.Gengar)]
    [InlineData(GameVersion.C, Species.Haunter, 0, Species.Gengar)]
    [InlineData(GameVersion.C, Species.Haunter, 112, Species.Haunter)]
    [InlineData(GameVersion.C, Species.Onix, 143, Species.Steelix)]
    [InlineData(GameVersion.C, Species.Onix, 0, Species.Onix)]
    [InlineData(GameVersion.E, Species.Haunter, 0, Species.Gengar)]
    [InlineData(GameVersion.E, Species.Haunter, 195, Species.Haunter)]
    [InlineData(GameVersion.E, Species.Kadabra, 195, Species.Kadabra)]
    [InlineData(GameVersion.E, Species.Onix, 199, Species.Steelix)]
    [InlineData(GameVersion.E, Species.Onix, 0, Species.Onix)]
    [InlineData(GameVersion.D, Species.Kadabra, 229, Species.Alakazam)]
    [InlineData(GameVersion.D, Species.Haunter, 229, Species.Haunter)]
    [InlineData(GameVersion.D, Species.Onix, 233, Species.Steelix)]
    [InlineData(GameVersion.X, Species.Haunter, 0, Species.Gengar)]
    [InlineData(GameVersion.SW, Species.Haunter, 0, Species.Gengar)]
    [InlineData(GameVersion.SL, Species.Haunter, 0, Species.Gengar)]
    public void TradeEvolves(GameVersion version, Species species, int item, Species expected)
    {
        var (a, b) = (Sav(version), Sav(version, "VERDE"));
        Put(a, species, item);
        Put(b, Species.Gastly);
        var r = TradeService.Trade(a, First, b, First);
        Assert.True(r.Success, r.Error);
        var got = r.Dest!.GetBoxSlotAtIndex(0);
        Assert.Equal((ushort)expected, got.Species);
        Assert.Equal((ushort)Species.Gastly, r.Source!.GetBoxSlotAtIndex(0).Species);
        Assert.False(got.IsNicknamed);
        bool consumed = species == Species.Onix && expected == Species.Steelix;
        Assert.Equal(consumed ? 0 : item, got.HeldItem);
        Assert.Equal((ushort)species, a.GetBoxSlotAtIndex(0).Species); // original intacto
        if (got.Format >= 6)
            Assert.Equal("VERDE", got.HandlingTrainerName);
        if (b.HasPokeDex)
            Assert.True(r.Dest.GetCaught((ushort)expected));
    }

    [Fact]
    public void ShelmetNeedsKarrablast()
    {
        var (a, b) = (Sav(GameVersion.B), Sav(GameVersion.W));
        Put(a, Species.Shelmet);
        Put(b, Species.Karrablast);
        var r = TradeService.Trade(a, First, b, First);
        Assert.Equal((ushort)Species.Accelgor, r.Dest!.GetBoxSlotAtIndex(0).Species);
        Assert.Equal((ushort)Species.Escavalier, r.Source!.GetBoxSlotAtIndex(0).Species);
        Put(b, Species.Pidgey);
        r = TradeService.Trade(a, First, b, First);
        Assert.Equal((ushort)Species.Shelmet, r.Dest!.GetBoxSlotAtIndex(0).Species);
    }

    [Theory]
    [InlineData(GameVersion.RD, GameVersion.Stadium)]
    [InlineData(GameVersion.C, GameVersion.Stadium2)]
    [InlineData(GameVersion.E, GameVersion.Stadium)]
    [InlineData(GameVersion.E, GameVersion.Stadium2)]
    [InlineData(GameVersion.RD, GameVersion.E)]
    [InlineData(GameVersion.E, GameVersion.FR)]
    [InlineData(GameVersion.E, GameVersion.RD)]
    [InlineData(GameVersion.E, GameVersion.D)]
    [InlineData(GameVersion.Pt, GameVersion.B2)]
    [InlineData(GameVersion.B2, GameVersion.X)]
    [InlineData(GameVersion.OR, GameVersion.US)]
    [InlineData(GameVersion.SW, GameVersion.BD)]
    [InlineData(GameVersion.SW, GameVersion.SL)]
    public void TransferSurvivesReload(GameVersion from, GameVersion to)
    {
        var (a, b) = (Sav(from), Sav(to));
        Put(a, Species.Haunter, move: 95); // Hipnosis
        Put(a, Species.Gastly, slot: new(false, 1), move: 95);
        var r = TradeService.Transfer(a, First, b, First);
        Assert.True(r.Success, r.Error);
        Assert.Empty(r.Evolutions);
        var (ra, rb) = (Reload(r.Source!), Reload(r.Dest!));
        Assert.Equal(Count(a) + Count(b), Count(ra) + Count(rb));
        Assert.Contains(Enumerable.Range(0, rb.SlotCount), i => rb.GetBoxSlotAtIndex(i).Species == (ushort)Species.Haunter);
    }

    [Fact]
    public void BridgeKeepsIdentity()
    {
        var a = Sav(GameVersion.E);
        var pk = (PK3)Put(a, Species.Charmander);
        pk.IV_ATK = 30; pk.IV_DEF = 20; pk.IV_SPE = 10; pk.IV_SPA = 6;
        pk.EV_ATK = 100;
        pk.SetNickname("LLAMA");
        var g2 = ClassicBridge.ToGen2(pk, false, out _)!;
        Assert.Equal(pk.Gender, g2.Gender);
        Assert.Equal((10, 5, 3), (g2.IV_DEF, g2.IV_SPE, g2.IV_SPC));
        Assert.Equal(("LLAMA", "AZUL", 777, 10000), (g2.Nickname, g2.OriginalTrainerName, g2.TID16, g2.EV_ATK));
        var g3 = ClassicBridge.ToGen3(g2, GameVersion.E, out _)!;
        Assert.Equal((g2.Gender, "LLAMA", (uint)(g2.EXP % 25), false), (g3.Gender, g3.Nickname, (uint)g3.Nature, g3.IsShiny));
        Assert.Equal(g3.PID, ClassicBridge.ToGen3(g2, GameVersion.E, out _)!.PID);
        g2.DV16 = 0xAAAA;
        Assert.True(g2.IsShiny && ClassicBridge.ToGen3(g2, GameVersion.E, out _)!.IsShiny);
    }

    [Fact]
    public void RejectsOccupiedSlotsLastPartyMemberAndHeldItems()
    {
        var (a, b) = (Sav(GameVersion.E), Sav(GameVersion.FR));
        Put(a, Species.Pidgey, slot: new(true, 0));
        Put(b, Species.Pidgey);
        Assert.Contains("vacía", TradeService.Transfer(a, new(true, 0), b, First).Error);
        Assert.Contains("equipo", TradeService.Transfer(a, new(true, 0), b, new(false, 1)).Error);
        Put(a, Species.Pidgey, slot: new(true, 1));
        var ok = TradeService.Transfer(a, new(true, 0), b, new(true, 5));
        Assert.True(ok.Success, ok.Error);
        Assert.Equal((1, 1), (ok.Source!.PartyCount, ok.Dest!.PartyCount));
        Assert.Contains("objeto", TransferRules.Check(Put(a, Species.Pidgey, 199), Sav(GameVersion.C)).Error);
    }

    [Fact]
    public void RetroArchN64ContainerRoundTrips()
    {
        var stadium = Sav(GameVersion.Stadium);
        Put(stadium, Species.Pidgey);
        var raw = SaveBytes.Serialize(stadium);
        var srm = new byte[RetroArchN64Srm.Size];
        srm.AsSpan(0, RetroArchN64Srm.FlashOffset).Fill(0x5A);
        raw.CopyTo(srm.AsSpan(RetroArchN64Srm.FlashOffset));
        var loaded = SaveBytes.Load(srm, "Pokemon Stadium.srm");
        Assert.IsType<SAV1Stadium>(loaded!.Save);
        Put(loaded.Save, Species.Rattata, slot: new(false, 1));
        var output = loaded.Export(loaded.Save);
        Assert.Equal(srm.Length, output.Length);
        Assert.True(output.AsSpan(0, RetroArchN64Srm.FlashOffset).SequenceEqual(srm.AsSpan(0, RetroArchN64Srm.FlashOffset)));
        Assert.Equal(2, Count(SaveBytes.Load(output, "x.srm")!.Save));
    }
}
