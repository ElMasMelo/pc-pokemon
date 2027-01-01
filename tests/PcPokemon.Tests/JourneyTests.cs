using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.Tests;

public class JourneyTests
{
    private static StepState State(IReadOnlyList<JourneyStep> plan, GameVersion game) => plan.Single(z => z.Stage.Games.Contains(game)).State;

    [Fact]
    public void Ruta_de_uno_de_Rojo()
    {
        var pk = ReturnTests.PutLegal(TradeTests.Sav(GameVersion.RD), Species.Pidgey, GameVersion.RD);
        var plan = Journey.Plan(pk, null, officialOnly: true);
        Assert.Equal(StepState.Here, State(plan, GameVersion.RD));
        Assert.Equal(StepState.Ahead, State(plan, GameVersion.C));
        Assert.Equal(StepState.Unofficial, State(plan, GameVersion.E));
        Assert.Equal(StepState.Ahead, State(plan, GameVersion.US));
        Assert.Equal(StepState.Closed, State(plan, GameVersion.GP));
    }

    [Fact]
    public void Ruta_de_Game_Boy_en_orden_de_salida()
    {
        var pk = ReturnTests.PutLegal(TradeTests.Sav(GameVersion.RD), Species.Charmander, GameVersion.RD);
        var plan = Journey.Plan(pk, null);
        var route = plan.Where(z => z.State is StepState.Here or StepState.Ahead).ToList();
        GameVersion[] order = [GameVersion.RD, GameVersion.C, GameVersion.E, GameVersion.FR, GameVersion.XD, GameVersion.Pt, GameVersion.HG, GameVersion.B, GameVersion.X, GameVersion.OR, GameVersion.US, GameVersion.SW, GameVersion.BD, GameVersion.SL];
        Assert.Equal(order, route.Select(z => z.Stage.Version).Where(order.Contains));
        Assert.DoesNotContain(plan, z => z.State == StepState.Unofficial);
        // El aviso empieza justo en el salto de Game Boy a GBA y ya no se quita.
        Assert.Equal(route.SkipWhile(z => z.Stage.Version != GameVersion.E), route.Where(z => z.Marked));
        Assert.Equal(route.SelectMany(z => z.Goals).Where(z => z.Goal.Got is not null).DistinctBy(z => z.Goal.Name).Sum(z => z.Goal.Total), Journey.Estimate(pk, null).Possible);
    }

    [Fact]
    public void Uno_de_Esmeralda_no_empieza_por_Game_Boy()
    {
        var pk = ReturnTests.PutLegal(TradeTests.Sav(GameVersion.E), Species.Sandshrew, GameVersion.E);
        var plan = Journey.Plan(pk, null);
        Assert.Equal(StepState.Unofficial, State(plan, GameVersion.RD));
        Assert.DoesNotContain(plan, z => z.Marked);
        Assert.Contains(GameVersion.E, Journey.GetNext(plan, _ => false)!.Stage.Games);
    }

    [Fact]
    public void Ruta_de_uno_que_ya_subio_puede_volver()
    {
        var b = TradeService.Transfer(Put(GameVersion.Pt), new(false, 0), TradeTests.Sav(GameVersion.B), new(false, 0)).Dest!;
        var plan = Journey.Plan(b.GetBoxSlotAtIndex(0), null);
        Assert.Equal(StepState.Back, State(plan, GameVersion.Pt));
        Assert.Equal(StepState.Here, State(plan, GameVersion.B));
        Assert.Equal(StepState.Ahead, State(plan, GameVersion.X));
        // La estimación de la lista coincide con lo que promete la ruta.
        Assert.Equal(plan.Where(z => z.State != StepState.Closed).SelectMany(z => z.Goals).Where(z => z.Goal.Got is not null).DistinctBy(z => z.Goal.Name).Sum(z => z.Goal.Total), Journey.Estimate(b.GetBoxSlotAtIndex(0), null).Possible);
        Assert.DoesNotContain(plan, z => z.Stage.Games.Contains(GameVersion.E) && z.State != StepState.Closed);
        // Cada juego dice todas sus cintas, también las que se repiten; el próximo paso va hacia adelante.
        Assert.Equal(2, plan.Count(z => z.Stage.Version is GameVersion.Pt or GameVersion.X && z.Goals.Any(g => g.Goal.Name == "Cinta Esfuerzo")));
        Assert.Contains(GameVersion.B, Journey.GetNext(plan, _ => false)!.Stage.Games);

        static SaveFile Put(GameVersion v)
        {
            var sav = TradeTests.Sav(v);
            ReturnTests.PutLegal(sav, Species.Piplup, v);
            return sav;
        }
    }

