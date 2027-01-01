using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Views;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.App;

/// <summary>Ficha de solo lectura con forma de Pokédex.</summary>
public static class PokemonInfo
{
    private static readonly Color Shell = Color.ParseColor("#B8283C"), ShellDark = Color.ParseColor("#6E1424"), Screen = Color.ParseColor("#D4E4D0");

    // Orden de tipos de PKHeX: Normal, Lucha, Volador, Veneno, Tierra, Roca, Bicho, Fantasma, Acero, Fuego, Agua, Planta, Eléctrico, Psíquico, Hielo, Dragón, Siniestro, Hada.
    private static readonly string[] TypeColors =
        ["#6B6B58", "#A02820", "#6858B0", "#803080", "#86682A", "#7A6A28", "#687010", "#584878", "#5C5C78", "#B04A10", "#3060C0", "#3C7828", "#80660A", "#B82C5C", "#2C7878", "#5028C0", "#584840", "#A04468"];

    public static View Build(Context context, PKM pk, GameVersion version)
    {
        var s = GameInfo.Strings;
        var dex = new LinearLayout(context) { Orientation = Orientation.Vertical, Background = new Window(Shell, ShellDark) };
        dex.SetPadding(Ui.Dp(12), Ui.Dp(8), Ui.Dp(12), Ui.Dp(14));

        var top = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        top.AddView(new View(context) { Background = new Lens() }, Ui.Size(Ui.Dp(92), Ui.Dp(40)));
        var number = Ui.Text(context, pk.IsEgg ? "Huevo" : $"N.º {pk.Species:000}", 20, Color.White, Ui.BodyBold);
        top.AddView(number, Ui.Size(0, Ui.Wrap, 1));
        if (!pk.IsEgg)
            top.AddView(Ui.Icon(context, Resource.Drawable.ic_sound, "Oír su grito", () => Sfx.Cry(pk)), Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        dex.AddView(top, Ui.Size(Ui.Match, Ui.Dp(48)));

        var screen = new FrameLayout(context) { Background = new Window(Screen, ShellDark) };
        var image = new ImageView(context);
        image.SetImageDrawable(Ui.Sharp(Art.Sprite(pk)));
        image.SetScaleType(ImageView.ScaleType.FitCenter);
        image.SetPadding(Ui.Dp(12), Ui.Dp(26), Ui.Dp(12), Ui.Dp(26));
        screen.AddView(image, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        if (Art.Ball(pk) is { } ball && !pk.IsEgg)
        {
            var ballView = new ImageView(context) { ContentDescription = s.balllist[pk.Ball] };
            ballView.SetImageDrawable(Ui.Sharp(ball));
            screen.AddView(ballView, new FrameLayout.LayoutParams(Ui.Dp(32), Ui.Dp(32), GravityFlags.Bottom | GravityFlags.End) { RightMargin = Ui.Dp(10), BottomMargin = Ui.Dp(10) });
        }
        dex.AddView(screen, Ui.Size(Ui.Match, Ui.Dp(150)));
        if (pk.IsEgg)
            return Animate(dex);

        var entry = Panel(dex);
        entry.AddView(Ui.Text(context, pk.IsNicknamed ? $"{s.Species[pk.Species]} «{pk.Nickname}»" : s.Species[pk.Species], 24, Ui.Ink, Ui.Pixel));
        var genus = Ui.Text(context, "", 15, Ui.InkSoft);
        entry.AddView(genus);
        var types = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        foreach (int type in new[] { pk.PersonalInfo.Type1, pk.PersonalInfo.Type2 }.Distinct().Select(z => (int)((MoveType)z).GetMoveTypeGeneration(pk.Format)))
        {
            if ((uint)type >= TypeColors.Length)
                continue;
            var color = Color.ParseColor(TypeColors[type]);
            var chip = Ui.Text(context, s.Types[type], 15, Color.White, Ui.BodyBold);
            chip.Background = new Window(color, new Color(color.R / 2, color.G / 2, color.B / 2));
            chip.SetPadding(Ui.Dp(12), Ui.Dp(5), Ui.Dp(12), Ui.Dp(5));
            var p = Ui.Size(Ui.Wrap, Ui.Wrap);
            p.SetMargins(0, Ui.Dp(6), Ui.Dp(8), Ui.Dp(6));
            types.AddView(chip, p);
        }
        entry.AddView(types);
        if (Dex.GetSize(pk.Species) is { Height: > 0 } size)
            entry.AddView(Body(context, $"Mide {size.Height:0.0} m y pesa {size.Weight:0.0} kg"));
        var text = Body(context, "Consultando la Pokédex…");
        text.SetPadding(0, Ui.Dp(6), 0, 0);
        entry.AddView(text);
        FillDex(pk, version, genus, text);

        var habitat = Panel(dex);
        habitat.AddView(Title(context, $"Dónde vive en {GameCatalog.Get(version).Title}"));
        var places = Body(context, "Buscando…");
        habitat.AddView(places);
        FillPlaces(pk, version, places);

        var own = Panel(dex);
        own.AddView(Title(context, "Este Pokémon"));
        var gender = pk.Gender switch { 0 => " ♂", 1 => " ♀", _ => "" };
        own.AddView(Ui.Text(context, $"{pk.Nickname}{gender}, nivel {pk.CurrentLevel}", 17, pk.Gender switch { 0 => Ui.Male, 1 => Ui.Female, _ => Ui.Ink }, Ui.BodyBold));
        if (LevelLoan.GetRealLevel(pk) is { } real)
            own.AddView(Ui.Text(context, $"Este nivel es temporal: recupera el {real} cuando lo saques con la app.", 16, Ui.Ink, Ui.BodyBold));
        own.AddView(Body(context, GetFacts(pk)));
        if (pk.Format >= 3) // en Game Boy no existían
            AddRibbons(own, pk);
        own.AddView(Title(context, "Movimientos"));
        own.AddView(Body(context, string.Join("\n", Enumerable.Range(0, 4).Select(pk.GetMove).Where(z => z != 0).Select(z => s.Move[z]))));
        own.AddView(Title(context, "Características"));
        own.AddView(Stats(context, pk));
        own.AddView(Title(context, "Legalidad"));
        var la = new LegalityAnalysis(pk);
        own.AddView(Ui.Text(context, la.Valid ? "Todo en orden." : la.Report("es"), 15, la.Valid ? Ui.Ink : Ui.Alert));
        return Animate(dex);
    }

    /// <summary>Un botón que despliega sus cintas ahí mismo.</summary>
    private static void AddRibbons(LinearLayout own, PKM pk)
    {
        var context = own.Context!;
        var ribbons = Ribbons.Of(pk);
        if (ribbons.Count == 0)
        {
            own.AddView(Body(context, "Aún no tiene cintas."));
            return;
        }
        var list = new LinearLayout(context) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone };
        Button button = null!;
        button = Ui.Button(context, GetLabel(false), Ui.Hand, Ui.Ink, () =>
        {
            bool open = list.Visibility != ViewStates.Visible;
            if (list.ChildCount == 0)
                Fill();
            list.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
            button.Text = GetLabel(open);
        });
        var p = Ui.Size(Ui.Match, Ui.Dp(48));
        p.SetMargins(0, Ui.Dp(10), 0, Ui.Dp(4));
        own.AddView(button, p);
        own.AddView(list);

        string GetLabel(bool open) => $"{(open ? "Ocultar" : "Ver")} sus cintas ({ribbons.Count})";

        void Fill()
        {
            foreach (var ribbon in ribbons)
            {
                var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(0, Ui.Dp(4), 0, Ui.Dp(4));
                var image = new ImageView(context);
                if (Art.Ribbon(ribbon.Sprite) is { } sprite)
                    image.SetImageDrawable(Ui.Sharp(sprite));
                row.AddView(image, Ui.Size(Ui.Dp(40), Ui.Dp(40)));
                var name = Body(context, ribbon.Name);
                name.SetPadding(Ui.Dp(12), 0, 0, 0);
                row.AddView(name, Ui.Size(0, Ui.Wrap, 1));
                list.AddView(row, Ui.Size(Ui.Match, Ui.Wrap));
            }
        }
    }

    /// <summary>La tapa se despliega hacia abajo, como al abrir la Pokédex.</summary>
    private static View Animate(View dex)
    {
        dex.PivotY = 0;
        dex.ScaleY = 0.05f;
        dex.Animate()!.ScaleY(1)!.SetDuration(220)!.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator())!.Start();
        return dex;
    }

