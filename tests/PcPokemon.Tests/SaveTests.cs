using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.Tests;

public class SaveTests
{
    private sealed class MemoryFile(byte[] data) : ISaveSource
    {
        public byte[] Data = data;
        public int FailAt = -1;
        private int _writes;
        public string Name => "x.srm";
        public byte[] Read() => (byte[])Data.Clone();
        public void Write(byte[] data)
        {
            if (_writes++ == FailAt)
            {
                Data = data[..100]; // escritura cortada a la mitad
                throw new IOException("sin espacio");
            }
            Data = (byte[])data.Clone();
        }
    }

    private static (OpenSave, MemoryFile) Make(GameVersion version, params Species[] species)
    {
        var sav = TradeTests.Sav(version);
        for (int i = 0; i < species.Length; i++)
            TradeTests.Put(sav, species[i], slot: new(false, i));
        var file = new MemoryFile(SaveBytes.Serialize(sav));
        return (OpenSave.Open(file, "x.srm")!, file);
    }

    [Fact]
    public void CommitWritesBothAndBacksUp()
    {
        var (a, fa) = Make(GameVersion.E, Species.Haunter, Species.Pidgey);
        var (b, fb) = Make(GameVersion.FR, Species.Gastly);
        var r = TradeService.Trade(a.Save, new(false, 0), b.Save, new(false, 0));
        var backups = new List<byte[]>();
        Assert.Null(SaveTransaction.Commit(a, r.Source!, b, r.Dest!, (_, d) => backups.Add(d)));
        Assert.Equal([a.Original, b.Original], backups);
        Assert.Equal((ushort)Species.Gastly, OpenSave.Open(fa, "x.srm")!.Save.GetBoxSlotAtIndex(0).Species);
        Assert.Equal((ushort)Species.Gengar, OpenSave.Open(fb, "x.srm")!.Save.GetBoxSlotAtIndex(0).Species);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedWriteLeavesBothUntouched(bool failSource)
    {
        var (a, fa) = Make(GameVersion.E, Species.Haunter);
        var (b, fb) = Make(GameVersion.FR, Species.Gastly);
        (failSource ? fa : fb).FailAt = 0;
        var r = TradeService.Trade(a.Save, new(false, 0), b.Save, new(false, 0));
        Assert.Contains("quedó como estaba", SaveTransaction.Commit(a, r.Source!, b, r.Dest!, (_, _) => { }));
        Assert.Equal(a.Original, fa.Data);
        Assert.Equal(b.Original, fb.Data);
    }

    [Fact]
    public void RefusesWhenChangedOnDiskOrBackupFails()
    {
        var (a, fa) = Make(GameVersion.E, Species.Haunter);
        var (b, fb) = Make(GameVersion.FR);
        var r = TradeService.Transfer(a.Save, new(false, 0), b.Save, new(false, 0));
        Assert.Contains("copia", SaveTransaction.Commit(a, r.Source!, b, r.Dest!, (_, _) => throw new IOException("copia")));
        Assert.Equal(b.Original, fb.Data);
        fa.Data[^1] ^= 1;
        Assert.Contains("cambió", SaveTransaction.Commit(a, r.Source!, b, r.Dest!, (_, _) => { }));
        Assert.Equal(b.Original, fb.Data);
    }

    [Fact]
    public void IdentifiesRoms()
    {
        static byte[] Rom(int offset, string text) { var d = new byte[0x8200]; System.Text.Encoding.ASCII.GetBytes(text).CopyTo(d, offset); return d; }
        Assert.Equal(GameVersion.E, RomIdentifier.Identify(".gba", 0x1000000, Rom(0xAC, "BPES"))!.Version);
        Assert.True(RomIdentifier.Identify(".gba", 0x2000000, Rom(0xAC, "BPRE"))!.Modified);
        Assert.Null(RomIdentifier.Identify(".gba", 0x1000000, Rom(0xAC, "AZLE"))!.Version);
        Assert.Equal(GameVersion.C, RomIdentifier.Identify(".gbc", 0x200000, Rom(0x134, "PM_CRYSTAL"))!.Version);
        Assert.Equal(GameVersion.HG, RomIdentifier.Identify(".nds", 1, Rom(0x0C, "IPKS"))!.Version);
        Assert.Equal(GameVersion.X, RomIdentifier.Identify(".3ds", 1, Rom(0x4150, "CTR-P-EKJA"))!.Version);
        Assert.Equal(GameVersion.Stadium, RomIdentifier.Identify(".z64", 1, Rom(0x3B, "NPOE"))!.Version);
        var little = new byte[0x8200];
        little[0] = 0x40;
        (little[0x3B ^ 3], little[0x3C ^ 3], little[0x3D ^ 3], little[0x3E ^ 3]) = ((byte)'N', (byte)'P', (byte)'3', (byte)'E');
        Assert.Equal(GameVersion.Stadium2, RomIdentifier.Identify(".n64", 1, little)!.Version);
        Assert.Equal(GameVersion.SL, RomIdentifier.Identify("Pokemon Scarlet [0100A3D008C5C000].nsp", 1, () => Stream.Null)!.Version);
        Assert.Null(RomIdentifier.Identify("Pokemon_Scarlet_[0100A3D008C5C800][v720896].nsp", 1, () => Stream.Null)); // actualización
        Assert.True(Package("0100a3d008c5c800")!.UpdateOnly); // el nombre no lo dice, su tíquet sí
        Assert.False(Package("0100a3d008c5c000")!.UpdateOnly);
        Assert.Null(Package("0100a3d008c5d001")); // DLC

        static RomInfo? Package(string id) => RomIdentifier.Identify("Pokémon_Scarlet.nsp", 1, () => new MemoryStream(System.Text.Encoding.ASCII.GetBytes($"PFS0....{id}0000000000000011.tik")));
    }

    [Fact]
    public void StadiumDeM64PlusSeLeeYSeGuardaConSuOrdenDeBytes()
    {
        static byte[] Swap(byte[] data)
        {
            data = (byte[])data.Clone();
            for (int i = 0; i < data.Length; i += 4)
                Array.Reverse(data, i, 4);
            return data;
        }
        var file = Swap(SaveBytes.Serialize(TradeTests.Sav(GameVersion.Stadium)));
        var loaded = SaveBytes.Load(file, "Pokemon Stadium (S) [!].fla")!;
        Assert.Equal(GameVersion.Stadium, loaded.Save.Version);
        loaded.Save.SetBoxSlotAtIndex(new PK1 { Species = (int)Species.Charmander, CurrentLevel = 5 }, 0);
        var written = loaded.Export(loaded.Save);
        Assert.Equal(file[^16..], written[^16..]); // lo que no se tocó sigue en el mismo orden
        Assert.Equal((ushort)Species.Charmander, SaveBytes.Load(written, "x.fla")!.Save.GetBoxSlotAtIndex(0).Species);
    }
}
