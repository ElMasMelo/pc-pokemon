using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using PKHeX.Core;

namespace PcPokemon.App;

/// <summary>Carcasa del PC: cada generación tiene la suya, para distinguir de un vistazo las dos máquinas conectadas.</summary>
public sealed record Casing(Color Case, Color Dark)
{
    public static readonly Casing App = new(Color.ParseColor("#24606A"), Color.ParseColor("#173F47"));

    public static readonly Casing Bank = new(Color.ParseColor("#4A3C8C"), Color.ParseColor("#2A2054"));

    public static Casing Of(SaveFile sav) => sav.Generation switch
    {
        1 => new(Color.ParseColor("#5E6470"), Color.ParseColor("#343842")), // gris Game Boy
        2 => new(Color.ParseColor("#5C4A8C"), Color.ParseColor("#352A56")), // morado Game Boy Color
        3 => new(Color.ParseColor("#24706C"), Color.ParseColor("#134442")), // turquesa del PC de Hoenn
        4 => new(Color.ParseColor("#2F5E96"), Color.ParseColor("#1A3859")),
        5 => new(Color.ParseColor("#44474F"), Color.ParseColor("#24262C")),
        6 => new(Color.ParseColor("#1F6E9C"), Color.ParseColor("#10425F")),
        7 => new(Color.ParseColor("#A3501C"), Color.ParseColor("#61300F")),
        8 => new(Color.ParseColor("#8C2F62"), Color.ParseColor("#541A3A")),
        _ => new(Color.ParseColor("#9C2C30"), Color.ParseColor("#5E181B")),
    };
}

public static class Ui
{
    public static readonly Color Paper = Color.ParseColor("#F8F8F0"), Ink = Color.ParseColor("#303848"), InkSoft = Color.ParseColor("#5A6274"),
        Hand = Color.ParseColor("#F8B830"), Valid = Color.ParseColor("#38C070"), Done = Color.ParseColor("#1E7A44"), Alert = Color.ParseColor("#B02C28"), Male = Color.ParseColor("#2860B8"), Female = Color.ParseColor("#C03058");

    /// <summary>Un color por función, el mismo en toda la app. Con texto blanco encima pasan todos de 4,5:1.</summary>
    public static readonly Color Play = Done, Machine = Casing.App.Case, Vault = Casing.Bank.Case, Swap = Color.ParseColor("#A8481A"),
        Goals = Color.ParseColor("#85590A"), Files = Male, Mine = Color.ParseColor("#9A2C66");

    private static readonly float Density = Application.Context.Resources!.DisplayMetrics!.Density;
    public static int Dp(float value) => (int)(value * Density + 0.5f);

    /// <summary>Pixel: títulos y voz del juego. Body: todo lo que hay que leer con calma.</summary>
    public static readonly Typeface Pixel = Typeface.CreateFromAsset(Application.Context.Assets, "font/pixelify.ttf")!,
        Body = Typeface.CreateFromAsset(Application.Context.Assets, "font/atk.ttf")!, BodyBold = Typeface.CreateFromAsset(Application.Context.Assets, "font/atkb.ttf")!;

    public static TextView Text(Context context, string text, float sp, Color color, Typeface? face = null)
    {
        var view = new TextView(context) { Text = text, Typeface = face ?? Body };
        view.SetTextSize(Android.Util.ComplexUnitType.Sp, sp);
        view.SetTextColor(color);
        return view;
    }

    public static Button Button(Context context, string text, Color fill, Color color, Action click)
    {
        var view = new Button(context) { Text = text, Typeface = Pixel, StateListAnimator = null };
        view.SetAllCaps(false);
        view.SetTextSize(Android.Util.ComplexUnitType.Sp, 17);
        view.SetTextColor(color);
        view.SetMinHeight(Dp(48));
        view.SetPadding(Dp(16), 0, Dp(16), 0);
        view.Background = Pressable(new Window(fill, Ink));
        view.Click += (_, _) => click();
        return view;
    }

    public static bool IsWide(Context context) => context.Resources!.Configuration!.Orientation == Android.Content.Res.Orientation.Landscape;

    /// <summary>Botón de una fila de alto fijo: si no cabe, la letra se reduce en vez de partirse.</summary>
    public static Button Tool(Context context, string text, Color fill, Color color, Action click)
    {
        var view = Button(context, text, fill, color, click);
        view.SetPadding(Dp(8), 0, Dp(8), 0);
        view.SetMaxLines(1);
        view.SetAutoSizeTextTypeUniformWithConfiguration(12, 17, 1, (int)Android.Util.ComplexUnitType.Sp);
        return view;
    }

