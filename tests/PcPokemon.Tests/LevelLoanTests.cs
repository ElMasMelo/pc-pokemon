using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.Tests;

public sealed class LevelLoanTests : IDisposable
{
    private static readonly Slot First = new(false, 0);
    private readonly string _folder = Directory.CreateTempSubdirectory("niveles").FullName;

    public LevelLoanTests()
    {
        Passport.Folder = Path.Combine(_folder, "origen");
        LevelLoan.Path = Path.Combine(_folder, "niveles.json");
    }

    public void Dispose()
    {
        (Passport.Folder, LevelLoan.Path) = (null, null);
        Directory.Delete(_folder, true);
    }

    /// <summary>Legal, con ese nivel y los cuatro últimos movimientos que aprendería.</summary>
    private static PKM PutAt(SaveFile sav, Species caught, GameVersion version, byte level, Species? evolved = null)
    {
        var pk = ReturnTests.PutLegal(sav, caught, version);
        if (evolved is { } species)
            Evolve(pk, species);
        var moves = new ushort[4];
        GameData.GetLearnSource(version).GetLearnset(pk.Species, pk.Form).SetEncounterMoves(level, moves);
        pk.SetMoves(moves);
        pk.HealPP();
        return Put(sav, pk, level);
    }

    private static void Evolve(PKM pk, Species species)
    {
        int ability = pk.Format >= 4 ? pk.PersonalInfo is IPersonalAbility pi ? pi.GetIndexOfAbility(pk.Ability) : -1 : -1;
        pk.Species = (ushort)species;
        if (ability >= 0)
            pk.RefreshAbility(ability);
        pk.ClearNickname();
    }

    private static PKM Put(SaveFile sav, PKM pk, byte level)
    {
        pk.CurrentLevel = level;
        if (pk is PB7 letsGo) // en Let's Go cada nivel sube un valor de despertar
            (letsGo.AV_HP, letsGo.AV_ATK, letsGo.AV_DEF, letsGo.AV_SPA, letsGo.AV_SPD, letsGo.AV_SPE) = (100, 100, 100, 100, 100, 100);
        pk.ResetPartyStats();
        if (pk is ICombatPower power)
            power.ResetCP();
        if (pk is PA9 za)
            za.SetPlusFlags(za, (IPermitPlus)za.PersonalInfo, PlusRecordApplicatorOption.LegalCurrent);
        pk.RefreshChecksum();
        sav.SetBoxSlotAtIndex(pk, 0);
        pk = sav.GetBoxSlotAtIndex(0);
        Assert.True(new LegalityAnalysis(pk).Valid, new LegalityAnalysis(pk).Report());
        return pk;
    }

    private static TradeOutcome Move(SaveFile from, SaveFile to, bool lower = true)
    {
        var r = TradeService.Transfer(from, First, to, First, lower);
        Assert.True(r.Success, r.Error);
        LevelLoan.Apply(r.Loans);
        return r;
    }

    private static ushort[] Moves(PKM pk) => [pk.Move1, pk.Move2, pk.Move3, pk.Move4];