    [Theory]
    [InlineData(GameVersion.E, Species.Sandshrew)]
    [InlineData(GameVersion.D, Species.Bidoof)]
    [InlineData(GameVersion.OR, Species.Zigzagoon)]
    [InlineData(GameVersion.US, Species.Pikipek)]
    public void Reconoce_las_cintas_que_ya_tiene(GameVersion game, Species species)
    {
        var pk = ReturnTests.PutLegal(TradeTests.Sav(game), species, game);
        Assert.Equal(0, Journey.Estimate(pk, null).Got);
        pk.CurrentLevel = 100; // Huella pide haber subido 30 niveles, y Amistad y los concursos, cariño
        if (pk is IAffection a)
            a.OriginalTrainerAffection = 255;
        RibbonApplicator.SetAllValidRibbons(pk);
        var here = Journey.Plan(pk, null).Where(z => z.State == StepState.Here && z.Stage.Games.Contains(game)).SelectMany(z => z.Goals).Where(z => z.Goal.Got is not null).ToList();
        Assert.NotEmpty(here);
        Assert.Empty(here.Where(z => z.Got != z.Goal.Total).Select(z => $"{z.Goal.Name}: {z.Got} de {z.Goal.Total}"));
    }

    [Theory]
    [InlineData(GameVersion.RD)]
    [InlineData(GameVersion.C)]
    [InlineData(GameVersion.E)]
    [InlineData(GameVersion.Pt)]
    [InlineData(GameVersion.HG)]
    [InlineData(GameVersion.B2)]
    [InlineData(GameVersion.X)]
    [InlineData(GameVersion.US)]
    [InlineData(GameVersion.GP)]
    [InlineData(GameVersion.SW)]
    [InlineData(GameVersion.BD)]
    [InlineData(GameVersion.PLA)]
    [InlineData(GameVersion.SL)]
    [InlineData(GameVersion.ZA)]
    public void Una_partida_nueva_no_tiene_logros(GameVersion game)
    {
        var sav = TradeTests.Sav(game);
        if (sav is SAV3 gba)
            gba.SetRecord((int)RecID3Emerald.ENTERED_HOF, 0); // la partida de prueba no viene cifrada
        var all = Progress.GetAchievements(sav, []);
        Assert.NotEmpty(all);
        Assert.Empty(all.Where(z => z.Done).Select(z => z.Title));
        Assert.Equal(all.Count, all.Select(z => z.Title).Distinct().Count());
    }

    [Fact]
    public void Logros_segun_la_partida()
    {
        var sav = (SAV3E)TradeTests.Sav(GameVersion.E);
        sav.Badges = 0xFF;
        sav.SetRecord((int)RecID3Emerald.ENTERED_HOF, 1);
        var pk = TradeTests.Put(sav, Species.Mudkip);
        pk.CurrentLevel = 100;
        var all = Progress.GetAchievements(sav, [pk]);
        bool Done(string title) => all.Single(z => z.Title == title).Done;
        Assert.True(Done("Vitrina llena") && Done("Salón de la Fama") && Done("Tope de nivel"));
        Assert.Equal(1, all.Single(z => z.Title == "Los tres primeros").Got);
        Assert.False(Done("Hazte con todos"));
    }
}