    /// <summary>Icono a la izquierda del texto, del mismo color que las letras.</summary>
    public static Button WithIcon(Button view, int drawable, int size = 22)
    {
        var icon = GetIcon(view.Context!, drawable, size, new Color(view.CurrentTextColor));
        view.SetCompoundDrawables(icon, null, null, null);
        view.CompoundDrawablePadding = Dp(8);
        view.Gravity = GravityFlags.CenterVertical | GravityFlags.Start;
        view.SetPadding(Dp(14), 0, Dp(8), 0);
        return view;
    }

    public static Drawable GetIcon(Context context, int drawable, int size, Color color)
    {
        var icon = context.GetDrawable(drawable)!.Mutate();
        icon.SetTint(color);
        icon.SetBounds(0, 0, Dp(size), Dp(size));
        return icon;
    }

    public static ImageButton Icon(Context context, int drawable, string label, Action click)
    {
        var view = new ImageButton(context) { ContentDescription = label, TooltipText = label };
        view.SetImageResource(drawable);
        view.Background = Pressable(new ColorDrawable(Color.Transparent));
        view.Click += (_, _) => click();
        return view;
    }

    /// <summary>Imagen de píxeles sin suavizar al ampliarla.</summary>
    public static Drawable Sharp(Bitmap? bitmap)
    {
        var drawable = new BitmapDrawable(Application.Context.Resources, bitmap);
        drawable.SetFilterBitmap(false);
        return drawable;
    }

    public static Drawable Pressable(Drawable content) => new RippleDrawable(Android.Content.Res.ColorStateList.ValueOf(new Color(255, 200, 60, 110))!, content, new ColorDrawable(Color.White));

    public static LinearLayout.LayoutParams Size(int width, int height, float weight = 0, int margin = 0)
    {
        var p = new LinearLayout.LayoutParams(width, height, weight);
        p.SetMargins(margin, margin, margin, margin);
        return p;
    }

    public const int Match = ViewGroup.LayoutParams.MatchParent, Wrap = ViewGroup.LayoutParams.WrapContent;

    /// <summary>Deja libres la barra de estado, la de gestos y la muesca.</summary>
    public static void FitSystemBars(View view, Android.App.Activity activity)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            activity.Window!.SetDecorFitsSystemWindows(false);
        activity.Window!.SetStatusBarColor(Color.Transparent);
        activity.Window.SetNavigationBarColor(Color.Transparent);
        view.SetOnApplyWindowInsetsListener(new InsetPadding());
    }

    private sealed class InsetPadding : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var i = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout() | WindowInsets.Type.Ime());
                v.SetPadding(i.Left, i.Top, i.Right, i.Bottom);
            }
            return insets;
        }
    }
}

/// <summary>Cuadro de texto del juego: doble marco con las esquinas escalonadas en píxeles.</summary>
public sealed class Window(Color fill, Color border) : Drawable
{
    private readonly Paint _paint = new();
    private readonly int _px = Ui.Dp(2);

    public override void Draw(Canvas canvas)
    {
        var b = Bounds;
        Step(canvas, b, 0, border);
        Step(canvas, b, _px, Lighten(border));
        Step(canvas, b, _px * 2, fill);
    }

    private void Step(Canvas canvas, Rect b, int inset, Color color)
    {
        _paint.Color = color;
        canvas.DrawRect(b.Left + inset + _px, b.Top + inset, b.Right - inset - _px, b.Bottom - inset, _paint);
        canvas.DrawRect(b.Left + inset, b.Top + inset + _px, b.Right - inset, b.Bottom - inset - _px, _paint);
    }

    private static Color Lighten(Color c) => new((c.R + 255) / 2, (c.G + 255) / 2, (c.B + 255) / 2);

    public override void SetAlpha(int alpha) => _paint.Alpha = alpha;
    public override void SetColorFilter(ColorFilter? filter) => _paint.SetColorFilter(filter);
    public override int Opacity => (int)Format.Translucent;
}

/// <summary>Fila con barra de avance, como la de experiencia del juego.</summary>
public sealed class Meter(int got, int total) : Drawable
{
    private readonly Paint _paint = new();

