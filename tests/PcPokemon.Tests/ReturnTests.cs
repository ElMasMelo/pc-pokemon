using PcPokemon.Engine;
using PKHeX.Core;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // Passport.Folder es global

namespace PcPokemon.Tests;

public sealed class ReturnTests : IDisposable
{
    private static readonly Slot First = new(false, 0);
    private readonly string _folder = Directory.CreateTempSubdirectory("pasaportes").FullName;

    public ReturnTests() => Passport.Folder = _folder;

    public void Dispose()
    {
        Passport.Folder = null;
        Directory.Delete(_folder, true);
    }

    /// <summary>Un Pokémon legal de verdad, generado desde un encuentro de ese juego.</summary>
    internal static PKM PutLegal(SaveFile sav, Species species, GameVersion version)
    {
        var template = sav.BlankPKM;
        template.Species = (ushort)species;
        template.CurrentLevel = 40;
        foreach (var encounter in EncounterMovesetGenerator.GenerateEncounters(template, ReadOnlyMemory<ushort>.Empty, version))
        {
            if (encounter.IsEgg || encounter is not IEncounterConvertible c || c.ConvertToPKM(sav, EncounterCriteria.Unrestricted) is not { } pk || pk.GetType() != sav.PKMType || pk.Species != (ushort)species || !new LegalityAnalysis(pk).Valid)
                continue;
            pk.HeldItem = 0;
            sav.SetBoxSlotAtIndex(pk, 0);
            return sav.GetBoxSlotAtIndex(0);
        }
        throw new InvalidOperationException($"PKHeX no generó {species}");
    }

    private static SaveFile Move(SaveFile from, SaveFile to)
    {
        var outcome = TradeService.Transfer(from, First, to, First);
        Assert.True(outcome.Success, outcome.Error);
        return outcome.Dest!;
    }

    [Theory]
    [InlineData(GameVersion.E, Species.Zigzagoon, GameVersion.D)]
    [InlineData(GameVersion.D, Species.Bidoof, GameVersion.B)]
    [InlineData(GameVersion.B, Species.Lillipup, GameVersion.X)]
    [InlineData(GameVersion.X, Species.Bunnelby, GameVersion.SN)]
    [InlineData(GameVersion.E, Species.Sandshrew, GameVersion.C)]
    [InlineData(GameVersion.E, Species.Sandshrew, GameVersion.Stadium)]
    [InlineData(GameVersion.GP, Species.Charmander, GameVersion.SW)]
    public void Regresa_con_sus_datos_de_origen(GameVersion home, Species species, GameVersion away)
    {
        var a = TradeTests.Sav(home);
        var before = PutLegal(a, species, home);
        var b = Move(a, TradeTests.Sav(away));
        var traveller = b.GetBoxSlotAtIndex(0);
        traveller.EXP += 1;
        b.SetBoxSlotAtIndex(traveller, 0);

        var check = TransferRules.Check(b.GetBoxSlotAtIndex(0), TradeTests.Sav(home));

        Assert.True(check.Allowed, check.Error);
        Assert.Equal((before.MetLocation, before.MetLevel, before.Ball, before.PID, before.EXP + 1),
            (check.Pokemon!.MetLocation, check.Pokemon.MetLevel, check.Pokemon.Ball, check.Pokemon.PID, check.Pokemon.EXP));
        Assert.True(new LegalityAnalysis(check.Pokemon).Valid);
    }

    [Fact]
    public void No_regresa_con_algo_de_la_version_posterior()
    {
        var a = TradeTests.Sav(GameVersion.D);
        PutLegal(a, Species.Bidoof, GameVersion.D);
        var b = Move(a, TradeTests.Sav(GameVersion.B));
        var pk = b.GetBoxSlotAtIndex(0);

        pk.Move1 = (ushort)PKHeX.Core.Move.WorkUp; // solo existe desde Gen 5
        pk.RefreshChecksum();
        Assert.Contains("no existe en ese juego", TransferRules.Check(pk, TradeTests.Sav(GameVersion.D)).Error);
        pk.Move1 = (ushort)PKHeX.Core.Move.FireBlast; // existe en Gen 4, pero Bidoof no lo aprende
        pk.RefreshChecksum();
        Assert.Contains("no puede aprender", TransferRules.Check(pk, TradeTests.Sav(GameVersion.D)).Error);

        var native = TradeTests.Sav(GameVersion.B);
        PutLegal(native, Species.Patrat, GameVersion.B);
        Assert.False(TransferRules.Check(native.GetBoxSlotAtIndex(0), TradeTests.Sav(GameVersion.D)).Allowed);
    }

