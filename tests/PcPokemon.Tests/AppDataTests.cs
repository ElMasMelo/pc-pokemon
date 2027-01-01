using System.IO.Compression;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.Tests;

public sealed class AppDataTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datos").FullName;
    private readonly string? _before = Passport.Folder;

    public AppDataTests() => Use("a");

    public void Dispose()
    {
        (Passport.Folder, Diary.Path) = (_before, null);
        Directory.Delete(_root, true);
    }

    private void Use(string phone)
    {
        Directory.CreateDirectory(Path.Combine(_root, phone));
        Passport.Folder = Path.Combine(_root, phone, "origen");
        Diary.Path = Path.Combine(_root, phone, "diario.jsonl");
    }

    private static (PKM Before, PKM After) Travel()
    {
        var sav = TradeTests.Sav(GameVersion.Pt);
        var before = ReturnTests.PutLegal(sav, Species.Piplup, GameVersion.Pt);
        var after = TradeService.Transfer(sav, new(false, 0), TradeTests.Sav(GameVersion.B), new(false, 0)).Dest!.GetBoxSlotAtIndex(0);
        return (before, after);
    }

    private static MemoryStream Export()
    {
        var output = new MemoryStream();
        AppData.Export(output, new Dictionary<string, string> { ["hecho-x"] = "1", ["ruta-fijada"] = "y", ["bank-key"] = "secreto" });
        return new(output.ToArray());
    }

    [Fact]
    public void Ida_y_vuelta_a_otro_telefono()
    {
        var (before, after) = Travel();
        Diary.Add("c1", new(2027, 1, 1), before, after, "Platino", "Negro");
        var zip = Export();
        Use("b");
        var result = AppData.Import(zip);
        Assert.Equal((1, 1, 0), (result.Passports, result.Travels, result.Rejected));
        Assert.Equal(["hecho-x", "ruta-fijada"], result.Marks.Keys.Order()); // la clave del banco no entra
        Assert.Equal("Platino", Assert.Single(Diary.Of(after)).From);
        Assert.Equal(4, Assert.Single(Passport.GetPast(after)).Generation);
        result = AppData.Import(new MemoryStream(zip.ToArray()));
        Assert.Equal((0, 0, 0), (result.Passports, result.Travels, result.Rejected)); // repetirlo no duplica nada
    }

    [Fact]
    public void Rechaza_registros_editados_o_ajenos()
    {
        var (before, after) = Travel();
        var bad = before.Clone();
        bad.Move1 = (ushort)Move.SpacialRend;
        bad.RefreshChecksum();
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            Write("marcas.json", "{}"u8.ToArray());
            Write($"origen/{Passport.Key(after)}.pk4", Bank.Serialize(bad));
            Write("origen/00000001-00000001.pk4", Bank.Serialize(before)); // legal, pero con la identidad de otro
            Write("origen/../../fuera.pk4", Bank.Serialize(before));
            void Write(string name, byte[] data) { using var s = zip.CreateEntry(name).Open(); s.Write(data); }
        }
        Use("b");
        output.Position = 0;
        var result = AppData.Import(output);
        Assert.Equal((0, 3), (result.Passports, result.Rejected));
        Assert.Empty(Passport.GetPast(after));
        Assert.DoesNotContain(Directory.GetFiles(_root, "*", SearchOption.AllDirectories), z => z.Contains("fuera"));
    }

    [Fact]
    public void Un_zip_cualquiera_no_se_acepta()
    {
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            zip.CreateEntry("foto.png");
        output.Position = 0;
        Assert.Throws<InvalidDataException>(() => AppData.Import(output));
    }

    [Fact]
    public void Deshacer_borra_el_viaje_y_Game_Boy_conserva_los_suyos()
    {
        var red = ReturnTests.PutLegal(TradeTests.Sav(GameVersion.RD), Species.Pidgey, GameVersion.RD);
        var sun = TransferRules.Check(red, TradeTests.Sav(GameVersion.US)).Pokemon!;
        Diary.Add("c1", new(2027, 1, 1), red, red, "Rojo", "Cristal");
        Diary.Add("c2", new(2027, 1, 2), red, sun, "Cristal", "Ultrasol");
        File.AppendAllText(Diary.Path!, "{\"Change\":\"c3\",\"Da\n"); // se apagó a mitad de la escritura
        Assert.Equal(["Cristal", "Ultrasol"], Diary.Of(sun).Select(z => z.To));
        Diary.Remove(["c2"]);
        Assert.Empty(Diary.Of(sun));
        Assert.Equal("Cristal", Assert.Single(Diary.Of(red)).To);
    }
}