    public static View Row(Context context, string title, string detail, int got, int total)
    {
        bool done = got >= total;
        var row = new LinearLayout(context) { Orientation = Orientation.Vertical };
        row.SetPadding(0, Ui.Dp(12), 0, 0);
        row.AddView(Ui.Text(context, done ? $"{title}: conseguido" : total == 1 ? title : $"{title}: {got} de {total}", 17, done ? Ui.Done : Ui.Ink, Ui.BodyBold));
        row.AddView(Ui.Text(context, detail, 15, Ui.InkSoft));
        var bar = new View(context) { Background = new Meter(got, total) };
        var p = Ui.Size(Ui.Match, Ui.Dp(8));
        p.TopMargin = Ui.Dp(4);
        row.AddView(bar, p);
        return row;
    }

    public override void Draw(Canvas canvas)
    {
        _paint.Color = Ui.Ink;
        canvas.DrawRect(Bounds, _paint);
        int px = Ui.Dp(2);
        _paint.Color = new Color(0xC8, 0xCC, 0xD0);
        canvas.DrawRect(Bounds.Left + px, Bounds.Top + px, Bounds.Right - px, Bounds.Bottom - px, _paint);
        _paint.Color = Ui.Valid;
        canvas.DrawRect(Bounds.Left + px, Bounds.Top + px, Bounds.Left + px + (Bounds.Width() - 2 * px) * (float)got / total, Bounds.Bottom - px, _paint);
    }

    public override void SetAlpha(int alpha) { }
    public override void SetColorFilter(ColorFilter? filter) { }
    public override int Opacity => (int)Format.Opaque;
}

/// <summary>Trama diagonal de la carcasa, como el fondo del Sistema de Almacenamiento.</summary>
public sealed class CaseDrawable(Casing theme) : Drawable
{
    private readonly Paint _paint = new() { Color = theme.Dark, Alpha = 60 };

    public override void Draw(Canvas canvas)
    {
        canvas.DrawColor(theme.Case);
        int size = Ui.Dp(16), dot = Ui.Dp(6);
        for (int y = 0, row = 0; y < Bounds.Height(); y += size, row++)
        {
            for (int x = row % 2 * size; x < Bounds.Width(); x += size * 2)
                canvas.DrawRect(Bounds.Left + x, Bounds.Top + y, Bounds.Left + x + dot, Bounds.Top + y + dot, _paint);
        }
    }

    public override void SetAlpha(int alpha) { }
    public override void SetColorFilter(ColorFilter? filter) { }
    public override int Opacity => (int)Format.Opaque;
}

/// <summary>Cabecera arriba y lista debajo; en horizontal, la cabecera pasa a la izquierda y la lista usa todo el alto.</summary>
public sealed class SplitLayout : LinearLayout
{
    private readonly ScrollView _side;
    private readonly View _main;
    private readonly Action<bool>? _turned;

    /// <param name="turned">Se llama al colocarse, con true en horizontal.</param>
    public SplitLayout(Context context, View side, View main, Action<bool>? turned = null) : base(context)
    {
        (_side, _main, _turned) = (new ScrollView(context) { VerticalScrollBarEnabled = false }, main, turned);
        _side.AddView(side);
        AddView(_side);
        AddView(main);
        Place(Ui.IsWide(context));
    }

    protected override void OnConfigurationChanged(Android.Content.Res.Configuration? config)
    {
        base.OnConfigurationChanged(config);
        Place(Ui.IsWide(Context!));
    }

    private void Place(bool wide)
    {
        Orientation = wide ? Orientation.Horizontal : Orientation.Vertical;
        _side.LayoutParameters = wide ? Ui.Size(Ui.Dp(320), Ui.Match) : Ui.Size(Ui.Match, Ui.Wrap);
        _main.LayoutParameters = wide ? Ui.Size(0, Ui.Match, 1) : Ui.Size(Ui.Match, 0, 1);
        _turned?.Invoke(wide);
    }
}

/// <summary>Opción de un menú: icono, una o dos palabras y el color de su función.</summary>
/// <param name="Main">Ocupa una fila entera, antes que las demás.</param>
public sealed record Tile(int Icon, string Text, Color Color, Action? Click, bool Main = false);

