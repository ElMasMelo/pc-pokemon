using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Views;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.App;

[Activity(MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout)]
public class LibraryActivity : Activity
{
    private const int LinkRequest = 1, CoverRequest = 2, ExportRequest = 3, ImportRequest = 4;

    private FrameLayout _root = null!;
    private GridView _grid = null!;
    private LinearLayout _filters = null!;
    private TextView _status = null!;
    private LinearLayout _tools = null!, _moreTools = null!;
    private readonly CardAdapter _adapter = new();
    private CancellationTokenSource? _scan;
    private string? _console;
    private GameEntry? _tradeSource;
    private Slot? _tradeSlot;
    /// <summary>Pokémon elegido en «Mis Pokémon» para intercambiar.</summary>
    public static Found? TradeFrom { get; set; }
    private GameVersion _coverTarget;
    private Release? _offered;
    private TextView _route = null!;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        _root = new FrameLayout(this) { Background = new CaseDrawable(Casing.App) };
        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };

        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetPadding(Ui.Dp(16), Ui.Dp(8), Ui.Dp(8), Ui.Dp(4));
        var title = Ui.Text(this, "PC Pokémon", 28, Color.White, Ui.Pixel);
        bar.AddView(title, Ui.Size(0, Ui.Wrap, 1));
        ImageButton sound = null!;
        sound = Ui.Icon(this, Sfx.Muted ? Resource.Drawable.ic_mute : Resource.Drawable.ic_sound, "Activar o silenciar sonidos", () =>
        {
            Sfx.Muted = !Sfx.Muted;
            sound.SetImageResource(Sfx.Muted ? Resource.Drawable.ic_mute : Resource.Drawable.ic_sound);
            Sfx.Play("select");
        });
        bar.AddView(sound, Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        bar.AddView(Ui.Icon(this, Resource.Drawable.ic_link, "Conectar carpeta de un emulador", LinkEmulator), Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        bar.AddView(Ui.Icon(this, Resource.Drawable.ic_restore, "Copias: deshacer cambios, guardar o recuperar tus datos", ShowCopies), Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        bar.AddView(Ui.Icon(this, Resource.Drawable.ic_refresh, "Buscar juegos en todo el teléfono", () => Scan(true)), Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        column.AddView(bar, Ui.Size(Ui.Match, Ui.Wrap));

        _status = Ui.Text(this, "", 16, Color.White);
        _status.SetPadding(Ui.Dp(16), 0, Ui.Dp(16), Ui.Dp(8));
        _status.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        column.AddView(_status, Ui.Size(Ui.Match, Ui.Wrap));

        _tools = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _tools.AddView(Ui.WithIcon(Ui.Tool(this, "Banco", Ui.Vault, Color.White, () => Open(null, null, true)), Resource.Drawable.ic_bank), Ui.Size(0, Ui.Match, 1));
        var mine = Ui.Size(0, Ui.Match, 1.3f);
        mine.LeftMargin = Ui.Dp(10);
        _tools.AddView(Ui.WithIcon(Ui.Tool(this, "Mis Pokémon", Ui.Mine, Color.White, () => StartActivity(new Intent(this, typeof(MineActivity)))), Resource.Drawable.ic_ball), mine);
        column.AddView(_tools, ToolSize());
        _moreTools = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _moreTools.AddView(Ui.WithIcon(Ui.Tool(this, "Partidas", Ui.Files, Color.White, () => OpenSaves(null)), Resource.Drawable.ic_save), Ui.Size(0, Ui.Match, 1));
        var guide = Ui.Size(0, Ui.Match, 1.3f);
        guide.LeftMargin = Ui.Dp(10);
        _moreTools.AddView(Ui.WithIcon(Ui.Tool(this, "Guía", Ui.Paper, Ui.Ink, () => Guide.Show(_root)), Resource.Drawable.ic_book), guide);
        column.AddView(_moreTools, ToolSize());
        _route = Ui.Button(this, "", Ui.Hand, Ui.Ink, () =>
        {
            MineActivity.StartRoute = true;
            StartActivity(new Intent(this, typeof(MineActivity)));
        });
        _route.SetPadding(Ui.Dp(12), Ui.Dp(8), Ui.Dp(12), Ui.Dp(8));
        _route.SetMaxLines(5); // algunas explicaciones son largas: enteras están en la ruta
        _route.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        _route.Visibility = ViewStates.Gone;
        var routeSize = Ui.Size(Ui.Match, Ui.Wrap);
        routeSize.SetMargins(Ui.Dp(16), 0, Ui.Dp(16), Ui.Dp(10));
        column.AddView(_route, routeSize);

        _filters = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _filters.SetPadding(Ui.Dp(12), 0, Ui.Dp(12), Ui.Dp(8));
        var scroller = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        scroller.AddView(_filters);
        var main = new LinearLayout(this) { Orientation = Orientation.Vertical };
        main.AddView(scroller, Ui.Size(Ui.Match, Ui.Wrap));

        _grid = new GridView(this) { Adapter = _adapter, StretchMode = StretchMode.StretchColumnWidth };
        _grid.SetNumColumns(-1); // auto_fit
        _grid.SetHorizontalSpacing(Ui.Dp(12));
        _grid.SetVerticalSpacing(Ui.Dp(12));
        _grid.SetPadding(Ui.Dp(16), Ui.Dp(4), Ui.Dp(16), Ui.Dp(24));
        _grid.SetClipToPadding(false);
        _grid.SetSelector(Android.Resource.Color.Transparent);
        _grid.ItemClick += (_, e) => Pick(_adapter.Items[e.Position]);
        _grid.ItemLongClick += (_, e) => ShowOptions(_adapter.Items[e.Position]);
        main.AddView(_grid, Ui.Size(Ui.Match, 0, 1));

        _root.AddView(new SplitLayout(this, column, main, wide =>
        {
            title.Visibility = wide ? ViewStates.Gone : ViewStates.Visible;
            _filters.SetPadding(Ui.Dp(12), Ui.Dp(wide ? 8 : 0), Ui.Dp(12), Ui.Dp(8));
            _grid.SetColumnWidth(Ui.Dp(wide ? 230 : 156));
            _adapter.NotifyDataSetChanged(); // la tarjeta cambia de forma
        }), new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        SetContentView(_root);
        Ui.FitSystemBars(_root, this);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, new BackCallback(this));
    }

    private static LinearLayout.LayoutParams ToolSize()
    {
        var size = Ui.Size(Ui.Match, Ui.Dp(52));
        size.SetMargins(Ui.Dp(16), 0, Ui.Dp(16), Ui.Dp(10));
        return size;
    }

    /// <param name="game">Solo las de este juego; null para todas.</param>
    private void OpenSaves(GameEntry? game)
    {
        if (!Scanner.HasStorageAccess())
        {
            AskForAccess(); // la lista vive en Documentos
            return;
        }
        SavesActivity.Game = game;
        StartActivity(new Intent(this, typeof(SavesActivity)));
    }

    private sealed class BackCallback(LibraryActivity owner) : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked() => owner.GoBack();
    }

    [Obsolete("Android 12 y anteriores")]
    public override void OnBackPressed() => GoBack();

    private void GoBack()
    {
        if (Dialogs.Close(_root))
            return;
        if (_tradeSource is null)
        {
            Finish();
            return;
        }
        _tradeSource = null;
        Refresh();
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (TradeFrom is { } found)
        {
            (_tradeSource, _tradeSlot, _console) = (found.Game, found.Slot, null);
            TradeFrom = null;
        }
        Refresh();
        if (_offered is { } release && PackageManager!.CanRequestPackageInstalls())
        {
            _offered = null;
            OfferUpdate(release);
        }
        if (Scanner.HasStorageAccess() || ContentResolver!.PersistedUriPermissions.Count != 0)
            Scan();
        else if (_root.FindViewWithTag("dialog") is null)
            _root.Post(AskForAccess);
    }

    protected override void OnPause()
    {
        _scan?.Cancel();
        base.OnPause();
    }

    private void AskForAccess() => Dialogs.Show(_root,
        "Para encontrar tus juegos y partidas, la app necesita permiso para leer y escribir archivos en el teléfono. Tus partidas no salen de él, salvo que conectes una nube para guardarlas.",
        ("Ahora no", null), ("Dar permiso", RequestAccess));

    private void RequestAccess()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            RequestPermissions([Android.Manifest.Permission.WriteExternalStorage], 0);
            return;
        }
        try { StartActivity(new Intent(Settings.ActionManageAppAllFilesAccessPermission, Android.Net.Uri.Parse("package:" + PackageName))); }
        catch (ActivityNotFoundException) { StartActivity(new Intent(Settings.ActionManageAllFilesAccessPermission)); }
    }

    /// <param name="full">Buscar en todo el almacenamiento, no solo donde ya había juegos.</param>
    private async void Scan(bool full = false)
    {
        _scan?.Cancel();
        var scan = _scan = new CancellationTokenSource();
        string? error = null;
        try
        {
            if (Scanner.Library.Count == 0)
            {
                await Task.Run(Scanner.LoadLast);
                if (scan.IsCancellationRequested || IsDestroyed)
                    return;
                Refresh();
            }
            await Task.Run(() => Scanner.Scan(full, () => RunOnUiThread(() =>
            {
                if (!scan.IsCancellationRequested && _tradeSource is null)
                    _status.Text = "Buscando juegos en todo el teléfono…";
            }), scan.Token));
        }
        catch (Exception ex) { error = ex.Message; }
        if (scan.IsCancellationRequested || IsDestroyed)
            return;
        Refresh();
        if (error is not null)
            _status.Text = $"No se pudo completar la búsqueda: {error}";
        ShowRoute();
        if (_root.FindViewWithTag("dialog") is null && await Updater.CheckAsync() is { } release && !IsDestroyed && _root.FindViewWithTag("dialog") is null)
            OfferUpdate(release);
    }

    /// <summary>Recuerda el próximo paso de la ruta que sigue el jugador.</summary>
    private async void ShowRoute()
    {
        if (Prefs.Get(MineActivity.PinnedRoute) is null)
        {
            _route.Visibility = ViewStates.Gone;
            return;
        }
        string? text;
        try { text = await Task.Run(MineActivity.DescribePinned); }
        catch (Exception) { text = null; } // es un recordatorio: si falla, la biblioteca sigue igual
        if (IsDestroyed)
            return;
        _route.Text = text;
        _route.Visibility = text is null ? ViewStates.Gone : ViewStates.Visible;
    }

    private void OfferUpdate(Release release) => Dialogs.Show(_root,
        $"Hay una versión nueva: {release.Version}. Tienes la {Updater.Installed}.\n{(release.Notes.Length > 400 ? release.Notes[..400] + "…" : release.Notes)}",
        ("Ahora no", null), ("Actualizar", () => Update(release)));

    private async void Update(Release release)
    {
        if (!Updater.CanInstall(this))
        {
            _offered = release; // se vuelve a ofrecer al regresar de los ajustes
            return;
        }
        try { await Updater.InstallAsync(release, z => _status.Text = $"Descargando la versión {release.Version}: {z} %"); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.IO.IOException or Java.Lang.Exception)
        {
            Dialogs.Show(_root, $"No se pudo actualizar: {ex.Message}", ("Entendido", null));
        }
        Refresh();
    }

    private void Refresh()
    {
        var games = Scanner.Library;
        if (_tradeSource is { } source)
            _status.Text = $"{source.Info.Title}: elige el otro juego para intercambiar.";
        else if (games.Count == 0)
            _status.Text = !Scanner.Ready ? "" : Scanner.HasStorageAccess() ? "No hay juegos de Pokémon a la vista. Si tu emulador guarda en su propia carpeta, conéctala con el botón de arriba." : "";
        else
            _status.Text = games.Count(z => z.Save is not null) is 1 ? "1 partida lista" : $"{games.Count(z => z.Save is not null)} partidas listas";

        _tools.Visibility = _moreTools.Visibility = _tradeSource is null ? ViewStates.Visible : ViewStates.Gone;

        var consoles = GameCatalog.Consoles.Where(z => games.Any(g => g.Info.Console == z)).ToList();
        if (_console is not null && !consoles.Contains(_console))
            _console = null;
        _filters.RemoveAllViews();
        if (consoles.Count > 1)
        {
            foreach (var name in consoles.Prepend(null))
            {
                bool on = name == _console;
                var chip = Ui.Button(this, name ?? "Todos", on ? Ui.Hand : Casing.App.Dark, on ? Ui.Ink : Color.White, () => { _console = name; Refresh(); });
                chip.Selected = on;
                var p = Ui.Size(Ui.Wrap, Ui.Dp(48));
                p.RightMargin = Ui.Dp(8);
                _filters.AddView(chip, p);
            }
        }
        _adapter.Items = [.. games.Where(z => (_console is null || z.Info.Console == _console) && (_tradeSource is null || (z.Save is not null && z.Save != _tradeSource.Save)))];
        _adapter.NotifyDataSetChanged();
    }

    private void Pick(GameEntry game)
    {
        if (_tradeSource is { } source)
        {
            _tradeSource = null;
            PcActivity.StartAt = _tradeSlot;
            Open(source, game);
            return;
        }
        Sfx.Play("select");
        var tiles = new List<Tile>();
        var text = "";
        if (game.Rom is not null && !game.IsUpdateOnly)
            tiles.Add(new(Resource.Drawable.ic_play, Launcher.GetChosen(game) is { } emulator ? $"Jugar en {emulator.Name}" : "Jugar", Ui.Play, () => Play(game), true));
        if (game.Save is null)
        {
            text = game.Problem is null && Launcher.GetChosen(game) is { IsClosed: true } closed
                ? $"{closed.Name} guarda en una carpeta que Android no deja abrir a otras apps, así que su partida no se ve aquí. {(Launcher.GetOpenAlternative(game) is { } other ? $"Con {other.Name} sí: cámbialo en Ajustes." : "Con RetroArch sí.")}"
                : game.IsUpdateOnly ? game.Problem!
                : game.Problem is not null ? "Es una versión modificada: puedes jugarla, pero su PC no se puede abrir."
                : "No encontré su partida. En Partidas puedes importar una, por ejemplo la de tu PC. Si ya guardaste en el juego, pulsa arriba el botón de buscar o conecta la carpeta de tu emulador.";
        }
        else
        {
            text = game.Problem ?? (game.Trainer.Length == 0 ? "" : $"{game.Trainer}, {game.PlayTime} h");
            tiles.Add(new(Resource.Drawable.ic_pc, "Ver PC", Ui.Machine, () => Open(game, null)));
            if (game.Problem is null)
            {
                tiles.Add(new(Resource.Drawable.ic_bank, "Banco", Ui.Vault, () => Open(game, null, true)));
                tiles.Add(new(Resource.Drawable.ic_trade, "Intercambiar", Ui.Swap, () => { (_tradeSource, _tradeSlot, _console) = (game, null, null); Refresh(); }));
                tiles.Add(new(Resource.Drawable.ic_trophy, "Logros", Ui.Goals, () => ShowProgress(game)));
            }
        }
        if (game.CanImport || game.Save is not null)
            tiles.Add(new(Resource.Drawable.ic_save, "Partidas", Ui.Files, () => OpenSaves(game)));
        tiles.Add(new(Resource.Drawable.ic_settings, "Ajustes", Ui.Paper, () => ShowOptions(game)));
        Dialogs.Menu(_root, game.Title, text, [.. tiles]);
    }

    private async void ShowProgress(GameEntry game)
    {
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        list.AddView(Ui.Text(this, game.Info.Title, 21, Ui.Ink, Ui.Pixel));
        var summary = Ui.Text(this, "Leyendo la partida…", 16, Ui.Ink);
        summary.SetLineSpacing(0, 1.2f);
        list.AddView(summary);
        Dialogs.Show(_root, list, ("Cerrar", null));
        try
        {
            var (p, all) = await Task.Run(() =>
            {
                var sav = PcActivity.OpenGame(game).Save;
                return (Progress.Get(sav), Progress.GetAchievements(sav, [.. Collection.Read(sav).Select(z => z.Pokemon)]));
            });
            var lines = new List<string>();
            if (p.Badges is { } badges)
                lines.Add($"Medallas: {badges} de {p.BadgeTotal}{(badges < p.BadgeTotal ? $", faltan {p.BadgeTotal - badges}" : "")}");
            if (p.League is { } league)
                lines.Add(league ? "Liga Pokémon: superada" : "Liga Pokémon: pendiente");
            if (p.Species != 0)
                lines.Add($"Pokédex: {p.Caught} capturados y {p.Seen} vistos, de {p.Species}");
            lines.Add($"Logros: {all.Count(z => z.Done)} de {all.Count}");
            summary.Text = string.Join("\n", lines);
            foreach (var achievement in all.OrderBy(z => z.Done).ThenByDescending(z => (double)z.Got / z.Total))
                list.AddView(Meter.Row(this, achievement.Title, achievement.Goal, achievement.Got, achievement.Total));
        }
        catch (Exception ex) { summary.Text = $"No se pudo leer la partida: {ex.Message}"; }
    }

    private void Open(GameEntry? first, GameEntry? second, bool bank = false)
    {
        if (bank && !Scanner.HasStorageAccess())
        {
            AskForAccess(); // el banco vive en Documentos para sobrevivir si se desinstala la app
            return;
        }
        if (second?.Problem is { } problem)
        {
            Dialogs.Show(_root, $"{second.Info.Title}\n{problem}", ("Entendido", null));
            Refresh();
            return;
        }
        PcActivity.WithBank = bank;
        PcActivity.Games = [.. new[] { first, second }.OfType<GameEntry>()];
        StartActivity(new Intent(this, typeof(PcActivity)));
    }

    private void LinkEmulator() => Dialogs.Show(_root,
        "Algunos emuladores, como Dolphin o Eden, guardan en una carpeta protegida. En la siguiente pantalla abre el menú lateral, elige el emulador y pulsa «Usar esta carpeta». Solo hace falta una vez.",
        ("Cancelar", null), ("Elegir carpeta", () => StartActivityForResult(new Intent(Intent.ActionOpenDocumentTree)
            .AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission), LinkRequest)));

    private void ShowOptions(GameEntry game)
    {
        var tiles = new List<Tile> { new(Resource.Drawable.ic_image, "Portada", Ui.Paper, () => ChooseCover(game)) };
        if (game.Rom is not null)
            tiles.Add(new(Resource.Drawable.ic_gamepad, "Emulador", Ui.Paper, () => ChooseEmulator(game)));
        Dialogs.Menu(_root, game.Title, "", [.. tiles]);
    }

    private void Play(GameEntry game)
    {
        if (Launcher.GetChosen(game) is not { } emulator)
            ChooseEmulator(game);
        else if (Launcher.NeedsFolder(game, emulator))
            Dialogs.Show(_root, $"{emulator.Name} aún no tiene permiso para abrir tus juegos. Solo hace falta una vez:\n\n1. En {emulator.Name}, toca «Cargar contenido» y luego «Abrir…».\n2. Entra en la carpeta {System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(game.Rom!.Path))}, donde está este juego, y pulsa «Usar esta carpeta».\n3. Vuelve aquí y pulsa Jugar.",
                ("Cancelar", null), ($"Abrir {emulator.Name}", () => Launcher.Launch(this, game, emulator)));
        else if (Launcher.Launch(this, game, emulator))
        {
            if (game.Save is null)
                Scanner.RequestFull();
        }
        else
            Toast.MakeText(this, $"{emulator.Name} no dejó abrir el juego directamente: elígelo en su lista.", ToastLength.Long)!.Show();
    }

    private void ChooseEmulator(GameEntry game)
    {
        var installed = Launcher.GetInstalled(game.Info.Console);
        if (installed.Count == 0)
        {
            Dialogs.Show(_root, $"No encontré ningún emulador de {game.Info.Console} compatible en el teléfono.", ("Entendido", null));
            return;
        }
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        list.AddView(Ui.Text(this, $"¿Con qué emulador juegas a {game.Title}?", 19, Ui.Ink, Ui.Pixel));
        var hint = Ui.Text(this, "Se recordará. Para cambiarlo, toca el juego y entra en Ajustes.", 15, Ui.InkSoft);
        hint.SetPadding(0, Ui.Dp(4), 0, Ui.Dp(4));
        list.AddView(hint);
        foreach (var emulator in installed)
        {
            var button = Ui.Button(this, emulator.Name, Casing.App.Case, Color.White, () =>
            {
                Dialogs.Close(_root);
                Launcher.Choose(game, emulator);
                Play(game);
            });
            button.SetCompoundDrawables(GetIcon(emulator.Package), null, null, null);
            var p = Ui.Size(Ui.Match, Ui.Dp(56));
            p.TopMargin = Ui.Dp(8);
            list.AddView(button, p);
        }
        Dialogs.Show(_root, list, ("Cancelar", null));
    }

    private Android.Graphics.Drawables.Drawable GetIcon(string package)
    {
        var icon = PackageManager!.GetApplicationIcon(package);
        icon.SetBounds(0, 0, Ui.Dp(36), Ui.Dp(36));
        return icon;
    }

    private void ChooseCover(GameEntry game)
    {
        _coverTarget = game.Version;
        var options = new List<(string, Action?)> { ("Cancelar", null) };
        if (System.IO.File.Exists(Art.CustomCoverPath(game.Version)))
            options.Add(("Quitar la mía", () => { System.IO.File.Delete(Art.CustomCoverPath(game.Version)); Art.ForgetCover(game.Version); Refresh(); }));
        options.Add(("Elegir imagen", () => StartActivityForResult(new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable)!.SetType("image/*"), CoverRequest)));
        Dialogs.Show(_root, $"Portada de {game.Info.Title}", [.. options]);
    }

    protected override void OnActivityResult(int request, Result result, Intent? data)
    {
        base.OnActivityResult(request, result, data);
        if (result != Result.Ok || data?.Data is not { } uri)
            return;
        if (request == ExportRequest)
        {
            Export(uri);
            return;
        }
        if (request == ImportRequest)
        {
            Import(uri);
            return;
        }
        if (request == LinkRequest)
        {
            ContentResolver!.TakePersistableUriPermission(uri, data.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission));
            return; // OnResume vuelve a buscar
        }
        try
        {
            using var input = ContentResolver!.OpenInputStream(uri)!;
            using (var output = System.IO.File.Create(Art.CustomCoverPath(_coverTarget)))
                input.CopyTo(output);
            Art.ForgetCover(_coverTarget);
        }
        catch (Exception ex) when (ex is System.IO.IOException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "No se pudo leer esa imagen.", ToastLength.Long)!.Show();
        }
    }

    private void ShowCopies() => Dialogs.Menu(_root, "Copias",
        "Tus datos son el origen de cada Pokémon, el nivel real de los que están a 50, su diario, lo que marcaste en las rutas y la ruta que sigues. Guárdalos antes de cambiar de teléfono o desinstalar la app.",
        new(Resource.Drawable.ic_undo, "Deshacer un cambio", Ui.Swap, ShowHistory, true),
        new(Resource.Drawable.ic_download, "Recuperar datos", Ui.Files, () => StartActivityForResult(new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable)!.SetType("*/*")!
            .PutExtra(Android.Provider.DocumentsContract.ExtraInitialUri, Android.Provider.DocumentsContract.BuildDocumentUri("com.android.externalstorage.documents", "primary:Documents")), ImportRequest)),
        new(Resource.Drawable.ic_share, "Guardar mis datos", Ui.Files, () => StartActivityForResult(new Intent(Intent.ActionCreateDocument).AddCategory(Intent.CategoryOpenable)!.SetType("application/zip")!
            .PutExtra(Android.Provider.DocumentsContract.ExtraInitialUri, Android.Provider.DocumentsContract.BuildDocumentUri("com.android.externalstorage.documents", "primary:Documents"))!.PutExtra(Intent.ExtraTitle, $"PC Pokemon {DateTime.Now:yyyy-MM-dd}.zip"), ExportRequest)));

    private async void Export(Android.Net.Uri uri)
    {
        string text;
        try
        {
            await Task.Run(() =>
            {
                using var output = ContentResolver!.OpenOutputStream(uri, "wt")!;
                AppData.Export(output, Prefs.GetMarks());
            });
            text = "Tus datos quedaron guardados.\n\nEl banco no va en este archivo: sus Pokémon están en Documentos/PcPokemon/Banco. En otro teléfono, la app solo acepta de ahí los que sean legales.";
        }
        catch (Exception ex) { text = $"No se pudieron guardar: {ex.Message}"; }
        if (!IsDestroyed)
            Dialogs.Show(_root, text, ("Entendido", null));
    }

    private async void Import(Android.Net.Uri uri)
    {
        string text;
        try
        {
            var result = await Task.Run(() =>
            {
                using var input = ContentResolver!.OpenInputStream(uri)!;
                using var copy = new System.IO.MemoryStream(); // el lector de .zip necesita poder retroceder
                input.CopyTo(copy);
                copy.Position = 0;
                return AppData.Import(copy);
            });
            foreach (var (key, value) in result.Marks.Where(z => Prefs.Get(z.Key) is null))
                Prefs.Set(key, value);
            text = $"Listo. Entraron {result.Passports} registros de origen y {result.Travels} viajes. Lo que ya tenías no cambió.";
            if (result.Rejected != 0)
                text += $"\n\n{result.Rejected} no entraron porque están dañados o no son de un Pokémon legal.";
            ShowRoute();
        }
        catch (Exception ex) { text = $"No se pudo recuperar: {ex.Message}"; }
        if (!IsDestroyed)
            Dialogs.Show(_root, text, ("Entendido", null));
    }

    private void ShowHistory()
    {
        var changes = Vault.History.List().Reverse().ToList();
        if (changes.Count == 0)
        {
            Dialogs.Show(_root, "Aún no hay cambios que deshacer. Se guarda una copia antes de cada traspaso o intercambio.", ("Entendido", null));
            return;
        }
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        list.AddView(Ui.Text(this, "¿Qué cambio quieres deshacer?", 19, Ui.Ink, Ui.Pixel));
        foreach (var change in changes)
        {
            var row = Ui.Text(this, $"{change.Title}\n{change.Date:d MMM yyyy, HH:mm}", 16, Ui.Ink);
            row.SetPadding(Ui.Dp(8), Ui.Dp(10), Ui.Dp(8), Ui.Dp(10));
            row.Background = Ui.Pressable(new Android.Graphics.Drawables.ColorDrawable(Color.Transparent));
            row.Click += (_, _) => { Dialogs.Close(_root); AskUndo(change); };
            list.AddView(row, Ui.Size(Ui.Match, Ui.Wrap));
        }
        Dialogs.Show(_root, list, ("Cerrar", null));
    }

    private void AskUndo(Change change)
    {
        var plan = Vault.History.GetPlan(change);
        var games = plan.SelectMany(z => z.Files).DistinctBy(z => z.Document ?? z.Path).Select(z => z.Title).ToList();
        var text = $"{change.Title}\n\n{(games.Count == 1 ? $"{games[0]} volverá" : $"Volverán todos juntos: {string.Join(", ", games)}. Cada uno quedará")} como estaba el {change.Date:d MMM, HH:mm}. Lo que jugaste después se pierde.";
        if (plan.Count > 1)
            text += $"\n\nTambién se deshacen {(plan.Count == 2 ? "un cambio posterior" : $"{plan.Count - 1} cambios posteriores")} con esos mismos juegos, para no duplicar ni perder Pokémon.";
        if (plan.Any(z => z.Legacy))
            text += "\n\nEs una copia de una versión anterior de la app, que no anotaba el banco: si ese Pokémon pasó por él, podría quedar repetido.";
        Dialogs.Show(_root, text + "\n\nCierra antes esos juegos en el emulador.", ("No", null), ("Sí, deshacer", () => Undo(change)));
    }

    private async void Undo(Change change)
    {
        _scan?.Cancel();
        _status.Text = "Deshaciendo… No cierres la app.";
        string? error;
        try
        {
            error = await Task.Run(() =>
            {
                var undone = Vault.History.GetPlan(change).Select(z => z.Id).ToList();
                var problem = Vault.History.Undo(change, Vault.Open, Vault.OpenBank());
                if (problem is null)
                    Diary.Remove(undone);
                return problem;
            });
        }
        catch (Exception ex) { error = ex.Message; }
        if (IsDestroyed)
            return;
        Dialogs.Show(_root, error ?? "Listo: todo volvió a como estaba.", ("Entendido", null));
        Scan();
    }

    private sealed class CardAdapter : BaseAdapter<GameEntry>
    {
        public IReadOnlyList<GameEntry> Items = [];
        public override int Count => Items.Count;
        public override GameEntry this[int position] => Items[position];
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View? convert, ViewGroup? parent)
        {
            var card = convert as GameCard ?? new GameCard(parent!.Context!);
            card.Bind(Items[position]);
            return card;
        }
    }
}

