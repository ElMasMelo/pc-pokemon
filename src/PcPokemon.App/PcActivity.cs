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

    public FrameLayout Root { get; private set; } = null!;
    private LinearLayout _panes = null!;
    private TextView _message = null!;
    private ScrollView? _info;
    private Button? _tradeButton, _moveButton;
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
        Root.AddView(column, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        SetContentView(Root);
        Ui.FitSystemBars(Root, this);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, new BackCallback(this));

        Say("Encendiendo el PC…");
        var games = Games;
        bool withBank = WithBank;
        try
        {
            var (saves, bank) = await Task.Run(() => (games.Select(OpenGame).ToList(), withBank ? Bank.Open(BankFolder) : null));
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
            if (TwoPanes)
            {
                ResetMessage();
                return;
            }
            _info = new ScrollView(this) { Background = new Window(Ui.Paper, Ui.Ink) };
            _info.SetPadding(Ui.Dp(6), Ui.Dp(6), Ui.Dp(6), Ui.Dp(6));
            _panes.AddView(_info, HalfSize(Resources!.Configuration!));
            if (bank is null)
                ((View)_message.Parent!).Visibility = ViewStates.Gone;
            ResetMessage();
            ShowFirst();
        }
        catch (Exception ex)
        {
            Dialogs.Show(Root, $"No se pudo abrir la partida: {ex.Message}", ("Volver", Finish));
        }
    }

    private static OpenSave OpenGame(GameEntry game)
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
    }

    private static LinearLayout.LayoutParams HalfSize(Configuration config)
        => GetDirection(config) == Orientation.Vertical ? Ui.Size(Ui.Match, 0, 1) : Ui.Size(0, Ui.Match, 1);

    private void ShowFirst()
    {
        _info!.RemoveAllViews();
        if (_open[0].Slots.Where(z => z.Pokemon is not null).OrderByDescending(z => z.Slot.Party).FirstOrDefault() is { } first)
            ShowInfo(_open[0], first, false);
        else
            _info.AddView(Ui.Text(this, _open[0].Bank is null ? "Esta caja está vacía." : "Tu banco está vacío. Para guardar un Pokémon, elige un juego en la biblioteca y pulsa «Mover al banco o traer».", 17, Ui.Ink, Ui.Pixel));
    }

    private void ShowInfo(PcPane pane, SlotView view, bool sound = true)
    {
        foreach (var slot in pane.Slots)
            slot.SetState(slot == view ? SlotState.Selected : SlotState.Normal);
        _info!.RemoveAllViews();
        _info.AddView(BuildInfo(pane, view.Pokemon!));
        if (sound)
        {
            Sfx.Play("open");
            Sfx.Cry(view.Pokemon!);
        }
        _info.ScrollTo(0, 0);
    }

    private sealed class BackCallback(PcActivity owner) : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked() => owner.GoBack();
    }

    [Obsolete("Android 12 y anteriores")]
    public override void OnBackPressed() => GoBack();

    private void GoBack()
    {
        if (_busy || Dialogs.Close(Root))
            return; // nunca salir con una escritura a medias
        if (_held is not null)
            Release();
        else
            Finish();
    }

    private View BuildMessageBar()
    {
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal, Background = new Window(Ui.Paper, Ui.Ink) };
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
        if (Games.Count == 2)
        {
            _moveButton = Ui.Button(this, "Traspaso", Ui.Paper, Ui.Ink, () => SetTrading(false));
            _tradeButton = Ui.Button(this, "Intercambio", Ui.Paper, Ui.Ink, () => SetTrading(true));
            foreach (var button in new[] { _moveButton, _tradeButton })
            {
                button.SetTextSize(Android.Util.ComplexUnitType.Sp, 15);
                button.SetPadding(Ui.Dp(10), 0, Ui.Dp(10), 0);
                var p = Ui.Size(Ui.Wrap, Ui.Dp(48));
                p.LeftMargin = Ui.Dp(6);
                bar.AddView(button, p);
            }
            PaintMode();
        }
        return bar;
    }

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

    private void ResetMessage() => Say(!TwoPanes ? _open[0].Bank is { } bank ? bank.Count == 1 ? "1 Pokémon guardado" : $"{bank.Count} Pokémon guardados" : ""
        : _trading ? "Arrastra un Pokémon sobre otro." : "Arrastra un Pokémon a una casilla vacía.");

    // --- Elegir y soltar ---

    public void OnTap(PcPane pane, SlotView view)
    {
        if (_busy)
            return;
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
            Dialogs.Show(Root, BuildInfo(pane, pk), ("Cerrar", null));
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
        if (!TwoPanes)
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
        _held = (pane, view.Slot, view.Pokemon!);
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
        if (_held is not null && TwoPanes)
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
                ok = await Task.Run(() => TransferRules.Check(occupant!, held.Pane.Save).Allowed);
            if (checking.IsCancellationRequested)
                return;
            view.SetState(ok ? SlotState.Valid : SlotState.Invalid);
        }
    }

    private static TransferCheck CheckEntry(PKM pk, PcPane target) => target.Bank is null ? TransferRules.Check(pk, target.Save)
        : TransferRules.GetLeaveError(pk) is { } error ? TransferCheck.Blocked(error) : new(pk, null, []);

    private static TradeOutcome Prepare(PcPane source, Slot from, PcPane target, Slot to, bool trading)
    {
        if (target.Bank is { } bank)
            return bank.IsLocked(to.Index) || bank.Get(to.Index) is not null ? new(null, null, "Suéltalo en una casilla vacía del banco.", [], []) : TradeService.Deposit(source.Save, from);
        if (source.Bank is not null)
            return TradeService.Withdraw(source.Bank.Get(from.Index)!, target.Save, to);
        return trading ? TradeService.Trade(source.Save, from, target.Save, to) : TradeService.Transfer(source.Save, from, target.Save, to);
    }

    private async void DropOn(PcPane target, SlotView view)
    {
        var held = _held!.Value;
        var (source, slot, trading) = (held.Pane, view.Slot, _trading);
        Release();
        _busy = true;
        var outcome = await Task.Run(() =>
        {
            try { return Prepare(source, held.Slot, target, slot, trading); }
            catch (Exception ex) { return new TradeOutcome(null, null, $"PKHeX no pudo convertirlo: {ex.Message}", [], []); }
        });
        _busy = false;
        if (IsDestroyed)
            return;
        if (!outcome.Success)
        {
            Sfx.Play("error");
            Dialogs.Show(Root, outcome.Error!, ("Entendido", null));
            return;
        }

        var name = held.Pokemon.IsEgg ? "el huevo" : held.Pokemon.Nickname;
        var question = trading ? $"¿Cambiar a {name} por {view.Pokemon!.Nickname}?" : $"¿Pasar a {name} {(target.Bank is null ? "a" : "al")} {target.Title}?";
        Sfx.Play("drop");
        var incoming = view.Pokemon;
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        body.AddView(Ui.Text(this, question, 20, Ui.Ink, Ui.Pixel));
        // M64Plus reanuda solo su autoguardado al abrir un juego, y ese estado es anterior al cambio.
        bool resumes = new[] { source, target }.Any(z => (z.Open?.File as GameFile)?.Path.Contains("/GameData/") == true);
        string[] warnings = [.. outcome.Warnings, .. resumes ? ["M64Plus: después del cambio abre el juego desde su propia lista con «Iniciar», no con «Reanudar», o se perderá el Pokémon."] : (string[])[]];
        foreach (var warning in warnings)
        {
            var line = Ui.Text(this, warning, 16, Ui.Alert, Ui.BodyBold);
            line.SetPadding(0, Ui.Dp(8), 0, 0);
            body.AddView(line);
        }
        var note = Ui.Text(this, (WithBank ? "Cierra el juego" : "Cierra los dos juegos") + " en el emulador antes de seguir y, al volver, no cargues un estado guardado anterior: desharía el cambio.", 15, Ui.InkSoft);
        note.SetPadding(0, Ui.Dp(8), 0, 0);
        body.AddView(note);
        Dialogs.Show(Root, body, ("No", null), ("Sí", () => Commit(source, held.Slot, held.Pokemon, target, slot, incoming, outcome)));
    }

    private async void Commit(PcPane source, Slot from, PKM pokemon, PcPane target, Slot to, PKM? incoming, TradeOutcome outcome)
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
                var backups = new Queue<PcPane>(games); // el guardado las pide en este mismo orden
                void Backup(string _, byte[] data)
                {
                    var pane = backups.Dequeue();
                    Backups.Save((GameFile)pane.Open!.File, pane.Title, data);
                }
                var failure = target.Bank is not null ? SaveTransaction.CommitDeposit(source.Open!, outcome.Source!, target.Bank, to.Index, pokemon, Backup)
                    : source.Bank is not null ? SaveTransaction.CommitWithdraw(source.Bank, from.Index, target.Open!, outcome.Dest!, Backup)
                    : SaveTransaction.Commit(source.Open!, outcome.Source!, target.Open!, outcome.Dest!, Backup);
                // Se muestra lo que quedó escrito, no lo que se quería escribir.
                reloaded = [.. games.Select(z => OpenGame(z.Game!))];
                if (failure is null)
                {
                    foreach (var game in games)
                        TryPrune((GameFile)game.Open!.File);
                }
                return failure;
            });
        }
        catch (Exception ex) { error = ex.Message; }
        _busy = false;
        if (IsDestroyed)
            return;

        void Refresh()
        {
            source.Reload(source.Bank is null ? reloaded?[0] ?? source.Open : null);
            target.Reload(target.Bank is null ? reloaded?[^1] ?? target.Open : null);
            ResetMessage();
        }
        if (error is not null)
        {
            Refresh();
            Sfx.Play("error");
            Dialogs.Show(Root, error, ("Entendido", null));
            return;
        }
        var (start, end) = (GetCenter(source), GetCenter(target));
        TravelScene.Play(Root, incoming is null ? [(pokemon, pokemon, start, end)] : [(pokemon, pokemon, start, end), (incoming, incoming, end, start)], () =>
        {
            Refresh();
            Sfx.Play("done");
            Sfx.Cry(incoming ?? pokemon);
            PlayEvolutions(new Queue<Evolution>(outcome.Evolutions), incoming is null ? "Traspaso hecho y guardado." : "Intercambio hecho y guardado.");
        });
    }

    /// <summary>Una copia vieja que no se pudo borrar no convierte en fallo un cambio ya guardado.</summary>
    private static void TryPrune(GameFile file)
    {
        try { Backups.Prune(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private PointF GetCenter(View pane)
    {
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

    private static readonly string BankFolder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Backups.Folder)!, "Banco");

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