/// <summary>Capa con el cuadro de mensaje abajo y las respuestas, igual que en el juego.</summary>
public static class Dialogs
{
    /// <summary>Menú de iconos con su título y una equis para cerrar.</summary>
    public static void Menu(FrameLayout root, string title, string detail, params Tile[] tiles)
    {
        var context = root.Context!;
        var column = new LinearLayout(context) { Orientation = Orientation.Vertical };
        var head = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(Ui.Text(context, title, 21, Ui.Ink, Ui.Pixel), Ui.Size(0, Ui.Wrap, 1));
        var close = Ui.Icon(context, Resource.Drawable.ic_close, "Cerrar", () => Close(root));
        close.SetColorFilter(Ui.Ink);
        head.AddView(close, Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        column.AddView(head);
        if (detail.Length != 0)
            column.AddView(Ui.Text(context, detail, 16, Ui.InkSoft));
        Menu(root, column, tiles);
    }

    public static void Menu(FrameLayout root, View content, params Tile[] tiles) => Open(root, content, (buttons, wide) =>
    {
        var context = root.Context!;
        foreach (var tile in tiles.Where(z => z.Main))
        {
            var button = Create(tile);
            Ui.WithIcon(button, tile.Icon, 26).CompoundDrawablePadding = Ui.Dp(14);
            buttons.AddView(button, Place(Ui.Match, 0));
        }
        var rest = tiles.Where(z => !z.Main).ToList();
        int columns = wide ? Math.Min(rest.Count, 6) : rest.Count is 2 or 4 ? 2 : 3;
        foreach (var group in rest.Chunk(Math.Max(1, columns)))
        {
            var row = new LinearLayout(context) { Orientation = Orientation.Horizontal, BaselineAligned = false };
            foreach (var tile in group)
            {
                var button = Create(tile);
                button.SetPadding(Ui.Dp(4), Ui.Dp(10), Ui.Dp(4), Ui.Dp(6));
                button.SetCompoundDrawables(null, Ui.GetIcon(context, tile.Icon, 26, new Color(button.CurrentTextColor)), null, null);
                row.AddView(button, Ui.Size(0, Ui.Dp(wide ? 64 : 72), 1));
                ((LinearLayout.LayoutParams)button.LayoutParameters!).LeftMargin = row.ChildCount == 1 ? 0 : Ui.Dp(8);
            }
            var p = Ui.Size(Ui.Match, Ui.Wrap);
            p.TopMargin = Ui.Dp(8);
            buttons.AddView(row, p);
        }

        Button Create(Tile tile) => Ui.Tool(context, tile.Text, tile.Color, tile.Color == Ui.Paper ? Ui.Ink : Color.White, () => { Close(root); tile.Click?.Invoke(); });

        static LinearLayout.LayoutParams Place(int width, float weight)
        {
            var p = Ui.Size(width, Ui.Dp(56), weight);
            p.TopMargin = Ui.Dp(12);
            return p;
        }
    }, tiles.Length > 2, true);

    public static void Show(FrameLayout root, View content, params (string Text, Action? Action)[] options) => Open(root, content, (buttons, wide) =>
    {
        var context = root.Context!;
        bool stacked = options.Length > 2; // tres respuestas no caben en una fila
        foreach (var group in (stacked ? options.AsEnumerable().Reverse() : options).Chunk(!stacked ? 2 : wide ? 3 : 1))
        {
            var row = new LinearLayout(context) { Orientation = Orientation.Horizontal, BaselineAligned = false };
            row.SetGravity(GravityFlags.End);
            foreach (var (text, action) in group)
            {
                bool main = action is not null && text != "No"; // «No» puede tener tarea, pero nunca destaca
                var make = wide ? (Func<Context, string, Color, Color, Action, Button>)Ui.Tool : Ui.Button;
                var button = make(context, text, main ? Casing.App.Case : Ui.Paper, main ? Color.White : Ui.Ink, () => { Close(root); action?.Invoke(); });
                var p = stacked ? Ui.Size(0, Ui.Dp(48), 1) : Ui.Size(Ui.Wrap, Ui.Dp(48));
                p.SetMargins(row.ChildCount == 0 && stacked ? 0 : Ui.Dp(10), Ui.Dp(stacked ? 8 : 12), 0, 0);
                if (!stacked && wide)
                    button.SetMinWidth(Ui.Dp(120));
                row.AddView(button, p);
            }
            buttons.AddView(row, Ui.Size(Ui.Match, Ui.Wrap));
        }
    }, options.Length > 2, options.Length < 2);

    /// <param name="fill">Pone los botones; se repite al girar el teléfono, con true en horizontal.</param>
    /// <param name="broad">En horizontal necesita más ancho.</param>
    /// <param name="dismiss">Tocar fuera lo cierra.</param>
    private static void Open(FrameLayout root, View content, Action<LinearLayout, bool> fill, bool broad, bool dismiss)
    {
        var context = root.Context!;
        var scrim = new FrameLayout(context) { Clickable = true };
        scrim.SetBackgroundColor(new Color(0, 0, 0, 130));
        var panel = new LinearLayout(context) { Orientation = Orientation.Vertical, Background = new Window(Ui.Paper, Ui.Ink), Clickable = true };
        panel.SetPadding(Ui.Dp(18), Ui.Dp(16), Ui.Dp(18), Ui.Dp(14));
        var scroll = new ScrollView(context);
        scroll.AddView(content);
        panel.AddView(scroll, new LinearLayout.LayoutParams(Ui.Match, Ui.Wrap, 1));
        var buttons = new LinearLayout(context) { Orientation = Orientation.Vertical };
        bool isWide = Ui.IsWide(context);
        int GetWidth(int available) => Math.Min(available - Ui.Dp(16), Ui.Dp(isWide && broad ? 760 : 560));
        fill(buttons, isWide);
        panel.AddView(buttons, Ui.Size(Ui.Match, Ui.Wrap));
        var position = new FrameLayout.LayoutParams(GetWidth(root.Width), Ui.Wrap, GravityFlags.Bottom | GravityFlags.CenterHorizontal) { BottomMargin = Ui.Dp(8), TopMargin = Ui.Dp(8) };
        scrim.AddView(panel, position);
        // Al girar el teléfono cambia el ancho disponible.
        scrim.LayoutChange += (_, e) =>
        {
            bool turned = isWide != Ui.IsWide(context);
            isWide = Ui.IsWide(context);
            int width = GetWidth(e.Right - e.Left);
            if (width == position.Width && !turned)
                return;
            position.Width = width;
            scrim.Post(() =>
            {
                if (turned)
                {
                    buttons.RemoveAllViews();
                    fill(buttons, isWide);
                }
                panel.RequestLayout();
            });
        };
        scrim.Tag = "dialog";
        scrim.Click += (_, _) => { if (dismiss) Close(root); };
        scrim.Alpha = 0;
        scrim.Animate()!.Alpha(1)!.SetDuration(140)!.Start();
        root.AddView(scrim, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        panel.RequestFocus();
    }

    public static void Show(FrameLayout root, string message, params (string Text, Action? Action)[] options)
        => Show(root, Ui.Text(root.Context!, message, 19, Ui.Ink, Ui.Pixel), options);

    /// <returns>false si no había ningún cuadro abierto.</returns>
    public static bool Close(FrameLayout root)
    {
        if (root.FindViewWithTag("dialog") is not { } view)
            return false;
        root.RemoveView(view);
        return true;
    }
}

/// <param name="Smooth">La imagen es una portada, no un sprite de píxeles.</param>
public sealed record Row(Func<Bitmap?> Sprite, string Title, string Detail, Action Open, bool Smooth = false);

/// <summary>Lista con imagen a la izquierda y dos líneas de texto.</summary>
public sealed class RowAdapter : BaseAdapter<Row>
{
    public IReadOnlyList<Row> Rows = [];
    public override int Count => Rows.Count;
    public override Row this[int position] => Rows[position];
    public override long GetItemId(int position) => position;

    public override View GetView(int position, View? convert, ViewGroup? parent)
    {
        var view = convert as LinearLayout ?? Create(parent!.Context!);
        var row = Rows[position];
        var image = (ImageView)view.GetChildAt(0)!;
        if (row.Smooth)
            image.SetImageBitmap(row.Sprite());
        else
            image.SetImageDrawable(Ui.Sharp(row.Sprite()));
        var texts = (LinearLayout)view.GetChildAt(1)!;
        ((TextView)texts.GetChildAt(0)!).Text = row.Title;
        ((TextView)texts.GetChildAt(1)!).Text = row.Detail;
        return view;
    }

    private static LinearLayout Create(Context context)
    {
        var view = new LinearLayout(context) { Orientation = Orientation.Horizontal, Background = Ui.Pressable(new Window(Ui.Paper, Ui.Ink)) };
        view.SetGravity(GravityFlags.CenterVertical);
        view.SetPadding(Ui.Dp(10), Ui.Dp(8), Ui.Dp(10), Ui.Dp(8));
        view.AddView(new ImageView(context), Ui.Size(Ui.Dp(56), Ui.Dp(48)));
        var texts = new LinearLayout(context) { Orientation = Orientation.Vertical };
        texts.SetPadding(Ui.Dp(10), 0, 0, 0);
        texts.AddView(Ui.Text(context, "", 18, Ui.Ink, Ui.Pixel));
        texts.AddView(Ui.Text(context, "", 15, Ui.InkSoft));
        view.AddView(texts, Ui.Size(0, Ui.Wrap, 1));
        return view;
    }
}