/// <summary>Tarjeta con forma de etiqueta de cartucho: el color es el de la edición.</summary>
public sealed class GameCard : LinearLayout
{
    private readonly ImageView _cover;
    private readonly TextView _title, _detail;
    private GameEntry? _game;
    private bool? _wide;

    public GameCard(Context context) : base(context)
    {
        SetPadding(Ui.Dp(8), Ui.Dp(8), Ui.Dp(8), Ui.Dp(10));
        _cover = new ImageView(context);
        _cover.SetScaleType(ImageView.ScaleType.FitCenter);
        AddView(_cover);
        _title = Ui.Text(context, "", 18, Color.White, Ui.Pixel);
        _title.SetMinLines(2);
        _title.SetMaxLines(2);
        _title.SetPadding(Ui.Dp(2), Ui.Dp(6), 0, 0);
        var texts = new LinearLayout(context) { Orientation = Orientation.Vertical };
        texts.AddView(_title, Ui.Size(Ui.Match, Ui.Wrap));
        _detail = Ui.Text(context, "", 14, Color.White);
        _detail.SetMinLines(2);
        _detail.SetMaxLines(2);
        _detail.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        _detail.SetPadding(Ui.Dp(2), Ui.Dp(2), 0, 0);
        texts.AddView(_detail, Ui.Size(Ui.Match, Ui.Wrap));
        AddView(texts);
    }

