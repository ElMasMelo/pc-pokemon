using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.Tests;

public class PlanTests
{
    [Fact]
    public void Proximo_paso_salta_lo_hecho()
    {
        var pk = ReturnTests.PutLegal(TradeTests.Sav(GameVersion.RD), Species.Pidgey, GameVersion.RD);
        var plan = Journey.Plan(pk, GoalKind.League);
        Assert.Contains(GameVersion.RD, Journey.GetNext(plan, _ => false)!.Stage.Games);
        var next = Journey.GetNext(plan, z => z.Name is "Liga de Kanto" or "Castillo de los Líderes" or "Liga de Johto")!;
        Assert.Contains(GameVersion.C, next.Stage.Games);
        Assert.Equal("Rojo, en el Monte Plateado", Assert.Single(next.Goals).Goal.Name);
        Assert.NotEqual(StepState.Unofficial, next.State);
        Assert.Null(Journey.GetNext(plan.Where(z => z.Goals.All(g => g.Goal.Got is null)), _ => true));
    }

    [Fact]
    public void Plan_de_Pokedex_elige_la_via_mas_corta()
    {
        var sav = TradeTests.Sav(GameVersion.Pt);
        PKM[] all = [ReturnTests.PutLegal(sav, Species.Piplup, GameVersion.Pt), ReturnTests.PutLegal(TradeTests.Sav(GameVersion.D), Species.Turtwig, GameVersion.D), ReturnTests.PutLegal(TradeTests.Sav(GameVersion.B), Species.Patrat, GameVersion.B),
            ReturnTests.PutLegal(TradeTests.Sav(GameVersion.RD), Species.Pidgey, GameVersion.RD)];
        sav.SetCaught((ushort)Species.Piplup, true);
        var plan = DexPlan.Get(sav, all, z => z == 0).ToDictionary(z => (Species)z.Species);
        Assert.DoesNotContain(Species.Piplup, plan.Keys);
        Assert.DoesNotContain(Species.Patrat, plan.Keys); // no existe en Platino
        Assert.Equal((DexWay.Evolve, 0), (plan[Species.Prinplup].Way, plan[Species.Prinplup].From));
        Assert.Equal((DexWay.Bring, 1), (plan[Species.Turtwig].Way, plan[Species.Turtwig].From));
        Assert.NotEqual(DexWay.Bring, plan[Species.Pidgey].Way); // de Game Boy a DS no hay ruta oficial
        Assert.Equal(DexWay.Catch, plan[Species.Bidoof].Way);
        Assert.False(string.IsNullOrEmpty(plan[Species.Bidoof].Place));
    }

    private static PKM Make(SaveFile sav, Species species, byte gender, params ushort[] moves)
    {
        var pk = TradeTests.Put(sav, species);
        pk.Gender = gender;
        pk.SetMoves(moves);
        return pk;
    }

    [Theory]
    [InlineData(GameVersion.Pt, 0)] // la madre no enseña antes de Gen 6
    [InlineData(GameVersion.X, 1)]
    public void Parejas_de_crianza(GameVersion game, int fromMother)
    {
        var sav = TradeTests.Sav(game);
        Assert.True(Daycare.IsAvailable(sav));
        const ushort bodySlam = (ushort)Move.BodySlam, tackle = (ushort)Move.Tackle;
        var mother = Make(sav, Species.Ivysaur, 1, tackle);
        var egg = GameData.GetLearnSource(game).GetEggMoves((ushort)Species.Bulbasaur, 0).ToArray();
        PKM[] others = [Make(sav, Species.Charmander, 0, egg[0], bodySlam), Make(sav, Species.Charmander, 1, egg[0]), Make(sav, Species.Pidgey, 0, egg[0]),
            Make(sav, Species.Ditto, 2), Make(sav, Species.Mewtwo, 2), Make(sav, Species.Pichu, 0)];
        var couples = Daycare.GetCouples(mother, others, game);
        Assert.Equal([0, 3], couples.Select(z => z.Partner)); // otro sexo y mismo grupo, o Ditto; nunca legendarios ni crías
        Assert.Equal((ushort)Species.Bulbasaur, couples[0].Egg);
        Assert.Equal([egg[0]], couples[0].Moves);
        mother.SetMoves([egg[1]]);
        Assert.Equal(fromMother, Daycare.GetCouples(mother, [others[3]], game)[0].Moves.Count);
    }
}
