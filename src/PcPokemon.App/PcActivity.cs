using Android.App;
using Android.Content;
using Android.Content.PM;
using Configuration = Android.Content.Res.Configuration;
using Orientation = Android.Widget.Orientation;
using Android.Graphics;
using Android.OS;
using Android.Views;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.App;

[Activity(ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout)]
public class PcActivity : Activity
{
    private const int SaveRequest = 1, ImportRequest = 2;

    /// <summary>Uno para ver el PC, dos para intercambiar.</summary>
    public static IReadOnlyList<GameEntry> Games { get; set; } = [];
    /// <summary>Abre también el banco: solo, o frente a un juego para traspasar.</summary>
    public static bool WithBank { get; set; }

    /// <summary>Casilla que se enseña al abrir el primer juego; se usa una vez.</summary>
    public static Slot? StartAt { get; set; }

    /// <summary>Al abrir, pregunta enseguida si pasa al banco el de StartAt y luego vuelve; se usa una vez.</summary>
    public static bool DepositStart { get; set; }

    public FrameLayout Root { get; private set; } = null!;
    private LinearLayout _panes = null!;
    private TextView _message = null!;
    private ScrollView? _info;
    private Button? _tradeButton, _moveButton;
    private LinearLayout? _normalButtons, _pickButtons;
    private LinearLayout _bar = null!;
    private Button? _depositButton;
    /// <summary>El Pokémon de la ficha, cuando se mira un solo juego.</summary>
    private SlotView? _shown;
    private bool _returning;
    private Button _sendButton = null!;
    /// <summary>Casillas marcadas para mover juntas; todas del mismo lado.</summary>
    private readonly HashSet<Slot> _picked = [];
    private PcPane? _pickedFrom;
    private bool _picking;
    private readonly List<PcPane> _open = [];
    private bool _trading = !WithBank, _busy;
    private byte[]? _download;
    private (PcPane Pane, Slot Slot, PKM Pokemon)? _held;
    private CancellationTokenSource? _checking;

    private bool TwoPanes => _open.Count == 2;
    private PcPane Other(PcPane pane) => _open[0] == pane ? _open[1] : _open[0];

    protected override async void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        if (Games.Count == 0 && !WithBank) // Android cerró la app en segundo plano
        {
            Finish();
            return;
        }
        Root = new FrameLayout(this);
        Root.SetBackgroundColor(Casing.App.Dark);
        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _panes = new LinearLayout(this) { Orientation = GetDirection(Resources!.Configuration!) };
        column.AddView(_panes, Ui.Size(Ui.Match, 0, 1));
        column.AddView(BuildMessageBar(), Ui.Size(Ui.Match, Ui.Dp(84)));
        PlaceBar(Resources!.Configuration!);
        Root.AddView(column, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        SetContentView(Root);
        Ui.FitSystemBars(Root, this);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, new BackCallback(this));