    /// <summary>En horizontal la portada va al lado del texto: así caben varias filas.</summary>
    private void Arrange(bool wide)
    {
        if (_wide == wide)
            return;
        _wide = wide;
        Orientation = wide ? Orientation.Horizontal : Orientation.Vertical;
        _cover.LayoutParameters = wide ? Ui.Size(Ui.Dp(84), Ui.Dp(88)) : Ui.Size(Ui.Match, Ui.Dp(150));
        var texts = GetChildAt(1)!;
        texts.LayoutParameters = wide ? Ui.Size(0, Ui.Wrap, 1) : Ui.Size(Ui.Match, Ui.Wrap);
        texts.SetPadding(Ui.Dp(wide ? 8 : 0), 0, 0, 0);
    }

    public async void Bind(GameEntry game)
    {
        _game = game;
        Arrange(Ui.IsWide(Context!));
        var color = new Color(unchecked((int)game.Info.Color));
        // Se oscurece hasta que el texto blanco se lea bien sobre cualquier edición.
        while (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B > 95)
            color = new Color(color.R * 9 / 10, color.G * 9 / 10, color.B * 9 / 10);
        Background = Ui.Pressable(new Window(color, new Color(color.R / 3, color.G / 3, color.B / 3)));
        Alpha = game.Save is null ? 0.6f : 1;
        _title.Text = game.Title;
        var trainer = game.PlayTime.Length == 0 ? game.Trainer : $"{game.Trainer}, {game.PlayTime} h";
        _detail.Text = game.Save is null ? game.Problem is null ? "Sin partida todavía" : game.IsUpdateOnly ? "Falta el juego base" : "ROM modificada: solo para jugar" : trainer.Length == 0 ? $"{game.Info.Console}\n{game.Emulator}" : $"{trainer}\n{game.Emulator}";
        ContentDescription = $"{_title.Text}. {_detail.Text}";

        if (Art.CachedCover(game.Version) is not { } cover)
        {
            var mascot = Art.Sprite((ushort)game.Info.Mascot, 0, 0, 0, game.Version.Context, false);
            _cover.SetImageDrawable(Ui.Sharp(mascot));
            cover = await Art.CoverAsync(game.Info);
        }
        if (cover is not null && _game == game)
            _cover.SetImageBitmap(cover);
    }
}
