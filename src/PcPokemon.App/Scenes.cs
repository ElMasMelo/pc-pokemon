using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.App;

/// <summary>Animación a pantalla completa. Se salta al tocarla y no aparece si el teléfono tiene las animaciones apagadas.</summary>
public abstract class Scene : View
{
    protected static readonly Color Night = Color.ParseColor("#10242A");
    protected readonly Paint Pixels = new() { FilterBitmap = false };
    protected float Time { get; private set; }

    protected Scene(Context context, string description) : base(context)
    {
        Clickable = true;
        ContentDescription = description;
    }

    protected void Play(FrameLayout root, long duration, Action done)
    {
        if (!ValueAnimator.AreAnimatorsEnabled())
        {
            done();
            return;
        }
        root.AddView(this, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        var animator = ValueAnimator.OfFloat(0, 1)!;
        animator.SetDuration(duration);
        animator.SetInterpolator(new Android.Views.Animations.LinearInterpolator());
        animator.Update += (_, _) => { Time = animator.AnimatedFraction; Invalidate(); };
        animator.AnimationEnd += (_, _) => { root.RemoveView(this); done(); };
        Click += (_, _) => animator.End();
        animator.Start();
    }

    protected void DrawCentered(Canvas canvas, Bitmap sprite, float cx, float cy, float scale)
    {
        float w = sprite.Width * scale / 2, h = sprite.Height * scale / 2;
        canvas.DrawBitmap(sprite, null, new RectF(cx - w, cy - h, cx + w, cy + h), Pixels);
    }
}

/// <summary>Las dos siluetas se alternan cada vez más rápido hasta que aparece la nueva forma.</summary>
public sealed class EvolutionScene : Scene
{
    private readonly Bitmap? _before, _after;

    private EvolutionScene(Context context, Evolution evo) : base(context, "Evolución en curso")
    {
        var pk = evo.Result;
        _before = Art.Sprite(evo.FromSpecies, evo.FromForm, pk.Gender, 0, pk.Context, pk.IsShiny);
        _after = Art.Sprite(pk);
    }

    public static void Play(FrameLayout root, Evolution evo, Action done) => new EvolutionScene(root.Context!, evo).Play(root, 4200, () =>
    {
        Sfx.Play("evolve");
        Dialogs.Show(root, $"¡Enhorabuena!\n¡{GameInfo.Strings.Species[evo.FromSpecies]} ha evolucionado a {GameInfo.Strings.Species[evo.Result.Species]}!", ("Seguir", done));
    });

    protected override void OnDraw(Canvas canvas)
    {
        canvas.DrawColor(Night);
        // 0-0.2 se vuelve blanco, 0.2-0.85 parpadea, 0.85-1 recupera el color.
        bool blinking = Time is > 0.2f and < 0.85f;
        double phase = (Time - 0.2) / 0.65;
        bool showAfter = Time >= 0.85f || (blinking && Math.Sin(phase * phase * 70) > 0);
        float white = Time < 0.2f ? Time / 0.2f : Time < 0.85f ? 1 : (1 - Time) / 0.15f;
        if ((showAfter ? _after : _before) is not { } sprite)
            return;
        float k = 1 - white, add = 255 * white;
        Pixels.SetColorFilter(new ColorMatrixColorFilter(new ColorMatrix([k, 0, 0, 0, add, 0, k, 0, 0, add, 0, 0, k, 0, add, 0, 0, 0, 1, 0])));
        DrawCentered(canvas, sprite, Width / 2f, Height * 0.42f, Math.Min(Width * 0.6f / sprite.Width, Height * 0.4f / sprite.Height));
    }
}

/// <summary>Cada Pokémon entra en su Poké Ball, las bolas se cruzan por el cable y se abren al otro lado. En un traspaso viaja una sola.</summary>
public sealed class TravelScene : Scene
{
    private readonly (Bitmap? Before, Bitmap? After, Bitmap? Ball, PointF From, PointF To)[] _travellers;
    private readonly Paint _paint = new();

    private TravelScene(Context context, (PKM Before, PKM After, PointF From, PointF To)[] travellers) : base(context, "Pokémon en camino")
        => _travellers = [.. travellers.Select(z => (Art.Sprite(z.Before), Art.Sprite(z.After), Art.Ball(z.Before) ?? Art.PokeBall, z.From, z.To))];

    public static void Play(FrameLayout root, (PKM Before, PKM After, PointF From, PointF To)[] travellers, Action done)
    {
        Sfx.Play("ball");
        root.PostDelayed(() => Sfx.Play("travel"), 550);
        new TravelScene(root.Context!, travellers).Play(root, travellers.Length == 2 ? 2600 : 2000, done);
    }

    protected override void OnDraw(Canvas canvas)
    {
        float veil = Math.Min(1, Math.Min(Time, 1 - Time) * 12);
        canvas.DrawColor(new Color(Night.R, Night.G, Night.B, (int)(225 * veil)));
        float travel = Math.Clamp((Time - 0.22f) / 0.54f, 0, 1);
        float eased = travel * travel * (3 - 2 * travel);
        for (int i = 0; i < _travellers.Length; i++)
        {
            var (before, after, ball, from, to) = _travellers[i];
            float dx = to.X - from.X, dy = to.Y - from.Y, length = Math.Max(1, MathF.Sqrt(dx * dx + dy * dy));
            // Cada bola se abre hacia un lado para que se crucen sin tocarse.
            float bend = MathF.Sin(eased * MathF.PI) * Ui.Dp(56);
            float x = from.X + dx * eased - dy / length * bend, y = from.Y + dy * eased + dx / length * bend;
            float dot = Ui.Dp(3);
            _paint.Color = new Color(255, 255, 255, 90);
            for (int d = 0; d <= 24 && travel is > 0 and < 1; d++)
            {
                float t = d / 24f, b = MathF.Sin(t * MathF.PI) * Ui.Dp(56), px = from.X + dx * t - dy / length * b, py = from.Y + dy * t + dx / length * b;
                canvas.DrawRect(px - dot, py - dot, px + dot, py + dot, _paint);
            }

            float shrink = Math.Clamp(1 - (Time - 0.05f) / 0.14f, 0, 1), grow = Math.Clamp((Time - 0.8f) / 0.12f, 0, 1);
            if (shrink > 0 && before is not null)
                DrawCentered(canvas, before, from.X, from.Y, shrink * Fit(before));
            if (Time is > 0.12f and < 0.86f && ball is not null)
            {
                canvas.Save();
                canvas.Rotate(eased * 720 * (i == 0 ? 1 : -1), x, y);
                DrawCentered(canvas, ball, x, y, Ui.Dp(52) / (float)ball.Width);
                canvas.Restore();
            }
            if (grow > 0)
            {
                _paint.Color = new Color(255, 255, 255, (int)(200 * (1 - grow)));
                canvas.DrawCircle(to.X, to.Y, Ui.Dp(80) * grow, _paint);
                if (after is not null)
                    DrawCentered(canvas, after, to.X, to.Y, grow * Fit(after));
            }
        }
    }

    private static float Fit(Bitmap sprite) => Math.Min(Ui.Dp(130) / (float)sprite.Width, Ui.Dp(130) / (float)sprite.Height);
}