    private static async void FillDex(PKM pk, GameVersion version, TextView genus, TextView text)
    {
        var info = await Dex.GetAsync(pk.Species, version);
        genus.Text = info?.Genus ?? "";
        genus.Visibility = info is { Genus.Length: > 0 } ? ViewStates.Visible : ViewStates.Gone;
        text.Text = info is null ? "Sin conexión: la descripción aparecerá cuando haya internet." : info.Text;
        text.Visibility = info is { Text.Length: 0 } ? ViewStates.Gone : ViewStates.Visible;
    }

    private static async void FillPlaces(PKM pk, GameVersion version, TextView view)
    {
        IReadOnlyList<string> places = [];
        try { places = await Task.Run(() => Habitat.Find(pk, version)); }
        catch (Exception) { } // especie o juego sin tabla de encuentros en PKHeX: se muestra como desconocido
        view.Text = places.Count == 0 ? "No aparece salvaje en este juego: se consigue evolucionando, criando o por intercambio."
            : string.Join("\n", places.Take(12)) + (places.Count > 12 ? $"\ny {places.Count - 12} lugares más" : "");
    }

    private static string GetFacts(PKM pk)
    {
        var s = GameInfo.Strings;
        var facts = new StringBuilder();
        if (pk.IsShiny)
            facts.Append("Es variocolor\n");
        if (pk.HeldItem != 0)
            facts.Append($"Lleva {s.GetItemStrings(pk.Context, pk.Version)[pk.HeldItem]}\n");
        facts.Append($"Entrenador original: {pk.OriginalTrainerName} (ID {pk.DisplayTID})");
        if (pk.Format >= 6 && pk.CurrentHandler == 1 && pk.HandlingTrainerName.Length != 0)
            facts.Append($"\nEntrenador actual: {pk.HandlingTrainerName}");
        if (pk.Format >= 3)
        {
            facts.Append($"\nNaturaleza {s.Natures[(int)pk.Nature]}, habilidad {s.Ability[pk.Ability]}");
            var place = GameInfo.GetLocationName(false, pk.MetLocation, pk.Format, pk.Generation, pk.Version);
            if (!string.IsNullOrWhiteSpace(place))
                facts.Append($"\nEncontrado en {place}, nivel {pk.MetLevel}");
        }
        return facts.ToString();
    }

