using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.Tests;

public sealed class HistoryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("historial").FullName;
    private readonly Dictionary<string, MemoryFile> _files = [];
    private readonly Bank _bank;
    private readonly History _history;

    public HistoryTests()
    {
        _bank = Bank.Open(Path.Combine(_folder, "banco"));
        _history = new(Path.Combine(_folder, "copias"));
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private sealed class MemoryFile(byte[] data) : ISaveSource
    {
        public byte[] Data = data;
        public bool Broken;
        public string Name => "x.srm";
        public byte[] Read() => (byte[])Data.Clone();
        public void Write(byte[] value)
        {
            if (Broken)
            {
                Broken = false;
                throw new IOException("sin espacio");
            }
            Data = (byte[])value.Clone();
        }
    }

    private byte[] Make(string name, GameVersion version, params Species[] species)
    {
        var sav = TradeTests.Sav(version);
        for (int i = 0; i < species.Length; i++)
            TradeTests.Put(sav, species[i], slot: new(false, i));
        return (_files[name] = new(SaveBytes.Serialize(sav))).Read();
    }

    private OpenSave Open(string name) => OpenSave.Open(_files[name], "x.srm")!;
    private static SavedFile Ref(string name) => new(name, name, name, null, "");
    private string? Undo(Change change) => _history.Undo(change, z => _files[z.Path], _bank);

    private Change Transfer(string from, string to)
    {
        var (a, b) = (Open(from), Open(to));
        var r = TradeService.MoveMany(a.Save, null, [new(false, 0)], b.Save, 0);
        var change = _history.Record($"{from} a {to}", [(Ref(from), a.Original), (Ref(to), b.Original)], [], []);
        Assert.Null(SaveTransaction.Commit(a, r.Source!, b, r.Dest!, (_, _) => { }));
        return change;
    }

    private Change Deposit(string from)
    {
        var a = Open(from);
        var r = TradeService.MoveMany(a.Save, _bank, [new(false, 0)], null, 0);
        var change = _history.Record($"{from} al banco", [(Ref(from), a.Original)], r.Moved.Select(z => BankItem.Of(z.Pokemon)), []);
        Assert.Null(SaveTransaction.CommitDeposit(a, r.Source!, _bank, [.. r.Moved.Select(z => (z.To, z.Pokemon))], (_, _) => { }));
        return change;
    }

    private Change Withdraw(string to)
    {
        var b = Open(to);
        var r = TradeService.MoveMany(null, _bank, [new(false, 0)], b.Save, 0);
        var change = _history.Record($"banco a {to}", [(Ref(to), b.Original)], [], r.Moved.Select(z => BankItem.Of(z.Pokemon)));
        Assert.Null(SaveTransaction.CommitWithdraw(_bank, r.Moved.Select(z => z.From.Index), b, r.Dest!, (_, _) => { }));
        return change;
    }

    [Fact]
    public void UndoRestoresBothSidesAndLaterChanges()
    {
        byte[] a = Make("A", GameVersion.E, Species.Haunter), b = Make("B", GameVersion.FR), c = Make("C", GameVersion.E), d = Make("D", GameVersion.E, Species.Pidgey), e = Make("E", GameVersion.FR);
        var first = Transfer("A", "B");
        Transfer("B", "C"); // depende del primero
        Transfer("D", "E"); // no tiene relación
        var after = _files["E"].Read();
        Assert.Equal(2, _history.GetPlan(first).Count);
        Assert.Null(Undo(first));
        Assert.Equal([a, b, c], new[] { _files["A"].Data, _files["B"].Data, _files["C"].Data });
        Assert.Equal(after, _files["E"].Data);

        Assert.Null(Undo(_history.List()[^1])); // deshacer también se puede deshacer
        Assert.Equal((ushort)Species.Haunter, Open("C").Save.GetBoxSlotAtIndex(0).Species);
        Assert.Equal(0, Open("A").Save.GetBoxSlotAtIndex(0).Species);
    }

    [Fact]
    public void UndoDepositFollowsPokemonThatLeftTheBank()
    {
        byte[] a = Make("A", GameVersion.E, Species.Haunter), b = Make("B", GameVersion.FR);
        var deposit = Deposit("A");
        Withdraw("B");
        Assert.Null(Undo(deposit));
        Assert.Equal(a, _files["A"].Data);
        Assert.Equal(b, _files["B"].Data);
        Assert.Equal(0, _bank.Count);
    }

    [Fact]
    public void UndoMovesPokemonInAndOutOfTheBank()
    {
        Make("A", GameVersion.E, Species.Haunter);
        byte[] b = Make("B", GameVersion.FR);
        var deposit = Deposit("A");
        var withdraw = Withdraw("B");
        Assert.Null(Undo(withdraw));
        Assert.Equal(b, _files["B"].Data);
        Assert.Equal((ushort)Species.Haunter, _bank.Get(0)!.Species);
        Assert.Null(Undo(deposit));
        Assert.Equal((0, (ushort)Species.Haunter), (_bank.Count, Open("A").Save.GetBoxSlotAtIndex(0).Species));
    }

    [Fact]
    public void FailedUndoLeavesEverythingAsItWas()
    {
        Make("A", GameVersion.E, Species.Haunter);
        Make("B", GameVersion.FR);
        Deposit("A");
        var withdraw = Withdraw("B");
        var now = _files["B"].Read();
        _files["B"].Broken = true;
        Assert.Contains("quedó como estaba", Undo(withdraw));
        Assert.Equal(now, _files["B"].Data);
        Assert.Equal(0, _bank.Count);
    }

    [Fact]
    public void PruneNeverLeavesAGap()
    {
        Make("A", GameVersion.E, Species.Haunter, Species.Pidgey);
        foreach (var name in new[] { "B", "C", "D", "E" })
            Make(name, GameVersion.E);
        var first = Transfer("A", "B");
        Transfer("B", "C");
        Transfer("C", "D");
        _history.Prune();
        Assert.Equal(3, _history.List().Count); // ninguna partida tiene dos cambios más nuevos
        Transfer("D", "C"); // C ya tiene dos posteriores a su primer cambio
        _history.Prune();
        Assert.DoesNotContain(_history.List(), z => z.Id == first.Id); // cae con el eslabón del que dependía
        Assert.Equal(2, _history.List().Count);
    }

    [Fact]
    public void ReadsBackupsFromOlderVersionsInPairs()
    {
        byte[] a = Make("A", GameVersion.E, Species.Haunter), b = Make("B", GameVersion.FR);
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "copias")).FullName;
        foreach (var (name, data) in new[] { ("A", a), ("B", b) })
        {
            File.WriteAllBytes(Path.Combine(folder, $"2026-01-01 10-00-00-00{name} {name}.bak"), data);
            File.WriteAllLines(Path.Combine(folder, $"2026-01-01 10-00-00-00{name} {name}.txt"), [name, name, name, ""]);
        }
        Transfer("A", "B");
        var old = _history.List()[0];
        Assert.True(old is { Legacy: true, Files.Length: 2 });
        Assert.Null(Undo(old));
        Assert.Equal([a, b], new[] { _files["A"].Data, _files["B"].Data });
    }

    [Fact]
    public void MovesManyAndLeavesTheOnesThatCannotGo()
    {
        var emerald = TradeTests.Sav(GameVersion.E);
        TradeTests.Put(emerald, Species.Charmander, slot: new(false, 0));
        TradeTests.Put(emerald, Species.Treecko, slot: new(false, 1));
        TradeTests.Put(emerald, Species.Pidgey, slot: new(false, 2));
        var r = TradeService.MoveMany(emerald, null, [new(false, 0), new(false, 1), new(false, 2)], TradeTests.Sav(GameVersion.Stadium), 0);
        Assert.Equal(2, r.Moved.Count);
        Assert.Contains("Treecko", Assert.Single(r.Rejected));
        Assert.Equal([0, (int)Species.Treecko, 0], Enumerable.Range(0, 3).Select(i => (int)r.Source!.GetBoxSlotAtIndex(i).Species));
        Assert.Equal(2, Collection.Read(r.Dest!).Count(z => z.Pokemon.Species is (ushort)Species.Charmander or (ushort)Species.Pidgey));
    }

    [Fact]
    public void NeverEmptiesTheParty()
    {
        var sav = TradeTests.Sav(GameVersion.E);
        int party = sav.PartyCount;
        for (int i = party; i < 3; i++)
            TradeTests.Put(sav, Species.Pidgey, slot: new(true, i));
        var r = TradeService.MoveMany(sav, null, Enumerable.Range(0, sav.PartyCount).Select(i => new Slot(true, i)), TradeTests.Sav(GameVersion.FR), 0);
        Assert.Equal(1, r.Source!.PartyCount);
        Assert.Single(r.Rejected);
    }

    [Fact]
    public void ListsReadyTradeEvolutions()
    {
        var sav = TradeTests.Sav(GameVersion.E);
        Assert.Equal((ushort)Species.Gengar, Collection.GetTradeEvolution(TradeTests.Put(sav, Species.Haunter), sav)!.Value.Species);
        Assert.Null(Collection.GetTradeEvolution(TradeTests.Put(sav, Species.Onix), sav)); // le falta el objeto
        Assert.NotNull(Collection.GetTradeEvolution(TradeTests.Put(sav, Species.Onix, 199), sav));
        var white = TradeTests.Sav(GameVersion.W2);
        Assert.Equal(((ushort)Species.Escavalier, (ushort)Species.Shelmet), Collection.GetTradeEvolution(TradeTests.Put(white, Species.Karrablast), white));
    }

    [Fact]
    public void KnowsWhatExistsAndWhereItComesFrom()
    {
        var available = Collection.GetAvailable([TradeTests.Sav(GameVersion.RD).Personal, TradeTests.Sav(GameVersion.E).Personal]);
        Assert.Equal(386, available.Count);
        Assert.Equal([(ushort)Species.Haunter, (ushort)Species.Gastly], Collection.GetPreviousStages((ushort)Species.Gengar, EntityContext.Gen3).OrderDescending());
        Assert.NotEmpty(Habitat.Find((ushort)Species.Poochyena, GameVersion.E));
    }
}
