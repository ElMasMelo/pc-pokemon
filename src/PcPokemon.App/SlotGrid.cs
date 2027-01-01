using Android.Content;
using Android.Graphics;
using Android.Views;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.App;

public enum SlotState { Normal, Checking, Valid, Invalid, Held, Hover, Selected }

/// <summary>Casilla de la caja. Es una vista propia para que TalkBack la lea y se pueda tocar sin arrastrar.</summary>
public sealed class SlotView : View
{
    private static readonly Paint Pixels = new() { FilterBitmap = false };
    private readonly Paint _paint = new();
    private readonly Rect _target = new();

    public Slot Slot { get; private set; }
    public PKM? Pokemon { get; private set; }
    public bool Locked { get; private set; }
    public SlotState State { get; private set; }

    public SlotView(Context context) : base(context)
    {
        Clickable = true;
        LongClickable = true;
        Background = Ui.Pressable(new Android.Graphics.Drawables.ColorDrawable(Color.Transparent));
    }

    public void Bind(Slot slot, PKM? pk, bool locked)
    {
        (Slot, Pokemon, Locked) = (slot, pk is { Species: not 0 } ? pk : null, locked);
        ContentDescription = Pokemon is not { } p ? locked ? "Archivo ilegible" : "Casilla vacía" : p.IsEgg ? "Huevo" : $"{p.Nickname}, {GameInfo.Strings.Species[p.Species]}, nivel {p.CurrentLevel}{(p.IsShiny ? ", variocolor" : "")}{(locked ? ", bloqueado" : "")}";
        SetState(SlotState.Normal);
    }

    public void SetState(SlotState state)
    {
        State = state;
        DescribeState(state);
        Invalidate();
    }

    private void DescribeState(SlotState state)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            base.StateDescription = state switch { SlotState.Valid => "Se puede soltar aquí", SlotState.Invalid => "No se puede soltar aquí", SlotState.Held or SlotState.Selected => "Elegido", _ => null };
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        int pad = Ui.Dp(1);
        if (State is SlotState.Valid or SlotState.Hover)
        {
            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = new Color(Ui.Valid.R, Ui.Valid.G, Ui.Valid.B, State == SlotState.Hover ? 190 : 80);
            canvas.DrawRect(pad, pad, Width - pad, Height - pad, _paint);
        }
        if (Pokemon is { } pk && Art.Sprite(pk) is { } sprite)
        {
            float scale = 0.69f * Math.Min((float)Width / sprite.Width, (float)Height / sprite.Height);
            int w = (int)(sprite.Width * scale), h = (int)(sprite.Height * scale), x = (Width - w) / 2, y = (Height - h) / 2;
            _target.Set(x, y, x + w, y + h);
            Pixels.Alpha = State switch { SlotState.Invalid => 70, SlotState.Held => 90, _ => 255 };
            canvas.DrawBitmap(sprite, null, _target, Pixels);
            int mark = Ui.Dp(7);
            if (pk.HeldItem != 0 && State != SlotState.Invalid)
                DrawMark(canvas, Width - mark - pad * 3, Height - mark - pad * 3, mark, Ui.Hand);
            if (pk.IsShiny && !pk.IsEgg && State != SlotState.Invalid)
                DrawStar(canvas, pad * 3 + mark / 2f, pad * 3 + mark / 2f, mark * 0.75f);
        }
        if (State is SlotState.Held or SlotState.Valid or SlotState.Hover or SlotState.Selected)
        {
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeWidth = Ui.Dp(2);
            _paint.Color = State is SlotState.Held or SlotState.Selected ? Ui.Hand : Ui.Valid;
            canvas.DrawRect(pad, pad, Width - pad, Height - pad, _paint);
        }
        if (Locked && Pokemon is not null)
        {
            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = Ui.Alert;
            canvas.DrawRect(Width - Ui.Dp(10), pad * 2, Width - pad * 2, Ui.Dp(10), _paint);
        }
    }

    private void DrawMark(Canvas canvas, int x, int y, int size, Color color)
    {
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Ui.Ink;
        canvas.DrawRect(x - 2, y - 2, x + size + 2, y + size + 2, _paint);
        _paint.Color = color;
        canvas.DrawRect(x, y, x + size, y + size, _paint);
    }

    private void DrawStar(Canvas canvas, float cx, float cy, float r)
    {
        using var path = new Android.Graphics.Path();
        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4;
            float d = i % 2 == 0 ? r : r * 0.4f;
            float x = cx + d * (float)Math.Sin(angle), y = cy - d * (float)Math.Cos(angle);
            if (i == 0) path.MoveTo(x, y); else path.LineTo(x, y);
        }
        path.Close();
        _paint.SetStyle(Paint.Style.FillAndStroke);
        _paint.StrokeWidth = Ui.Dp(2);
        _paint.Color = Ui.Ink;
        canvas.DrawPath(path, _paint);
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Ui.Hand;
        canvas.DrawPath(path, _paint);
    }
}