        Say("Encendiendo el PC…");
        var games = Games;
        bool withBank = WithBank;
        var start = StartAt;
        StartAt = null;
        _returning = DepositStart;
        DepositStart = false;
        try
        {
            var (saves, bank) = await Task.Run(() => (games.Select(OpenGame).ToList(), withBank ? Vault.OpenBank() : null));
            if (IsDestroyed)
                return;
            foreach (var (game, save) in games.Zip(saves))
            {
                _open.Add(new PcPane(this, game, save, null));
            }
            if (bank is not null)
                _open.Add(new PcPane(this, null, null, bank));
            foreach (var pane in _open)
                _panes.AddView(pane, HalfSize(Resources!.Configuration!));
            if (start is { } place)
                _open[0].GoTo(place);
            if (TwoPanes)
            {
                ResetMessage();
                if (start is { } chosen && _open[0].Slots.FirstOrDefault(z => z.Slot == chosen) is { Pokemon: not null } view)
                    Hold(_open[0], view);
                return;
            }
            _info = new ScrollView(this) { Background = new Window(Ui.Paper, Ui.Ink) };
            _info.SetPadding(Ui.Dp(6), Ui.Dp(6), Ui.Dp(6), Ui.Dp(6));
            _panes.AddView(_info, HalfSize(Resources!.Configuration!));
            if (bank is null && _depositButton is null)
                _bar.Visibility = ViewStates.Gone;
            ResetMessage();
            if (start is { } shown && _open[0].Slots.FirstOrDefault(z => z.Slot == shown) is { Pokemon: not null } slot)
            {
                ShowInfo(_open[0], slot, false);
                if (_returning)
                    SendToBank(_open[0], slot);
            }
            else
                ShowFirst();
        }
        catch (Exception ex)
        {
            Dialogs.Show(Root, $"No se pudo abrir la partida: {ex.Message}", ("Volver", Finish));
        }
    }

    public static OpenSave OpenGame(GameEntry game)
    {
        var open = OpenSave.Open(game.Save!, game.Save!.Path) ?? throw new InvalidDataException("el archivo ya no contiene una partida válida.");
        // GB y GBA no guardan su edición exacta; la ROM sí.
        if (open.Save is SAV1 or SAV2 or SAV3 && open.Save.Version != game.Version && open.Save.Version.Contains(game.Version))
            open.Save.Version = game.Version;
        return open;
    }

    private static Orientation GetDirection(Configuration config) => config.Orientation == Android.Content.Res.Orientation.Landscape ? Orientation.Horizontal : Orientation.Vertical;

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        _panes.Orientation = GetDirection(newConfig);
        for (int i = 0; i < _panes.ChildCount; i++)
            _panes.GetChildAt(i)!.LayoutParameters = HalfSize(newConfig);
        PlaceBar(newConfig);
    }

    /// <summary>En horizontal los botones van al lado del mensaje, para dejar más alto a las cajas.</summary>
    private void PlaceBar(Configuration config)
    {
        if (_normalButtons is null)
            return;
        bool wide = GetDirection(config) == Orientation.Horizontal;
        _bar.Orientation = wide ? Orientation.Horizontal : Orientation.Vertical;
        _bar.LayoutParameters = Ui.Size(Ui.Match, Ui.Dp(wide ? 64 : 112));
        _message.LayoutParameters = wide ? Ui.Size(0, Ui.Wrap, 1) : Ui.Size(Ui.Match, 0, 1);
        foreach (var row in new[] { _normalButtons, _pickButtons! })
            row.LayoutParameters = Ui.Size(wide ? Ui.Dp(400) : Ui.Match, Ui.Wrap);
    }

    private static LinearLayout.LayoutParams HalfSize(Configuration config)
        => GetDirection(config) == Orientation.Vertical ? Ui.Size(Ui.Match, 0, 1) : Ui.Size(0, Ui.Match, 1);

    private void ShowFirst()
    {
        _info!.RemoveAllViews();
        SetShown(null);
        if (_open[0].Slots.Where(z => z.Pokemon is not null).OrderByDescending(z => z.Slot.Party).FirstOrDefault() is { } first)
            ShowInfo(_open[0], first, false);
        else
            _info.AddView(Ui.Text(this, _open[0].Bank is null ? "Esta caja está vacía." : "Tu banco está vacío. Para guardar un Pokémon, abre la PC de un juego, tócalo y pulsa «Pasar al banco».", 17, Ui.Ink, Ui.Pixel));
    }

    private void ShowInfo(PcPane pane, SlotView view, bool sound = true)
    {
        foreach (var slot in pane.Slots)
            slot.SetState(slot == view ? SlotState.Selected : SlotState.Normal);
        _info!.RemoveAllViews();
        _info.AddView(BuildInfo(pane, view.Pokemon!));
        SetShown(view);
        if (sound)
        {
            Sfx.Play("open");
            Sfx.Cry(view.Pokemon!);
        }
        _info.ScrollTo(0, 0);
    }

    private void SetShown(SlotView? view)
    {
        _shown = view;
        if (_depositButton is null)
            return;
        _depositButton.Enabled = view is not null;
        _depositButton.Alpha = view is not null ? 1 : 0.5f;
        Say(view?.Pokemon is not { } pk ? "Toca un Pokémon para verlo." : pk.IsEgg ? "Huevo" : $"{pk.Nickname}, nivel {pk.CurrentLevel}");
    }

    private sealed class BackCallback(PcActivity owner) : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked() => owner.GoBack();
    }

    [Obsolete("Android 12 y anteriores")]
    public override void OnBackPressed() => GoBack();

    private void GoBack()
    {
        if (_busy)
            return; // nunca salir con una escritura a medias
        if (Dialogs.Close(Root))
        {
            _returning = false;
            return;
        }
        if (_picking)
            SetPicking(false);
        else if (_held is not null)
            Release();
        else
            Finish();
    }

    private View BuildMessageBar()
    {
        var bar = _bar = new LinearLayout(this) { Orientation = Orientation.Horizontal, Background = new Window(Ui.Paper, Ui.Ink) };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetPadding(Ui.Dp(14), Ui.Dp(6), Ui.Dp(8), Ui.Dp(6));
        _message = Ui.Text(this, "", 16, Ui.Ink, Ui.Pixel);
        _message.SetMinHeight(Ui.Dp(48));
        _message.Gravity = GravityFlags.CenterVertical;
        _message.SetMaxLines(3);
        _message.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        _message.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        bar.AddView(_message, Ui.Size(0, Ui.Wrap, 1));
        if (WithBank && Games.Count == 0)
        {
            foreach (var (text, click) in new (string, Action)[] { ("Importar", Import), ("Descargar todo", DownloadAll) })
            {
                var button = Ui.Button(this, text, Ui.Paper, Ui.Ink, click);
                button.SetTextSize(Android.Util.ComplexUnitType.Sp, 15);
                button.SetPadding(Ui.Dp(10), 0, Ui.Dp(10), 0);
                var p = Ui.Size(Ui.Wrap, Ui.Dp(48));
                p.LeftMargin = Ui.Dp(6);
                bar.AddView(button, p);
            }
        }
        if (Games.Count + (WithBank ? 1 : 0) == 2)
            AddButtons(bar);
        else if (!WithBank && Games[0].Problem is null)
            AddButtons(bar);
        return bar;
    }

    private void AddButtons(LinearLayout bar)
    {
        bar.SetPadding(Ui.Dp(10), Ui.Dp(4), Ui.Dp(10), Ui.Dp(6));
        _message.SetMinHeight(0);
        _message.SetMaxLines(2);
        _normalButtons = new LinearLayout(this);
        _pickButtons = new LinearLayout(this) { Visibility = ViewStates.Gone };
        if (Games.Count == 2)
        {
            _moveButton = Ui.Button(this, "Traspaso", Ui.Paper, Ui.Ink, () => SetTrading(false));
            _tradeButton = Ui.Button(this, "Intercambio", Ui.Paper, Ui.Ink, () => SetTrading(true));
            Add(_normalButtons, _moveButton);
            Add(_normalButtons, _tradeButton);
            PaintMode();
        }
        if (Games.Count == 1 && !WithBank)
        {
            Add(_normalButtons, _depositButton = Ui.WithIcon(Ui.Button(this, "Pasar al banco", Ui.Vault, Color.White, () => SendToBank(_open[0], _shown!)), Resource.Drawable.ic_bank));
            Add(_normalButtons, Ui.Button(this, "Ver el banco", Ui.Paper, Ui.Ink, OpenWithBank));
            ((LinearLayout.LayoutParams)_depositButton.LayoutParameters!).Weight = 1.4f;
            _depositButton.SetPadding(Ui.Dp(14), 0, Ui.Dp(8), 0);
            SetShown(null);
        }
        else
            Add(_normalButtons, Ui.Button(this, "Mover varios", Ui.Paper, Ui.Ink, () => SetPicking(true)));
        Add(_pickButtons, Ui.Button(this, "Cancelar", Ui.Paper, Ui.Ink, () => SetPicking(false)));
        Add(_pickButtons, Ui.Button(this, "Toda la caja", Ui.Paper, Ui.Ink, PickBox));
        Add(_pickButtons, _sendButton = Ui.Button(this, "Pasar", Ui.Hand, Ui.Ink, SendPicked));
        bar.AddView(_normalButtons, Ui.Size(Ui.Match, Ui.Wrap));
        bar.AddView(_pickButtons, Ui.Size(Ui.Match, Ui.Wrap));

        static void Add(LinearLayout row, Button button)
        {
            button.SetTextSize(Android.Util.ComplexUnitType.Sp, 15);
            button.SetPadding(Ui.Dp(4), 0, Ui.Dp(4), 0);
            var p = Ui.Size(0, Ui.Dp(48), 1);
            p.LeftMargin = row.ChildCount == 0 ? 0 : Ui.Dp(6);
            row.AddView(button, p);
        }
    }

    // --- Mover varios ---

    private void SetPicking(bool picking)
    {
        if (_busy || !TwoPanes)
            return;
        _picking = picking;
        _picked.Clear();
        _pickedFrom = null;
        _normalButtons!.Visibility = picking ? ViewStates.Gone : ViewStates.Visible;
        _pickButtons!.Visibility = picking ? ViewStates.Visible : ViewStates.Gone;
        Release();
        if (picking)
            PaintPicked();
    }

    private void Pick(PcPane pane, SlotView view)
    {
        if (view.Pokemon is null)
            return;
        if (_pickedFrom != pane)
            _picked.Clear(); // solo se mueve en un sentido cada vez
        _pickedFrom = pane;
        if (!_picked.Remove(view.Slot))
            _picked.Add(view.Slot);
        Sfx.Play("select");
        PaintPicked();
    }

    /// <summary>Marca la caja visible, o la desmarca si ya estaba entera.</summary>
    private void PickBox()
    {
        var pane = _pickedFrom ??= _open[0];
        var slots = pane.Slots.Where(z => !z.Slot.Party && z.Pokemon is not null && !z.Locked).Select(z => z.Slot).ToList();
        if (slots.All(_picked.Contains))
            _picked.ExceptWith(slots);
        else
            _picked.UnionWith(slots);
        Sfx.Play("select");
        PaintPicked();
    }

    private void PaintPicked()
    {
        foreach (var pane in _open)
        {
            foreach (var slot in pane.Slots)
                slot.SetState(pane == _pickedFrom && _picked.Contains(slot.Slot) ? SlotState.Selected : SlotState.Normal);
        }
        _sendButton.Enabled = _picked.Count != 0;
        _sendButton.Alpha = _picked.Count != 0 ? 1 : 0.5f;
        _sendButton.Text = _picked.Count == 0 ? "Pasar" : $"Pasar {_picked.Count}";
        Say(_picked.Count == 0 ? $"Toca los que quieras mover. «Toda la caja» marca la de {(_pickedFrom ?? _open[0]).Title}." : $"Irán {(Other(_pickedFrom!).Bank is null ? "a" : "al")} {Other(_pickedFrom!).Title}, a las primeras casillas libres.");
    }

    private async void SendPicked()
    {
        if (_busy || _pickedFrom is not { } source || _picked.Count == 0)
            return;
        var target = Other(source);
        Slot[] slots = [.. _picked];
        int start = target.BoxStart;
        _busy = true;
        Say("Comprobando quiénes pueden pasar…");
        var (outcome, error) = await Task.Run(() => Prepare(false));
        _busy = false;
        if (IsDestroyed)
            return;
        PaintPicked();
        var stay = outcome is null or { Rejected.Count: 0 } ? "" : $"Se quedan donde están:\n{Shorten(outcome.Rejected)}";
        if (outcome is null || outcome.Moved.Count == 0)
        {
            Sfx.Play("error");
            Dialogs.Show(Root, error ?? stay, ("Entendido", null));
            return;
        }
        int count = outcome.Moved.Count;
        var question = $"¿Pasar {count} Pokémon {(target.Bank is null ? "a" : "al")} {target.Title}?";
        Confirm(question, GetNotes(outcome), source, target, () => Commit(source, target, outcome.Source, outcome.Dest, outcome.Moved, null, [], outcome.Loans, count == 1 ? "1 Pokémon movido y guardado." : $"{count} Pokémon movidos y guardados."),
            GetLowerText([.. outcome.Moved.Select(z => z.Pokemon)], target), lower =>
            {
                var (next, problem) = Prepare(lower);
                if (next?.Moved.Count != count)
                    return [problem ?? "No se puede con estos Pokémon."];
                outcome = next;
                return GetNotes(next);
            });

        (BatchOutcome? Outcome, string? Error) Prepare(bool lower)
        {
            try { return (TradeService.MoveMany(source.Open?.Save, source.Bank ?? target.Bank, slots, target.Open?.Save, start, lower), null); }
            catch (Exception ex) { return (null, $"No se pudo preparar: {ex.Message}"); }
        }

        string[] GetNotes(BatchOutcome result) => [.. result.Warnings.Count == 0 ? (string[])[] : [Shorten(result.Warnings)], .. stay.Length == 0 ? (string[])[] : [stay]];
    }

    /// <returns>Texto de la casilla, o null si nadie pasa de 50 o van al banco, que guarda siempre el nivel real.</returns>
    private static string? GetLowerText(IReadOnlyList<PKM> arriving, PcPane target)
    {
        var high = target.Bank is null ? arriving.Where(z => !z.IsEgg && z.CurrentLevel > LevelLoan.Level).ToList() : [];
        return high.Count == 0 ? null
            : arriving.Count == 1 ? $"Que entre a nivel {LevelLoan.Level}\nRecuperará su nivel {high[0].CurrentLevel} cuando lo saques con la app."
            : $"Que entren a nivel {LevelLoan.Level} los que lo pasan\nRecuperarán el suyo cuando los saques con la app.";
    }

    private static string Shorten(IReadOnlyList<string> lines) => string.Join("\n", lines.Take(6)) + (lines.Count > 6 ? $"\ny {lines.Count - 6} más" : "");

    private void SetTrading(bool trading)
    {
        _trading = trading;
        PaintMode();
        if (_held is not null)
            MarkTargets();
        else
            ResetMessage();
    }

    private void PaintMode()
    {
        foreach (var (button, on) in new[] { (_tradeButton!, _trading), (_moveButton!, !_trading) })
        {
            button.Selected = on;
            button.Background = Ui.Pressable(new Window(on ? Ui.Hand : Ui.Paper, Ui.Ink));
        }
    }

    private void Say(string text) => _message.Text = text;

    private void ResetMessage() => Say(!TwoPanes ? _open[0].Bank is { } bank ? (bank.Count == 1 ? "1 guardado" : $"{bank.Count} guardados") + (bank.ProblemCount == 0 ? "" : $", {bank.ProblemCount} sin verificar") : ""
        : _trading ? "Arrastra un Pokémon sobre otro." : "Arrastra un Pokémon a una casilla vacía.");

    // --- Elegir y soltar ---

    public void OnTap(PcPane pane, SlotView view)
    {
        if (_busy)
            return;
        if (view.Pokemon is null && _held is null && pane.Bank?.GetProblem(view.Slot.Index) is { } problem)
        {
            Dialogs.Show(Root, problem, ("Entendido", null));
            return;
        }
        if (_picking)
        {
            Pick(pane, view);
            return;
        }
        if (!TwoPanes)
        {
            if (view.Pokemon is not null)
                ShowInfo(pane, view);
            return;
        }
        if (_held is { } held && held.Pane != pane)
        {
            DropOn(pane, view);
            return;
        }
        if (view.Pokemon is not { } pk)
        {
            Release();
            return;
        }
        if (_held is { } same && same.Slot == view.Slot)
        {
            Release();
            var close = new Tile(Resource.Drawable.ic_close, "Cerrar", Ui.Paper, null);
            Dialogs.Menu(Root, BuildInfo(pane, pk), pane.Bank is null ? [new(Resource.Drawable.ic_bank, "Pasar al banco", Ui.Vault, () => SendToBank(pane, view)), close] : [close]);
            Sfx.Play("open");
            Sfx.Cry(pk);
            return;
        }
        Sfx.Play("select");
        Hold(pane, view);
    }

    public bool OnLift(PcPane pane, SlotView view)
    {
        if (_busy || view.Pokemon is null)
            return false;
        if (!TwoPanes || _picking)
        {
            OnTap(pane, view);
            return true;
        }
        Hold(pane, view);
        Sfx.Play("lift");
        view.PerformHapticFeedback(FeedbackConstants.LongPress);
        view.StartDragAndDrop(null, new SpriteShadow(view), null, 0);
        return true;
    }

    /// <summary>El Pokémon levantado se ve más grande que en la caja y por encima del dedo.</summary>
    private sealed class SpriteShadow(SlotView view) : View.DragShadowBuilder(view)
    {
        private readonly Bitmap? _sprite = Art.Sprite(view.Pokemon!);

        public override void OnProvideShadowMetrics(Point? size, Point? touch)
        {
            float scale = Ui.Dp(104) / (float)Math.Max(_sprite?.Width ?? 1, _sprite?.Height ?? 1);
            int width = Math.Max(1, (int)((_sprite?.Width ?? 1) * scale)), height = Math.Max(1, (int)((_sprite?.Height ?? 1) * scale));
            size!.Set(width, height);
            touch!.Set(width / 2, height * 4 / 5);
        }

        public override void OnDrawShadow(Canvas canvas)
        {
            if (_sprite is null)
                return;
            using var paint = new Paint { FilterBitmap = false };
            canvas.DrawBitmap(_sprite, null, new Rect(0, 0, canvas.Width, canvas.Height), paint);
        }
    }

    public bool OnSlotDrag(PcPane pane, SlotView view, DragEvent e)
    {
        if (_held is not { } held)
            return false;
        switch (e.Action)
        {
            case DragAction.Entered when view.State == SlotState.Valid:
                view.SetState(SlotState.Hover);
                break;
            case DragAction.Exited when view.State == SlotState.Hover:
                view.SetState(SlotState.Valid);
                break;
            case DragAction.Drop:
                if (held.Pane != pane)
                    DropOn(pane, view);
                else
                    Release();
                break;
            case DragAction.Ended when !e.Result:
                Release();
                break;
        }
        return true;
    }

    private void Hold(PcPane pane, SlotView view)
    {
        // Si estaba a nivel 50 temporal, viaja ya con el suyo.
        _held = (pane, view.Slot, pane.Bank is null ? LevelLoan.Restore(view.Pokemon!) : view.Pokemon!);
        MarkTargets();
    }

    private void Release()
    {
        _checking?.Cancel();
        _held = null;
        foreach (var slot in _open.SelectMany(z => z.Slots))
            slot.SetState(SlotState.Normal);
        ResetMessage();
    }

    public void OnRendered()
    {
        if (_picking && TwoPanes)
            PaintPicked();
        else if (_held is not null && TwoPanes)
            MarkTargets(); // cambió de caja con un Pokémon en la mano
    }

    /// <summary>Ilumina dónde se puede soltar. Se calcula aparte para no frenar el arrastre.</summary>
    private async void MarkTargets()
    {
        var held = _held!.Value;
        var target = Other(held.Pane);
        _checking?.Cancel();
        var checking = _checking = new CancellationTokenSource();
        bool trading = _trading;
        foreach (var slot in held.Pane.Slots)
            slot.SetState(slot.Slot == held.Slot ? SlotState.Held : SlotState.Normal);
        var slots = target.Slots.ToList();
        foreach (var slot in slots)
            slot.SetState(SlotState.Checking);

        var name = held.Pokemon.IsEgg ? "El huevo" : held.Pokemon.Nickname;
        var occupants = slots.Select(z => (View: z, z.Pokemon, z.Locked)).ToList();
        var own = await Task.Run(() => CheckEntry(held.Pokemon, target));
        if (checking.IsCancellationRequested)
            return;
        Say(!own.Allowed ? $"{name}: {own.Error}" : trading ? $"¿Por quién cambias a {name}?" : $"¿Dónde dejas a {name}?");
        foreach (var (view, occupant, locked) in occupants)
        {
            bool ok = own.Allowed && !locked && trading == occupant is not null;
            if (ok && trading)
                ok = await Task.Run(() => TransferRules.Check(LevelLoan.Restore(occupant!), held.Pane.Save).Allowed);
            if (checking.IsCancellationRequested)
                return;
            view.SetState(ok ? SlotState.Valid : SlotState.Invalid);
        }
    }

    private static TransferCheck CheckEntry(PKM pk, PcPane target) => target.Bank is null ? TransferRules.Check(pk, target.Save)
        : TransferRules.GetLeaveError(pk) is { } error ? TransferCheck.Blocked(error) : new(pk, null, []);

    private static TradeOutcome Prepare(PcPane source, Slot from, PcPane target, Slot to, bool trading, bool lower)
    {
        if (target.Bank is { } bank)
            return bank.IsLocked(to.Index) || bank.Get(to.Index) is not null ? new(null, null, "Suéltalo en una casilla vacía del banco.", [], []) : TradeService.Deposit(source.Save, from, bank);
        if (source.Bank is not null)
            return TradeService.Withdraw(source.Bank.Get(from.Index)!, target.Save, to, lower);
        return trading ? TradeService.Trade(source.Save, from, target.Save, to, lower) : TradeService.Transfer(source.Save, from, target.Save, to, lower);
    }

    private void DropOn(PcPane target, SlotView view)
    {
        var held = _held!.Value;
        Release();
        Move(held, target, view.Slot, view.Pokemon, _trading);
    }

    /// <summary>Lo guarda en la primera casilla libre, sin tener que abrir el banco antes.</summary>
    private async void SendToBank(PcPane pane, SlotView view)
    {
        if (_busy || _open.Count == 0 || view.Pokemon is not { } pk)
            return;
        if (!Scanner.HasStorageAccess())
        {
            Dialogs.Show(Root, "El banco se guarda en Documentos. Vuelve a la biblioteca, toca «Banco» y da el permiso para usarlo.", ("Entendido", null));
            return;
        }
        var from = view.Slot;
        var target = _open.Find(z => z.Bank is not null);
        if (target is null)
        {
            _busy = true;
            try { target = new PcPane(this, null, null, await Task.Run(Vault.OpenBank)); }
            catch (Exception ex) { Dialogs.Show(Root, $"No se pudo abrir el banco: {ex.Message}", ("Entendido", null)); }
            _busy = false;
            if (target is null || IsDestroyed)
                return;
        }
        var to = new Slot(false, target.Bank!.GetFirstFree());
        target.GoTo(to);
        Move((pane, from, LevelLoan.Restore(pk)), target, to, null, false);
    }

    /// <summary>La misma PC con el banco al lado, para mover varios o elegir la casilla.</summary>
    private void OpenWithBank()
    {
        if (_busy || _open.Count == 0)
            return;
        if (!Scanner.HasStorageAccess())
        {
            Dialogs.Show(Root, "El banco se guarda en Documentos. Vuelve a la biblioteca, toca «Banco» y da el permiso para usarlo.", ("Entendido", null));
            return;
        }
        (WithBank, Games, StartAt) = (true, [_open[0].Game!], _shown?.Slot);
        StartActivity(new Intent(this, typeof(PcActivity)));
        Finish();
    }

    private async void Move((PcPane Pane, Slot Slot, PKM Pokemon) held, PcPane target, Slot slot, PKM? occupant, bool trading)
    {
        var source = held.Pane;
        _busy = true;
        var outcome = await Task.Run(() => TryPrepare(false));
        _busy = false;
        if (IsDestroyed)
            return;
        if (!outcome.Success)
        {
            Sfx.Play("error");
            _returning = false;
            Dialogs.Show(Root, outcome.Error!, ("Entendido", null));
            return;
        }

        var name = held.Pokemon.IsEgg ? "el huevo" : held.Pokemon.Nickname;
        var question = trading ? $"¿Cambiar a {name} por {occupant!.Nickname}?" : $"¿Pasar a {name} {(target.Bank is null ? "a" : "al")} {target.Title}?";
        var incoming = occupant is { } other ? LevelLoan.Restore(other) : null;
        PKM[] arriving = [held.Pokemon, .. incoming is null ? (PKM[])[] : [incoming]];
        Confirm(question, outcome.Warnings, source, target, () => Commit(source, target, outcome.Source, outcome.Dest, [(held.Slot, slot.Index, held.Pokemon)], incoming, outcome.Evolutions, outcome.Loans, incoming is not null ? "Intercambio hecho y guardado." : target.Bank is null ? "Traspaso hecho y guardado." : $"{char.ToUpper(name[0])}{name[1..]} ya está en el banco."),
            GetLowerText(arriving, target), lower =>
            {
                var next = TryPrepare(lower);
                if (!next.Success)
                    return [next.Error!];
                outcome = next;
                return [.. next.Warnings];
            });

        TradeOutcome TryPrepare(bool lower)
        {
            try { return Prepare(source, held.Slot, target, slot, trading, lower); }
            catch (Exception ex) { return new TradeOutcome(null, null, $"PKHeX no pudo convertirlo: {ex.Message}", [], []); }
        }
    }

    /// <param name="lowerText">Texto de la casilla de nivel 50, o null si no hace falta.</param>
    /// <param name="prepare">Vuelve a calcular el traspaso con o sin nivel 50 y devuelve los avisos.</param>
    private void Confirm(string question, IReadOnlyList<string> notes, PcPane source, PcPane target, Action yes, string? lowerText, Func<bool, string[]> prepare)
    {
        Sfx.Play("drop");
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        body.AddView(Ui.Text(this, question, 20, Ui.Ink, Ui.Pixel));
        // M64Plus reanuda solo su autoguardado al abrir un juego, y ese estado es anterior al cambio.
        bool resumes = new[] { source, target }.Any(z => (z.Open?.File as GameFile)?.Path.Contains("/GameData/") == true);
        string[] fixedNotes = [.. resumes ? ["M64Plus: después del cambio abre el juego desde su propia lista con «Iniciar», no con «Reanudar», o se perderá el Pokémon."] : (string[])[]];
        var lines = new LinearLayout(this) { Orientation = Orientation.Vertical };
        Fill(notes);
        var pending = Task.CompletedTask;
        if (lowerText is not null)
        {
            var check = new CheckBox(this) { Text = lowerText, Typeface = Ui.Body };
            check.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
            check.SetTextColor(Ui.Ink);
            check.ButtonTintList = Android.Content.Res.ColorStateList.ValueOf(Casing.App.Case);
            check.SetMinHeight(Ui.Dp(48));
            check.CheckedChange += (_, e) => pending = Recalculate(check, e.IsChecked);
            var p = Ui.Size(Ui.Match, Ui.Wrap);
            p.TopMargin = Ui.Dp(8);
            body.AddView(check, p);
        }
        body.AddView(lines);
        var note = Ui.Text(this, ((source.Bank ?? target.Bank) is not null ? "Cierra el juego" : "Cierra los dos juegos") + " en el emulador antes de seguir y, al volver, no cargues un estado guardado anterior: desharía el cambio.", 15, Ui.InkSoft);
        note.SetPadding(0, Ui.Dp(8), 0, 0);
        body.AddView(note);
        Dialogs.Show(Root, body, ("No", _returning ? Finish : null), ("Sí", Accept));

        void Fill(IEnumerable<string> texts)
        {
            lines.RemoveAllViews();
            foreach (var warning in texts.Concat(fixedNotes))
            {
                var line = Ui.Text(this, warning, 16, Ui.Alert, Ui.BodyBold);
                line.SetPadding(0, Ui.Dp(8), 0, 0);
                lines.AddView(line);
            }
        }

        async Task Recalculate(CheckBox check, bool lower)
        {
            check.Enabled = false; // un cálculo a la vez
            Fill(await Task.Run(() => prepare(lower)));
            check.Enabled = true;
        }

        async void Accept()
        {
            _busy = true;
            await pending; // pudo marcar la casilla y aceptar enseguida
            _busy = false;
            if (!IsDestroyed)
                yes();
        }
    }

    private async void Commit(PcPane source, PcPane target, SaveFile? newSource, SaveFile? newTarget, IReadOnlyList<(Slot From, int To, PKM Pokemon)> moved, PKM? incoming, IReadOnlyList<Evolution> evolutions, IReadOnlyDictionary<string, Loan?> loans, string done)
    {
        _busy = true;
        Say("Guardando… No cierres la app.");
        PcPane[] games = [.. new[] { source, target }.Where(z => z.Bank is null)];
        string? error;
        OpenSave[]? reloaded = null;
        try
        {
            error = await Task.Run(() =>
            {
                Change? change = null;
                var title = incoming is not null ? $"{Name(moved[0].Pokemon)} por {Name(incoming)}: {source.Title} y {target.Title}"
                    : $"{(moved.Count == 1 ? Name(moved[0].Pokemon) : $"{moved.Count} Pokémon")}: de {source.Title} a {target.Title}";
                // Las dos copias se guardan juntas: el guardado avisa una vez por partida y basta la primera.
                void Backup(string _, byte[] data)
                {
                    if (change is not null)
                        return;
                    change = Vault.History.Record(title, [.. games.Select(z => (Vault.Describe((GameFile)z.Open!.File, z.Title), z.Open.Original))],
                        target.Bank is null ? [] : moved.Select(z => BankItem.Of(z.Pokemon)), source.Bank is null ? [] : moved.Select(z => BankItem.Of(z.Pokemon)), loans.Keys);
                    LevelLoan.Apply(loans); // antes que las partidas: si se corta, el nivel real ya está a salvo
                }
                var failure = target.Bank is not null ? SaveTransaction.CommitDeposit(source.Open!, newSource!, target.Bank, [.. moved.Select(z => (z.To, z.Pokemon))], Backup)
                    : source.Bank is not null ? SaveTransaction.CommitWithdraw(source.Bank, moved.Select(z => z.From.Index), target.Open!, newTarget!, Backup)
                    : SaveTransaction.Commit(source.Open!, newSource!, target.Open!, newTarget!, Backup);
                if (failure is null)
                {
                    WriteDiary(change!);
                    Vault.History.Prune();
                }
                else if (change is not null && games.All(z => z.Open!.File.Read().AsSpan().SequenceEqual(z.Open.Original)))
                {
                    LevelLoan.Apply(change.Loans!);
                    Vault.History.Delete(change); // no cambió nada: no hay nada que deshacer
                }
                // Se muestra lo que quedó escrito, no lo que se quería escribir.
                reloaded = [.. games.Select(z => OpenGame(z.Game!))];
                return failure;
            });
        }
        catch (Exception ex) { error = ex.Message; }
        _busy = false;
        if (IsDestroyed)
            return;

        void WriteDiary(Change change)
        {
            try
            {
                foreach (var (_, _, pk) in moved)
                    Diary.Add(change.Id, change.Date, pk, GetArrived(pk, target), source.Title, target.Title);
                if (incoming is not null)
                    Diary.Add(change.Id, change.Date, incoming, GetArrived(incoming, source), target.Title, source.Title);
            }
            catch (Exception) { } // el traspaso ya está hecho: el diario no puede estropearlo
        }

        // La identidad solo cambia al salir de Game Boy.
        static PKM GetArrived(PKM pk, PcPane pane) => pk is GBPKM && CheckEntry(pk, pane).Pokemon is { } after ? after : pk;

        void Refresh()
        {
            source.Reload(source.Bank is null ? reloaded?[0] ?? source.Open : null);
            target.Reload(target.Bank is null ? reloaded?[^1] ?? target.Open : null);
            if (_picking)
                SetPicking(false);
            else if (_info is null)
                ResetMessage();
            else if (_open[0].Slots.FirstOrDefault(z => z.Pokemon is not null && z.Slot.Party == moved[0].From.Party && z.Slot.Index >= moved[0].From.Index) is { } next)
                ShowInfo(_open[0], next, false); // queda listo el siguiente, para pasar varios seguidos
            else
                ShowFirst();
        }
        if (error is not null)
        {
            Refresh();
            _returning = false;
            Sfx.Play("error");
            Dialogs.Show(Root, error, ("Entendido", null));
            return;
        }
        var (start, end) = (GetCenter(source), GetCenter(target));
        // Más de seis volando a la vez no se distinguen.
        var travellers = moved.Take(6).Select((z, i) => (z.Pokemon, z.Pokemon, Spread(start, i), Spread(end, i))).ToList();
        if (incoming is not null)
            travellers.Add((incoming, incoming, end, start));
        PointF Spread(PointF p, int i) => moved.Count == 1 ? p : new PointF(p.X + Ui.Dp((i % 3 - 1) * 84), p.Y + Ui.Dp(i / 3 * 64 - 32));
        TravelScene.Play(Root, [.. travellers], () =>
        {
            Refresh();
            Sfx.Play("done");
            Sfx.Cry(incoming ?? moved[0].Pokemon);
            if (_returning)
            {
                Toast.MakeText(this, done, ToastLength.Short)!.Show();
                Finish();
                return;
            }
            PlayEvolutions(new Queue<Evolution>(evolutions), done);
        });
    }

    private static string Name(PKM pk) => pk.IsEgg ? "Huevo" : GameInfo.Strings.Species[pk.Species];

    private PointF GetCenter(View pane)
    {
        if (pane.Parent is null) // el banco, cuando no está a la vista
            pane = (View?)_info ?? Root;
        int[] a = new int[2], b = new int[2];
        pane.GetLocationInWindow(a);
        Root.GetLocationInWindow(b);
        return new PointF(a[0] - b[0] + pane.Width / 2f, a[1] - b[1] + pane.Height / 2f);
    }

    private void PlayEvolutions(Queue<Evolution> pending, string last)
    {
        if (pending.TryDequeue(out var evo))
            EvolutionScene.Play(Root, evo, () => PlayEvolutions(pending, last));
        else
            Say(last);
    }

    // --- Banco ---

    private View BuildInfo(PcPane pane, PKM pk)
    {
        var info = PokemonInfo.Build(this, pk, pane.Game?.Version ?? pk.Version);
        if (pane.Bank is null)
            return info;
        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        column.AddView(Ui.Button(this, "Descargar archivo", Ui.Hand, Ui.Ink, () => Download(Bank.GetExportName(pk), "application/octet-stream", Bank.Serialize(pk))), Ui.Size(Ui.Match, Ui.Dp(48)));
        var p = Ui.Size(Ui.Match, Ui.Wrap);
        p.TopMargin = Ui.Dp(6);
        column.AddView(info, p);
        return column;
    }

    private void DownloadAll()
    {
        if (_open.Count == 0 || _open[0].Bank is not { Count: > 0 } bank)
        {
            Say("Aún no hay nada que descargar.");
            return;
        }
        using var zip = new MemoryStream();
        bank.ExportAll(zip);
        Download($"Banco Pokemon {DateTime.Now:yyyy-MM-dd}.zip", "application/zip", zip.ToArray());
    }

    private void Download(string name, string type, byte[] data)
    {
        _download = data;
        StartActivityForResult(new Intent(Intent.ActionCreateDocument).AddCategory(Intent.CategoryOpenable)!.SetType(type)!.PutExtra(Intent.ExtraTitle, name), SaveRequest);
    }

    private void Import()
    {
        if (_open.Count != 0)
            StartActivityForResult(new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable)!.SetType("*/*")!.PutExtra(Intent.ExtraAllowMultiple, true), ImportRequest);
    }

    protected override async void OnActivityResult(int request, Result result, Intent? data)
    {
        base.OnActivityResult(request, result, data);
        if (result != Result.Ok || data is null)
            return;
        string message;
        try { message = request == SaveRequest ? await Task.Run(() => WriteDownload(data.Data!)) : await ImportFiles(data); }
        catch (Exception ex) { message = $"No se pudo completar: {ex.Message}"; }
        if (!IsDestroyed)
            Dialogs.Show(Root, message, ("Entendido", null));
    }

    private string WriteDownload(Android.Net.Uri uri)
    {
        if (_download is not { } data)
            return "Android cerró la app antes de guardar. Vuelve a pulsar Descargar.";
        using (var output = ContentResolver!.OpenOutputStream(uri, "wt")!)
            output.Write(data);
        using var check = new MemoryStream();
        using (var input = ContentResolver.OpenInputStream(uri)!)
            input.CopyTo(check);
        return check.ToArray().AsSpan().SequenceEqual(data) ? "Archivo guardado. El Pokémon sigue también en el banco." : "El archivo quedó incompleto. Descárgalo otra vez.";
    }

    private async Task<string> ImportFiles(Intent data)
    {
        var bank = _open[0].Bank!;
        var uris = data.ClipData is { } clip ? Enumerable.Range(0, clip.ItemCount).Select(i => clip.GetItemAt(i)!.Uri!).ToList() : [data.Data!];
        var (added, rejected) = await Task.Run(() =>
        {
            int count = 0;
            var errors = new List<string>();
            foreach (var uri in uris)
            {
                using var cursor = ContentResolver!.Query(uri, ["_display_name", "_size"], null, null, null);
                string name = cursor?.MoveToFirst() == true ? cursor.GetString(0) ?? "" : "";
                if (cursor is null || cursor.GetLong(1) > 16 << 20)
                {
                    errors.Add($"{name}: es demasiado grande para ser un Pokémon.");
                    continue;
                }
                using var copy = new MemoryStream();
                using (var input = ContentResolver.OpenInputStream(uri)!)
                    input.CopyTo(copy);
                var one = bank.Import(name, copy.ToArray());
                count += one.Added;
                errors.AddRange(one.Rejected);
            }
            return (count, errors);
        });
        _open[0].Reload(null);
        ResetMessage();
        ShowFirst();
        var summary = added == 1 ? "Entró 1 Pokémon al banco." : $"Entraron {added} Pokémon al banco.";
        return rejected.Count == 0 ? summary : $"{summary}\nNo entraron:\n{string.Join("\n", rejected.Take(8))}{(rejected.Count > 8 ? $"\ny {rejected.Count - 8} más" : "")}";
    }
}