    [Fact]
    public void Dos_saltos_y_sin_registro()
    {
        var a = TradeTests.Sav(GameVersion.D);
        var before = PutLegal(a, Species.Bidoof, GameVersion.D);
        var c = Move(Move(a, TradeTests.Sav(GameVersion.B)), TradeTests.Sav(GameVersion.X));
        Assert.Equal(before.MetLocation, TransferRules.Check(c.GetBoxSlotAtIndex(0), TradeTests.Sav(GameVersion.D)).Pokemon!.MetLocation);

        Directory.Delete(_folder, true); // como si lo hubiera movido una versión vieja de la app
        Directory.CreateDirectory(_folder);
        var rebuilt = TransferRules.Check(c.GetBoxSlotAtIndex(0), TradeTests.Sav(GameVersion.D));
        Assert.True(rebuilt.Allowed, rebuilt.Error);
        Assert.Equal((before.PID, before.ID32, before.Version), (rebuilt.Pokemon!.PID, rebuilt.Pokemon.ID32, rebuilt.Pokemon.Version));
        Assert.True(new LegalityAnalysis(rebuilt.Pokemon).Valid);

        // De Gen 7 a Gen 6 no se pierde nada, así que vuelve aunque no haya registro.
        var x = TradeTests.Sav(GameVersion.X);
        PutLegal(x, Species.Bunnelby, GameVersion.X);
        var sun = Move(x, TradeTests.Sav(GameVersion.SN));
        foreach (var file in Directory.GetFiles(_folder))
            File.Delete(file);
        var back = TransferRules.Check(sun.GetBoxSlotAtIndex(0), TradeTests.Sav(GameVersion.X));
        Assert.True(back.Allowed, back.Error);
    }

    [Theory]
    [InlineData(GameVersion.Pt, Species.Piplup, GameVersion.B)] // regalo
    [InlineData(GameVersion.E, Species.Zigzagoon, GameVersion.D)] // salvaje de GBA
    [InlineData(GameVersion.HG, Species.Sentret, GameVersion.W2)]
    [InlineData(GameVersion.B, Species.Lillipup, GameVersion.X)]
    public void Sin_registro_vuelve_con_su_origen(GameVersion home, Species species, GameVersion away)
    {
        var a = TradeTests.Sav(home);
        var before = PutLegal(a, species, home);
        var b = Move(a, TradeTests.Sav(away));
        foreach (var file in Directory.GetFiles(_folder))
            File.Delete(file);
        var check = TransferRules.Check(b.GetBoxSlotAtIndex(0), TradeTests.Sav(home));
        Assert.True(check.Allowed, check.Error);
        Assert.Equal((before.PID, before.ID32, before.Version, before.EXP), (check.Pokemon!.PID, check.Pokemon.ID32, check.Pokemon.Version, check.Pokemon.EXP));
    }

    [Fact]
    public void Las_cintas_del_juego_nuevo_se_recuperan_al_regresar()
    {
        var a = TradeTests.Sav(GameVersion.D);
        PutLegal(a, Species.Bidoof, GameVersion.D);
        var x = Move(a, TradeTests.Sav(GameVersion.X));
        var pk = (PK6)x.GetBoxSlotAtIndex(0);
        pk.RibbonChampionKalos = true;
        x.SetBoxSlotAtIndex(pk, 0);
        var d = Move(x, TradeTests.Sav(GameVersion.D));
        Assert.False(((PK6)Move(TradeTests.Sav(GameVersion.D) is var other && PutLegal(other, Species.Bidoof, GameVersion.D) is not null ? other : a, TradeTests.Sav(GameVersion.X)).GetBoxSlotAtIndex(0)).RibbonChampionKalos);
        var down = (PK4)d.GetBoxSlotAtIndex(0);
        down.RibbonChampionSinnoh = true;
        d.SetBoxSlotAtIndex(down, 0);
        var up = (PK6)Move(d, TradeTests.Sav(GameVersion.Y)).GetBoxSlotAtIndex(0);
        Assert.True(up.RibbonChampionKalos && up.RibbonChampionSinnoh);
        Assert.True(new LegalityAnalysis(up).Valid);
    }

    [Fact]
    public void El_objeto_no_se_duplica()
    {
        var a = TradeTests.Sav(GameVersion.D);
        var pk = PutLegal(a, Species.Bidoof, GameVersion.D);
        pk.HeldItem = 229;
        a.SetBoxSlotAtIndex(pk, 0);
        var b = Move(a, TradeTests.Sav(GameVersion.B));
        var traveller = b.GetBoxSlotAtIndex(0);
        Assert.Equal(229, TransferRules.Check(traveller, TradeTests.Sav(GameVersion.D)).Pokemon!.HeldItem);
        traveller.HeldItem = 0;
        traveller.RefreshChecksum();
        Assert.Equal(0, TransferRules.Check(traveller, TradeTests.Sav(GameVersion.D)).Pokemon!.HeldItem);
    }
}