/// <summary>Reparte las casillas sobre el fondo de la caja. Deslizar en horizontal cambia de caja.</summary>
public sealed class SlotGrid(Context context, int columns, Action<int>? swipe) : ViewGroup(context)
{
    private readonly Rect _bounds = new();
    private readonly Paint _paint = new() { FilterBitmap = false };
    private Bitmap? _wallpaper;
    private float _downX, _downY;

    public void SetWallpaper(Bitmap? wallpaper)
    {
        _wallpaper = wallpaper;
        SetWillNotDraw(false);
        Invalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (swipe is null)
            return; // el equipo solo lleva su fondo liso
        _bounds.Set(0, 0, Width, Height);
        if (_wallpaper is not null)
        {
            canvas.DrawBitmap(_wallpaper, null, _bounds, _paint);
            return;
        }
        // Game Boy no tenía fondos de caja: los cuatro tonos de su pantalla.
        canvas.DrawColor(Color.ParseColor("#C4CFA1"));
        _paint.Color = Color.ParseColor("#B0BC8C");
        int size = Ui.Dp(10);
        for (int y = 0, row = 0; y < Height; y += size, row++)
        {
            for (int x = row % 2 * size; x < Width; x += size * 2)
                canvas.DrawRect(x, y, Math.Min(x + size, Width), Math.Min(y + size, Height), _paint);
        }
    }

    protected override void OnMeasure(int widthSpec, int heightSpec)
    {
        int width = MeasureSpec.GetSize(widthSpec), height = MeasureSpec.GetSize(heightSpec), rows = Math.Max(1, (ChildCount + columns - 1) / columns);
        if (MeasureSpec.GetMode(heightSpec) != MeasureSpecMode.Exactly)
            height = Math.Min(width / columns * rows * 56 / 68, MeasureSpec.GetMode(heightSpec) == MeasureSpecMode.AtMost ? height : int.MaxValue);
        SetMeasuredDimension(width, height);
        for (int i = 0; i < ChildCount; i++)
            GetChildAt(i)!.Measure(MeasureSpec.MakeMeasureSpec(width / columns, MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(height / rows, MeasureSpecMode.Exactly));
    }

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        int rows = Math.Max(1, (ChildCount + columns - 1) / columns), w = (r - l) / columns, h = (b - t) / rows, left = (r - l - w * columns) / 2;
        for (int i = 0; i < ChildCount; i++)
        {
            int x = left + i % columns * w, y = i / columns * h;
            GetChildAt(i)!.Layout(x, y, x + w, y + h);
        }
    }

    public override bool OnInterceptTouchEvent(MotionEvent? e)
    {
        if (e is null || swipe is null)
            return false;
        if (e.Action == MotionEventActions.Down)
            (_downX, _downY) = (e.GetX(), e.GetY());
        return e.Action == MotionEventActions.Move && Math.Abs(e.GetX() - _downX) > Ui.Dp(28) && Math.Abs(e.GetX() - _downX) > 2 * Math.Abs(e.GetY() - _downY);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e?.Action == MotionEventActions.Up && Math.Abs(e.GetX() - _downX) > Ui.Dp(48))
            swipe?.Invoke(e.GetX() < _downX ? 1 : -1);
        return true;
    }
}