    [Theory]
    [InlineData(GameVersion.RD, Species.Pidgey, GameVersion.GN)]
    [InlineData(GameVersion.RD, Species.Pidgey, GameVersion.C)]
    [InlineData(GameVersion.RD, Species.Pidgey, GameVersion.US)]
    [InlineData(GameVersion.C, Species.Sentret, GameVersion.GD)]
    [InlineData(GameVersion.E, Species.Zigzagoon, GameVersion.E)]
    [InlineData(GameVersion.E, Species.Sandshrew, GameVersion.FR)]
    [InlineData(GameVersion.E, Species.Sandshrew, GameVersion.Stadium)]
    [InlineData(GameVersion.E, Species.Zigzagoon, GameVersion.Pt)]
    [InlineData(GameVersion.Pt, Species.Bidoof, GameVersion.HG)]
    [InlineData(GameVersion.HG, Species.Sentret, GameVersion.B)]
    [InlineData(GameVersion.B, Species.Lillipup, GameVersion.W2)]
    [InlineData(GameVersion.B, Species.Lillipup, GameVersion.X)]
    [InlineData(GameVersion.X, Species.Bunnelby, GameVersion.OR)]
    [InlineData(GameVersion.X, Species.Bunnelby, GameVersion.US)]
    [InlineData(GameVersion.US, Species.Yungoos, GameVersion.SN)]
    [InlineData(GameVersion.GP, Species.Charmander, GameVersion.GE)]
    [InlineData(GameVersion.SW, Species.Skwovet, GameVersion.SH)]
    [InlineData(GameVersion.SW, Species.Charmander, GameVersion.SL)]
    [InlineData(GameVersion.BD, Species.Starly, GameVersion.SP)]
    [InlineData(GameVersion.PLA, Species.Starly, GameVersion.PLA)]
    [InlineData(GameVersion.SL, Species.Lechonk, GameVersion.VL)]
    [InlineData(GameVersion.ZA, Species.Chikorita, GameVersion.ZA, 56)] // lleva anotados los movimientos dominados hasta ahí
    public void Entra_a_50_y_sale_con_su_nivel(GameVersion home, Species species, GameVersion away, int expected = 50)
    {
        var a = TradeTests.Sav(home);
        PutAt(a, species, home, 78);
        var full = TradeService.Transfer(a, First, TradeTests.Sav(away), First).Dest!.GetBoxSlotAtIndex(0);

        var r = Move(a, TradeTests.Sav(away));
        var b = r.Dest!;
        var pk = b.GetBoxSlotAtIndex(0);
        Assert.True(pk.CurrentLevel == expected, string.Join("\n", r.Warnings));
        Assert.Equal(full.Nature, pk.Nature);
        Assert.Equal(new LegalityAnalysis(full).Valid, new LegalityAnalysis(pk).Valid);
        Assert.Equal((byte)78, LevelLoan.GetRealLevel(pk));
        Assert.Equal(Moves(pk).Distinct().Count(), Moves(pk).Length - Math.Max(0, Moves(pk).Count(z => z == 0) - 1));

        pk.CurrentLevel = 56; // jugó con él
        pk.RefreshChecksum();
        b.SetBoxSlotAtIndex(pk, 0);
        var back = TradeService.GetLeaving(b, First);
        Assert.Equal(full.EXP, back.EXP);
        Assert.Equal(Moves(full).Order(), Moves(back).Order());
        Assert.Equal(new LegalityAnalysis(full).Valid, new LegalityAnalysis(back).Valid);

        pk.CurrentLevel = 80; // superó su nivel real: nunca baja
        pk.RefreshChecksum();
        b.SetBoxSlotAtIndex(pk, 0);
        Assert.Equal(80, TradeService.GetLeaving(b, First).CurrentLevel);
    }

    [Fact]
    public void Cambia_solo_los_movimientos_que_no_puede_tener()
    {
        var a = TradeTests.Sav(GameVersion.HG);
        PutAt(a, Species.Dratini, GameVersion.HG, 78, Species.Dragonite);
        Assert.Equal(55, Move(a, TradeTests.Sav(GameVersion.Pt)).Dest!.GetBoxSlotAtIndex(0).CurrentLevel); // Dragonair evoluciona al 55

        var before = PutAt(a, Species.Lapras, GameVersion.HG, 78);
        var r = Move(a, TradeTests.Sav(GameVersion.Pt));
        var pk = r.Dest!.GetBoxSlotAtIndex(0);
        Assert.Equal(50, pk.CurrentLevel);
        Assert.NotEmpty(Moves(before).Except(Moves(pk)));
        Assert.NotEmpty(Moves(before).Intersect(Moves(pk)));
        Assert.Contains(r.Warnings, z => z.Contains("en su lugar usará"));
        Assert.True(new LegalityAnalysis(pk).Valid);

        // Un movimiento que le enseñaste allí se queda; los demás vuelven.
        int slot = Array.FindIndex(Moves(pk), z => !Moves(before).Contains(z));
        pk.SetMove(slot, (ushort)PKHeX.Core.Move.Surf);
        pk.HealPP();
        pk.RefreshChecksum();
        r.Dest.SetBoxSlotAtIndex(pk, 0);
        var back = TradeService.GetLeaving(r.Dest, First);
        Assert.Contains((ushort)PKHeX.Core.Move.Surf, Moves(back));
        Assert.Equal(3, Moves(back).Intersect(Moves(before)).Count());
        Assert.True(new LegalityAnalysis(back).Valid, new LegalityAnalysis(back).Report());
    }

