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
    private static PKM PutLegal(SaveFile sav, Species species, GameVersion version)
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

        Directory.Delete(_folder, true); // sin registro se perdió el lugar de encuentro: no sería legal
        Directory.CreateDirectory(_folder);
        Assert.False(TransferRules.Check(c.GetBoxSlotAtIndex(0), TradeTests.Sav(GameVersion.D)).Allowed);

        // De Gen 7 a Gen 6 no se pierde nada, así que vuelve aunque no haya registro.
        var x = TradeTests.Sav(GameVersion.X);
        PutLegal(x, Species.Bunnelby, GameVersion.X);
        var sun = Move(x, TradeTests.Sav(GameVersion.SN));
        foreach (var file in Directory.GetFiles(_folder))
            File.Delete(file);
        var back = TransferRules.Check(sun.GetBoxSlotAtIndex(0), TradeTests.Sav(GameVersion.X));
        Assert.True(back.Allowed, back.Error);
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