    private static View Stats(Context context, PKM pk)
    {
        var stats = pk.GetStats(pk.PersonalInfo); // PS, Ataque, Defensa, Velocidad, At. Esp., Def. Esp.
        (string, int, int, int)[] rows =
        [
            ("PS", stats[0], pk.IV_HP, pk.EV_HP), ("Ataque", stats[1], pk.IV_ATK, pk.EV_ATK), ("Defensa", stats[2], pk.IV_DEF, pk.EV_DEF),
            ("At. especial", stats[4], pk.IV_SPA, pk.EV_SPA), ("Def. especial", stats[5], pk.IV_SPD, pk.EV_SPD), ("Velocidad", stats[3], pk.IV_SPE, pk.EV_SPE),
        ];
        var table = new TableLayout(context) { StretchAllColumns = true };
        table.AddView(Row(context, true, "", "Valor", pk.Format <= 2 ? "DV" : "IV", pk is PB7 ? "" : "Esfuerzo"));
        foreach (var (name, value, iv, ev) in rows)
            table.AddView(Row(context, false, name, value.ToString(), iv.ToString(), pk is PB7 ? "" : ev.ToString()));
        return table;
    }

    private static LinearLayout Panel(LinearLayout dex)
    {
        var panel = new LinearLayout(dex.Context) { Orientation = Orientation.Vertical, Background = new Window(Ui.Paper, ShellDark) };
        panel.SetPadding(Ui.Dp(14), Ui.Dp(10), Ui.Dp(14), Ui.Dp(12));
        var p = Ui.Size(Ui.Match, Ui.Wrap);
        p.TopMargin = Ui.Dp(8);
        dex.AddView(panel, p);
        return panel;
    }

    private static TextView Title(Context context, string text)
    {
        var view = Ui.Text(context, text, 18, Shell, Ui.Pixel);
        view.SetPadding(0, Ui.Dp(8), 0, Ui.Dp(2));
        return view;
    }

    private static TextView Body(Context context, string text)
    {
        var view = Ui.Text(context, text, 16, Ui.Ink);
        view.SetLineSpacing(0, 1.2f);
        return view;
    }

    private static TableRow Row(Context context, bool header, params string[] cells)
    {
        var row = new TableRow(context);
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = Ui.Text(context, cells[i], 15, header ? Ui.InkSoft : Ui.Ink, i == 0 || header ? Ui.Body : Ui.BodyBold);
            cell.Gravity = i == 0 ? GravityFlags.Start : GravityFlags.End;
            cell.SetPadding(0, Ui.Dp(3), Ui.Dp(4), Ui.Dp(3));
            row.AddView(cell);
        }
        return row;
    }

    /// <summary>La lente azul y las tres luces de la Pokédex.</summary>
    private sealed class Lens : Android.Graphics.Drawables.Drawable
    {
        private readonly Paint _paint = new() { AntiAlias = true };

        public override void Draw(Canvas canvas)
        {
            float cy = Bounds.ExactCenterY(), r = Ui.Dp(17), x = Bounds.Left + r;
            Dot(canvas, x, cy, r, Color.White);
            Dot(canvas, x, cy, r * 0.8f, Color.ParseColor("#2878B8"));
            Dot(canvas, x - r * 0.25f, cy - r * 0.28f, r * 0.24f, Color.ParseColor("#C0E8FF"));
            string[] lights = ["#F05050", "#F8C838", "#50C868"];
            for (int i = 0; i < 3; i++)
                Dot(canvas, x + r + Ui.Dp(10 + i * 13), cy - Ui.Dp(9), Ui.Dp(4), Color.ParseColor(lights[i]));
        }

        private void Dot(Canvas canvas, float x, float y, float r, Color color)
        {
            _paint.Color = color;
            canvas.DrawCircle(x, y, r, _paint);
        }

        public override void SetAlpha(int alpha) { }
        public override void SetColorFilter(ColorFilter? filter) { }
        public override int Opacity => (int)Format.Translucent;
    }
}