    [Fact]
    public void De_juego_en_juego_parte_siempre_del_nivel_real()
    {
        var a = TradeTests.Sav(GameVersion.E);
        PutAt(a, Species.Zigzagoon, GameVersion.E, 78);
        var fr = Move(a, TradeTests.Sav(GameVersion.FR)).Dest!;
        var pt = Move(fr, TradeTests.Sav(GameVersion.Pt)).Dest!;
        Assert.Equal((50, 50), (pt.GetBoxSlotAtIndex(0).CurrentLevel, pt.GetBoxSlotAtIndex(0).MetLevel));
        Assert.Single(LevelLoan.All()); // el de Rojo Fuego se cerró
        var pk = pt.GetBoxSlotAtIndex(0);
        Evolve(pk, Species.Linoone); // evolucionó allí
        pk.CurrentLevel = 51;
        pk.RefreshChecksum();
        pt.SetBoxSlotAtIndex(pk, 0);
        var b = Move(pt, TradeTests.Sav(GameVersion.B), lower: false).Dest!.GetBoxSlotAtIndex(0);
        Assert.Equal(((ushort)Species.Linoone, 78), (b.Species, b.CurrentLevel));
        Assert.True(new LegalityAnalysis(b).Valid, new LegalityAnalysis(b).Report());
        Assert.Empty(LevelLoan.All());
    }

    [Fact]
    public void Vuelve_a_un_juego_anterior_a_50()
    {
        var a = TradeTests.Sav(GameVersion.Pt);
        PutAt(a, Species.Bidoof, GameVersion.Pt, 78, Species.Bibarel);
        var b = Move(a, TradeTests.Sav(GameVersion.B), lower: false).Dest!;
        var pk = Move(b, TradeTests.Sav(GameVersion.Pt)).Dest!.GetBoxSlotAtIndex(0);
        Assert.Equal(50, pk.CurrentLevel);
        Assert.True(new LegalityAnalysis(pk).Valid, new LegalityAnalysis(pk).Report());
    }

    [Fact]
    public void De_Game_Boy_a_GBA_respeta_la_evolucion()
    {
        var a = TradeTests.Sav(GameVersion.C);
        PutAt(a, Species.Dratini, GameVersion.C, 78, Species.Dragonite);
        var r = Move(a, TradeTests.Sav(GameVersion.E));
        Assert.Equal(55, r.Dest!.GetBoxSlotAtIndex(0).CurrentLevel);
        var ds = Move(r.Dest, TradeTests.Sav(GameVersion.Pt)).Dest!; // ya marcado como ilegal
        Assert.Equal(55, ds.GetBoxSlotAtIndex(0).CurrentLevel);
        Assert.Equal(78, TradeService.GetLeaving(ds, First).CurrentLevel);
    }

    [Fact]
    public void El_que_no_pasa_de_50_o_no_puede_bajar_entra_igual()
    {
        var a = TradeTests.Sav(GameVersion.E);
        PutAt(a, Species.Zigzagoon, GameVersion.E, 40);
        var r = Move(a, TradeTests.Sav(GameVersion.FR));
        Assert.Equal(40, r.Dest!.GetBoxSlotAtIndex(0).CurrentLevel);
        Assert.Empty(r.Warnings);

        PutAt(a, Species.Zigzagoon, GameVersion.E, 78);
        var pt = Move(a, TradeTests.Sav(GameVersion.Pt), lower: false).Dest!; // allí quedó registrado al 78
        r = Move(pt, TradeTests.Sav(GameVersion.HG));
        Assert.Equal(78, r.Dest!.GetBoxSlotAtIndex(0).CurrentLevel);
        Assert.Contains("Entrará con su nivel 78", Assert.Single(r.Warnings));
        Assert.Empty(LevelLoan.All());
    }

