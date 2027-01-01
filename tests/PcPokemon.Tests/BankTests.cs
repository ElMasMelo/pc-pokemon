using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.Tests;

public sealed class BankTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("banco").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    private sealed class MemoryFile(byte[] data) : ISaveSource
    {
        public byte[] Data = data;
        public bool Broken;
        public string Name => "x.srm";
        public byte[] Read() => (byte[])Data.Clone();
        public void Write(byte[] value)
        {
            if (Broken && value.AsSpan().SequenceEqual(Original) == false)
                throw new IOException("sin espacio");
            Data = (byte[])value.Clone();
        }
        private byte[] Original { get; } = data;
    }

    private static (OpenSave, MemoryFile) Make(GameVersion version, params Species[] species)
    {
        var sav = TradeTests.Sav(version);
        for (int i = 0; i < species.Length; i++)
            TradeTests.Put(sav, species[i], slot: new(false, i));
        var file = new MemoryFile(SaveBytes.Serialize(sav));
        return (OpenSave.Open(file, "x.srm")!, file);
    }

    [Theory]
    [InlineData(GameVersion.RD), InlineData(GameVersion.C), InlineData(GameVersion.E), InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.W2), InlineData(GameVersion.OR), InlineData(GameVersion.US), InlineData(GameVersion.GP), InlineData(GameVersion.SW), InlineData(GameVersion.PLA)]
    [InlineData(GameVersion.BD), InlineData(GameVersion.SL), InlineData(GameVersion.ZA)]
    public void KeepsEveryFormatIntact(GameVersion version)
    {
        var sav = TradeTests.Sav(version);
        TradeTests.Put(sav, Species.Gyarados, slot: new(false, 0));
        var pk = sav.GetBoxSlotAtIndex(0);
        Bank.Open(_folder).Add(31, pk);
        var again = Bank.Open(_folder);
        var got = again.Get(31)!;
        Assert.Equal(pk.GetType(), got.GetType());
        Assert.Equal(Bank.Serialize(pk), Bank.Serialize(got));
        Assert.Equal((pk.Nickname, pk.OriginalTrainerName, pk.EXP), (got.Nickname, got.OriginalTrainerName, got.EXP));
        Assert.Equal(3, again.BoxCount);
    }

    [Theory]
    [InlineData(typeof(CK3)), InlineData(typeof(XK3)), InlineData(typeof(SK2)), InlineData(typeof(BK4)), InlineData(typeof(RK4))]
    public void KeepsStorageFormatsIntact(Type type)
    {
        PKM pk = type == typeof(SK2) ? new SK2() : (PKM)Activator.CreateInstance(type)!;
        (pk.Species, pk.Language, pk.CurrentLevel, pk.Move1, pk.OriginalTrainerName) = ((ushort)Species.Pidgey, 2, 20, 33, "AZUL");
        pk.ClearNickname();
        pk.RefreshChecksum();
        Bank.Open(_folder).Add(0, pk);
        var got = Bank.Open(_folder).Get(0);
        Assert.IsType(type, got);
        Assert.Equal((pk.Nickname, pk.EXP, "AZUL"), (got.Nickname, got.EXP, got.OriginalTrainerName));
    }

    [Fact]
    public void DepositAndWithdrawMoveWithoutCloning()
    {
        var (a, file) = Make(GameVersion.E, Species.Haunter, Species.Pidgey);
        var bank = Bank.Open(_folder);
        var pk = a.Save.GetBoxSlotAtIndex(0);
        var r = TradeService.Deposit(a.Save, new(false, 0), bank);
        Assert.Null(SaveTransaction.CommitDeposit(a, r.Source!, bank, [(4, pk)], (_, _) => { }));
        a = OpenSave.Open(file, "x.srm")!;
        Assert.Equal(0, a.Save.GetBoxSlotAtIndex(0).Species);
        Assert.Equal((ushort)Species.Haunter, Bank.Open(_folder).Get(4)!.Species);

        r = TradeService.Withdraw(bank.Get(4)!, a.Save, new(false, 7));
        Assert.Null(SaveTransaction.CommitWithdraw(bank, [4], a, r.Dest!, (_, _) => { }));
        Assert.Equal((ushort)Species.Haunter, OpenSave.Open(file, "x.srm")!.Save.GetBoxSlotAtIndex(7).Species); // un traspaso no evoluciona
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void FailedSaveLeavesNothingInBank()
    {
        var (a, file) = Make(GameVersion.E, Species.Haunter, Species.Pidgey);
        file.Broken = true;
        var bank = Bank.Open(_folder);
        var r = TradeService.Deposit(a.Save, new(false, 0), bank);
        Assert.Contains("quedó como estaba", SaveTransaction.CommitDeposit(a, r.Source!, bank, [(0, a.Save.GetBoxSlotAtIndex(0))], (_, _) => { }));
        Assert.Equal(a.Original, file.Data);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void WithdrawFollowsGameRules()
    {
        var (a, _) = Make(GameVersion.E, Species.Treecko);
        Assert.Contains("no existe", TradeService.Withdraw(a.Save.GetBoxSlotAtIndex(0), TradeTests.Sav(GameVersion.Stadium), new(false, 0)).Error);
    }

    [Fact]
    public void ImportAcceptsOwnFilesAndRejectsEditedOnes()
    {
        var pk = TradeTests.Sav(GameVersion.E).BlankPKM;
        var (a, _) = Make(GameVersion.E, Species.Haunter); // de prueba: no es legal
        pk = a.Save.GetBoxSlotAtIndex(0);
        var name = Bank.GetExportName(pk);
        var bank = Bank.Open(_folder);
        Assert.Equal(1, bank.Import(name.Replace(".pk3", " (1).pk3"), Bank.Serialize(pk)).Added);
        Assert.Contains("ya está", bank.Import(name, Bank.Serialize(pk)).Rejected[0]);

        pk.CurrentLevel = 99;
        pk.RefreshChecksum();
        Assert.Contains("editado", bank.Import(name, Bank.Serialize(pk)).Rejected[0]);
        Assert.Contains("dañado", bank.Import("x.pk3", new byte[80]).Rejected[0]);
        Assert.Contains("dañado", bank.Import("x.pk3", new byte[7]).Rejected[0]);
    }

    [Fact]
    public void ZipMovesWholeBankToAnotherPhone()
    {
        var (a, _) = Make(GameVersion.E, Species.Haunter, Species.Pidgey);
        var bank = Bank.Open(_folder);
        bank.Add(0, a.Save.GetBoxSlotAtIndex(0));
        bank.Add(40, a.Save.GetBoxSlotAtIndex(1));
        var zip = new MemoryStream();
        bank.ExportAll(zip);
        var other = Directory.CreateTempSubdirectory("banco").FullName;
        var result = Bank.Open(other).Import("banco.zip", zip.ToArray());
        Directory.Delete(other, true);
        Assert.Equal(2, result.Added);
        Assert.Empty(result.Rejected);
    }

    [Fact]
    public void FolderDoesNotAcceptForeignOrRepeatedFiles()
    {
        var (a, _) = Make(GameVersion.E, Species.Haunter); // no es legal
        var pk = a.Save.GetBoxSlotAtIndex(0);
        File.WriteAllBytes(Path.Combine(_folder, "0000 Haunter.pk3"), Bank.Serialize(pk));
        Assert.Contains("no es legal", Bank.Open(_folder).GetProblem(0));
        Assert.Null(Bank.Open(_folder, adopt: true).GetProblem(0)); // los de versiones anteriores se sellan al actualizar
        Assert.NotNull(Bank.Open(_folder).Get(0));

        var path = Directory.GetFiles(_folder).Single();
        File.Copy(path, Path.Combine(_folder, "0005" + Path.GetFileName(path)[4..]));
        Assert.Contains("copia", Bank.Open(_folder).GetProblem(5));

        var key = Bank.Key;
        Bank.Key = new byte[32]; // otra instalación
        try { Assert.Equal(2, Bank.Open(_folder).ProblemCount); }
        finally { Bank.Key = key; }
    }

    [Fact]
    public void UnreadableFileKeepsItsSlot()
    {
        File.WriteAllBytes(Path.Combine(_folder, "0002 roto.pk3"), [1, 2, 3]);
        var bank = Bank.Open(_folder);
        Assert.True(bank.IsLocked(2));
        Assert.Throws<IOException>(() => bank.Add(2, TradeTests.Sav(GameVersion.E).BlankPKM));
    }

    [Theory]
    [InlineData(GameVersion.RD, Species.Pidgey), InlineData(GameVersion.C, Species.Pidgey), InlineData(GameVersion.E, Species.Poochyena), InlineData(GameVersion.P, Species.Zubat)]
    [InlineData(GameVersion.B, Species.Patrat), InlineData(GameVersion.US, Species.Grubbin), InlineData(GameVersion.SW, Species.Wooloo), InlineData(GameVersion.SL, Species.Lechonk)]
    public void HabitatNamesPlaces(GameVersion version, Species species)
    {
        var sav = TradeTests.Sav(version);
        var pk = sav.BlankPKM;
        pk.Species = (ushort)species;
        pk.CurrentLevel = 5;
        var places = Habitat.Find(pk, version);
        Assert.NotEmpty(places);
        Assert.All(places, z => Assert.Contains("nivel", z));
    }

    [Theory]
    [InlineData("v1.10", "1.9", true), InlineData("v1.1", "1.1", false), InlineData("1.0", "1.1", false), InlineData("beta", "1.0", false)]
    public void ReleaseIsNewer(string tag, string installed, bool expected)
    {
        var json = $$"""{"tag_name":"{{tag}}","body":null,"assets":[{"name":"x.txt","browser_download_url":"u","size":1},{"name":"PcPokemon.apk","browser_download_url":"https://x/a.apk","size":9}]}""";
        Assert.Equal(expected, Release.FindNewer(json, installed) is { ApkUrl: "https://x/a.apk", Size: 9 });
    }
}
