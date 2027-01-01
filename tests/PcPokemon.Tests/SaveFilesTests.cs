using System.IO.Compression;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.Tests;

public class SaveFilesTests
{
    private static readonly DateTime Date = new(2026, 5, 4, 10, 30, 0);

    private static byte[] Bytes(GameVersion version)
    {
        var sav = TradeTests.Sav(version);
        TradeTests.Put(sav, Species.Pikachu, slot: new(false, 0));
        return SaveBytes.Serialize(sav);
    }

    private static StoredSave Save(GameVersion version) => SaveFiles.Read(Bytes(version), "x.sav", Date)!;

    [Theory]
    [InlineData(GameVersion.E)]
    [InlineData(GameVersion.B2)]
    [InlineData(GameVersion.BD)]
    public void PlainSaveKeepsEveryByte(GameVersion version)
    {
        var data = Bytes(version);
        var save = SaveFiles.Read(data, "x.sav", Date)!;
        Assert.True(SaveFiles.Matches(save.Version, version));
        Assert.Equal(data, save.Data);
        Assert.Equal(data, SaveFiles.Fit(save, [], "main"));
    }

    [Fact]
    public void DesmumeBecomesPlainAndBack()
    {
        var plain = Save(GameVersion.B2);
        var dsv = SaveFiles.Fit(plain, [], "Platino.dsv");
        Assert.Equal(0x8007A, dsv.Length);
        var back = SaveFiles.Read(dsv, "Platino.dsv", Date)!;
        Assert.Equal(plain.Data, back.Data);
        Assert.EndsWith(".sav", back.Name);
        Assert.Equal(plain.Data, SaveFiles.Fit(back, [], "Platino.sav"));
    }

    [Fact]
    public void ClockStaysWithTheEmulator()
    {
        var plain = Save(GameVersion.E);
        byte[] clock = [.. Enumerable.Range(1, 16).Select(z => (byte)z)];
        var fromPc = SaveFiles.Read([.. plain.Data, .. new byte[16]], "x.sav", Date)!;
        Assert.Equal(plain.Data, fromPc.Data);
        byte[] old = [.. new byte[plain.Data.Length], .. clock];
        Assert.Equal([.. plain.Data, .. clock], SaveFiles.Fit(fromPc, old, "x.sav"));
    }

    [Fact]
    public void RejectsWhatIsNotASave()
    {
        Assert.Null(SaveFiles.Read([], "x.sav", Date));
        Assert.Null(SaveFiles.Read(new byte[0x80000], "x.sav", Date));
        var broken = Bytes(GameVersion.E);
        broken[0x100] ^= 0xFF;
        Assert.Null(SaveFiles.Read(broken, "x.sav", Date));
        Assert.False(SaveFiles.Matches(GameVersion.X, GameVersion.Y));
        Assert.True(SaveFiles.Matches(GameVersion.RBY, GameVersion.RD));
    }

    /// <summary>Visto en una partida real de 132 horas: el combate grabado no cuadraba y el juego la abría igual.</summary>
    [Fact]
    public void BrokenRecordedBattleIsNotABrokenSave()
    {
        var data = Bytes(GameVersion.E);
        data[0x1F100] ^= 1;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x1FFF8), 0x08012025);
        Assert.False(SaveBytes.Load(data, "x.sav")!.Save.ChecksumsValid);
        var save = SaveFiles.Read(data, "x.sav", Date)!;
        Assert.Equal(data, save.Data);
        Assert.Equal(data, SaveFiles.Fit(save, [], "x.srm"));
    }

    [Fact]
    public void PcNamesAreTheOnesEmulatorsLookFor()
    {
        Assert.Equal("main", SaveFiles.GetPcName(new("x", Date, GameVersion.UM, "", "", []), "Ultraluna.3ds"));
        Assert.Equal("SaveData.bin", SaveFiles.GetPcName(Save(GameVersion.BD), null));
        Assert.Equal("Platino (Spain).sav", SaveFiles.GetPcName(Save(GameVersion.B2), "Platino (Spain).nds"));
    }

    [Fact]
    public void ArchiveKeepsSavesAndSkipsRepeats()
    {
        StoredSave a = Save(GameVersion.B2), b = Save(GameVersion.E);
        var zip = SaveArchive.Add(SaveArchive.Add([], a), b);
        zip = SaveArchive.Add(zip, a);
        var (saves, unknown) = SaveArchive.List(zip);
        Assert.Equal((2, 0), (saves.Count, unknown));
        Assert.Equal(a.Data, SaveArchive.Get(zip, a.Name));
        Assert.Equal(a.Id, saves.Single(z => z.Version == a.Version).Id);
        Assert.Equal(Date, saves[0].Date);
        var left = SaveArchive.List(SaveArchive.Remove(zip, a.Name)).Saves;
        Assert.Equal(b.Name, Assert.Single(left).Name);
        Assert.Empty(SaveArchive.List([]).Saves);
    }

    [Theory]
    [InlineData("/x/sdmc/Nintendo 3DS/0/0/title/00040000/001b5100/data/00000001/main", GameVersion.UM, true)]
    [InlineData("/x/sdmc/Nintendo 3DS/0/0/title/00040000/001b5100/data/00000001/main", GameVersion.US, false)]
    [InlineData("/x/user/save/0000000000000000/AB/01008DB008C2C000/main", GameVersion.SH, true)]
    [InlineData("/x/load/01008DB008C2C000/mod/exefs/main", GameVersion.SH, false)] // mod, no partida
    public void KnowsWhereEmulatorsSave(string path, GameVersion version, bool expected) => Assert.Equal(expected, RomIdentifier.IsSavePath(path, version));

    private sealed class FailingFile : ISaveSource
    {
        public byte[] Data = [1, 2, 3];
        private bool _failed;
        public string Name => "x";
        public byte[] Read() => Data;
        public void Write(byte[] data)
        {
            Data = _failed ? data : data[..1];
            if (!_failed)
            {
                _failed = true;
                throw new IOException("sin espacio");
            }
        }
    }

    [Fact]
    public void FailedReplaceRestoresOldSave()
    {
        var file = new FailingFile();
        Assert.NotNull(SaveTransaction.Replace(file, [1, 2, 3], [9, 9, 9]));
        Assert.Equal([1, 2, 3], file.Data);
        Assert.Null(SaveTransaction.Replace(file, [1, 2, 3], [9, 9, 9]));
        Assert.Equal([9, 9, 9], file.Data);
    }

    [Fact]
    public void ForeignZipIsNeverTouched()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            zip.CreateEntry("fotos/uno.jpg");
        Assert.Throws<InvalidDataException>(() => SaveArchive.List(stream.ToArray()));
        Assert.Throws<InvalidDataException>(() => SaveArchive.Add(stream.ToArray(), Save(GameVersion.B2)));
    }
}