    [Fact]
    public void Un_intercambio_baja_a_los_dos()
    {
        var (a, b) = (TradeTests.Sav(GameVersion.E), TradeTests.Sav(GameVersion.FR));
        PutAt(a, Species.Zigzagoon, GameVersion.E, 78);
        PutAt(b, Species.Pidgey, GameVersion.FR, 60);
        var r = TradeService.Trade(a, First, b, First, lower: true);
        LevelLoan.Apply(r.Loans);
        Assert.Equal((50, 50), (r.Source!.GetBoxSlotAtIndex(0).CurrentLevel, r.Dest!.GetBoxSlotAtIndex(0).CurrentLevel));
        Assert.Equal((60, 78), (TradeService.GetLeaving(r.Source, First).CurrentLevel, TradeService.GetLeaving(r.Dest, First).CurrentLevel));
    }

    [Fact]
    public void Una_partida_mas_vieja_u_otro_Pokemon_no_suben()
    {
        var a = TradeTests.Sav(GameVersion.E);
        var old = PutAt(a, Species.Zigzagoon, GameVersion.E, 45).Clone();
        PutAt(a, Species.Zigzagoon, GameVersion.E, 78);
        var fr = Move(a, TradeTests.Sav(GameVersion.FR)).Dest!;
        var pk = fr.GetBoxSlotAtIndex(0);
        Assert.NotNull(LevelLoan.Find(pk));
        pk.EXP -= 5000;
        Assert.Null(LevelLoan.Find(pk));
        pk = fr.GetBoxSlotAtIndex(0);
        pk.Species = (ushort)Species.Sandshrew;
        Assert.Null(LevelLoan.Find(pk));
        Assert.Null(LevelLoan.Find(old));
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Deshacer_y_rehacer_devuelven_el_registro(bool left)
    {
        var a = TradeTests.Sav(GameVersion.E);
        PutAt(a, Species.Zigzagoon, GameVersion.E, 78);
        var files = new Dictionary<string, MemoryFile> { ["A"] = new(SaveBytes.Serialize(a)), ["B"] = new(SaveBytes.Serialize(TradeTests.Sav(GameVersion.FR))) };
        var history = new History(Path.Combine(_folder, "copias"));
        var bank = Bank.Open(Path.Combine(_folder, "banco"));

        var enter = Commit("A", (x, y) => TradeService.MoveMany(x.Save, null, [First], y!.Save, 0, true), "B");
        Assert.Equal((byte)78, LevelLoan.GetRealLevel(Get("B")));
        if (left)
            UndoLeave();
        else
            UndoEnter();

        void UndoLeave()
        {
            var leave = Commit("B", (x, _) => TradeService.MoveMany(x.Save, bank, [First], null, 0), null);
            Assert.Equal(78, bank.Get(0)!.CurrentLevel);
            Assert.Empty(LevelLoan.All());

            Assert.Null(Undo(leave)); // vuelve al juego, a 50 y con su registro
            Assert.Equal((50, (byte?)78), (Get("B").CurrentLevel, LevelLoan.GetRealLevel(Get("B"))));
            Assert.Null(Undo(history.List()[^1])); // y el banco otra vez
            Assert.Equal((1, 0), (bank.Count, LevelLoan.All().Count));
        }

        void UndoEnter()
        {
            files["A"].Broken = true;
            Assert.NotNull(Undo(enter)); // falla la escritura: todo queda como estaba
            Assert.Equal((byte)78, LevelLoan.GetRealLevel(Get("B")));
            Assert.Null(Undo(enter));
            Assert.Equal(78, Get("A").CurrentLevel);
            Assert.Empty(LevelLoan.All());
            Assert.Null(Undo(history.List()[^1])); // rehacer
            Assert.Equal((byte)78, LevelLoan.GetRealLevel(Get("B")));
        }

        string? Undo(Change change) => history.Undo(change, z => files[z.Path], bank);
        PKM Get(string name) => Open(name).Save.GetBoxSlotAtIndex(0);
        OpenSave Open(string name) => OpenSave.Open(files[name], "x.srm")!;
        Change Commit(string from, Func<OpenSave, OpenSave?, BatchOutcome> move, string? to)
        {
            var (x, y) = (Open(from), to is null ? null : Open(to));
            var r = move(x, y);
            Assert.Empty(r.Rejected);
            OpenSave[] saves = y is null ? [x] : [x, y];
            var change = history.Record(from, [.. new[] { from, to }.OfType<string>().Zip(saves, (n, s) => (new SavedFile(n, n, n, null, ""), s.Original))],
                to is null ? r.Moved.Select(z => BankItem.Of(z.Pokemon)) : [], [], r.Loans.Keys);
            LevelLoan.Apply(r.Loans);
            Assert.Null(y is null ? SaveTransaction.CommitDeposit(x, r.Source!, bank, [.. r.Moved.Select(z => (z.To, z.Pokemon))], (_, _) => { })
                : SaveTransaction.Commit(x, r.Source!, y, r.Dest!, (_, _) => { }));
            return change;
        }
    }

    [Fact]
    public void Viaja_en_la_copia_de_datos_y_rechaza_lo_imposible()
    {
        var a = TradeTests.Sav(GameVersion.E);
        PutAt(a, Species.Zigzagoon, GameVersion.E, 78);
        var pk = Move(a, TradeTests.Sav(GameVersion.FR)).Dest!.GetBoxSlotAtIndex(0);
        var good = LevelLoan.All().Single();
        LevelLoan.Apply(new Dictionary<string, Loan?> { ["../x.pk3"] = good.Value, ["00000000-00000000.pk3"] = good.Value! with { Real = uint.MaxValue } });
        var zip = new MemoryStream();
        AppData.Export(zip, new Dictionary<string, string>());
        LevelLoan.Path = Path.Combine(_folder, "otro.json");
        Assert.Equal(2, AppData.Import(new MemoryStream(zip.ToArray())).Rejected);
        Assert.Equal((byte)78, LevelLoan.GetRealLevel(pk));
    }

    [Fact]
    public void Lista_las_cintas_con_su_nombre_y_su_dibujo()
    {
        var sprites = Path.Combine(AppContext.BaseDirectory, "../../../../../src/PcPokemon.App/Assets/ribbon");
        var pk3 = new PK3 { RibbonCountG3Cool = 3, RibbonEffort = true };
        Assert.Equal(4, Ribbons.Of(pk3).Count);
        Assert.Empty(Ribbons.Of(new PK4()));
        PKM[] all = [pk3, new PK4(), new PK5(), new PK6 { RibbonCountMemoryContest = 40, RibbonCountMemoryBattle = 7 }, new PK7(), new PK8(), new PB8(), new PK9()];
        foreach (var pk in all)
        {
            foreach (var ribbon in RibbonInfo.GetRibbonInfo(pk).Where(z => z.Type == RibbonValueType.Boolean))
                ReflectUtil.SetValue(pk, ribbon.Name, true);
            Assert.All(Ribbons.Of(pk), z => Assert.True(!z.Name.StartsWith("Ribbon") && File.Exists(Path.Combine(sprites, z.Sprite + ".png")), $"{z.Name}: {z.Sprite}"));
        }
    }

    private sealed class MemoryFile(byte[] data) : ISaveSource
    {
        private byte[] _data = data;
        public bool Broken;
        public string Name => "x.srm";
        public byte[] Read() => (byte[])_data.Clone();
        public void Write(byte[] value)
        {
            if (Broken)
            {
                Broken = false;
                throw new IOException("sin espacio");
            }
            _data = (byte[])value.Clone();
        }
    }
}
