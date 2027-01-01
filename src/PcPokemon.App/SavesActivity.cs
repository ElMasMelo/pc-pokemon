using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Provider;
using Android.Views;
using PcPokemon.Engine;
using PKHeX.Core;
using Uri = Android.Net.Uri;

namespace PcPokemon.App;

/// <summary>Partidas guardadas en el teléfono y en la nube, para cargarlas en un juego o llevarlas al PC.</summary>
[Activity(ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout)]
public class SavesActivity : Activity
{
    private const int PickRequest = 1, ExportRequest = 2, NewCloudRequest = 3, OpenCloudRequest = 4;

    /// <summary>Juego para el que se abre la lista; null para verlas todas.</summary>
    public static GameEntry? Game { get; set; }

    private GameEntry? _game;
    private FrameLayout _root = null!;
    private TextView _status = null!;
    private Button _cloud = null!;
    private readonly RowAdapter _adapter = new();
    private List<StoredSave> _online = [];
    private string? _cloudProblem;
    private ShelfItem? _export;
    private bool _busy, _loaded;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        _game = Game;
        _root = new FrameLayout(this) { Background = new CaseDrawable(Casing.Bank) };
        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        column.SetPadding(Ui.Dp(12), Ui.Dp(8), Ui.Dp(12), 0);

        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.AddView(Ui.Icon(this, Resource.Drawable.ic_back, "Volver", Finish), Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        bar.AddView(Ui.Text(this, _game?.Title ?? "Partidas guardadas", 24, Color.White, Ui.Pixel), Ui.Size(0, Ui.Wrap, 1));
        bar.AddView(Ui.Icon(this, Resource.Drawable.ic_refresh, "Actualizar la lista", () => Run("Leyendo tus partidas…", () => null)), Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        column.AddView(bar, Ui.Size(Ui.Match, Ui.Wrap));

        var tools = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        tools.AddView(Ui.Tool(this, "Importar archivo", Ui.Hand, Ui.Ink, PickFile), Ui.Size(0, Ui.Match, 1));
        var save = Ui.Size(0, Ui.Match, 1);
        save.LeftMargin = Ui.Dp(10);
        tools.AddView(Ui.Tool(this, "Guardar la actual", Casing.Bank.Case, Color.White, SaveCurrent), save);
        column.AddView(tools, ToolSize());
        _cloud = Ui.Button(this, "", Casing.Bank.Case, Color.White, ShowCloud);
        column.AddView(_cloud, ToolSize());

        _status = Ui.Text(this, "", 16, Color.White);
        _status.SetPadding(Ui.Dp(4), Ui.Dp(8), Ui.Dp(4), Ui.Dp(8));
        _status.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        column.AddView(_status, Ui.Size(Ui.Match, Ui.Wrap));

        var list = new ListView(this) { Adapter = _adapter, DividerHeight = Ui.Dp(6), Divider = new Android.Graphics.Drawables.ColorDrawable(Color.Transparent) };
        list.SetPadding(Ui.Dp(12), 0, Ui.Dp(12), Ui.Dp(8));
        list.SetClipToPadding(false);
        list.SetSelector(Android.Resource.Color.Transparent);
        list.ItemClick += (_, e) => { Sfx.Play("select"); _adapter.Rows[e.Position].Open(); };
        _root.AddView(new SplitLayout(this, column, list), new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        SetContentView(_root);
        Ui.FitSystemBars(_root, this);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, new BackCallback(this));
    }

    private static LinearLayout.LayoutParams ToolSize()
    {
        var size = Ui.Size(Ui.Match, Ui.Dp(52));
        size.TopMargin = Ui.Dp(8);
        return size;
    }

    private sealed class BackCallback(SavesActivity owner) : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked() => owner.GoBack();
    }

    [Obsolete("Android 12 y anteriores")]
    public override void OnBackPressed() => GoBack();

    private void GoBack()
    {
        if (!Dialogs.Close(_root))
            Finish();
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (!_loaded)
            Run("Leyendo tus partidas…", () => null);
    }

    /// <summary>Hace un trabajo fuera de la pantalla, vuelve a leer las listas y muestra el resultado.</summary>
    /// <param name="work">Devuelve el mensaje final, o null si no hace falta decir nada.</param>
    private async void Run(string status, Func<string?> work, Action? then = null)
    {
        if (_busy)
            return;
        _busy = _loaded = true;
        _status.Text = status;
        string? message;
        bool failed = false;
        try { message = await Task.Run(work); }
        catch (Exception ex) { (message, failed) = ($"No se pudo: {ex.Message}", true); }
        try
        {
            var (items, unknown) = await Task.Run(() => SaveShelf.List(ReadCloud()));
            var shown = items.Where(z => _game is null || SaveFiles.Matches(z.Save.Version, _game.Version)).ToList();
            foreach (var version in shown.Select(z => z.Save.Version).Distinct())
                await Art.CoverAsync(GameCatalog.Get(version)); // queda en memoria para pintar las filas
            if (IsDestroyed)
                return;
            _adapter.Rows = [.. shown.Select(ToRow)];
            _adapter.NotifyDataSetChanged();
            _status.Text = shown.Count switch { 0 => "Aún no hay partidas guardadas. Importa una del PC o guarda la actual.", 1 => "1 partida guardada", var n => $"{n} partidas guardadas" };
            if (_game is null && unknown != 0)
                _status.Text += $". {(unknown == 1 ? "Un archivo de la carpeta no se reconoce" : $"{unknown} archivos de la carpeta no se reconocen")}";
            if (_cloudProblem is not null)
                _status.Text += $"\nSin nube por ahora: {_cloudProblem}";
            _cloud.Text = Cloud.IsConnected ? $"Conectado con {Cloud.Service}" : "Conectar una nube";
        }
        catch (Exception ex) { _status.Text = $"No se pudo leer la lista: {ex.Message}"; }
        _busy = false;
        if (IsDestroyed)
            return;
        if (message is not null)
            Dialogs.Show(_root, message, ("Entendido", null));
        else if (!failed)
            then?.Invoke();
    }

    /// <summary>Sin conexión, la lista del teléfono sigue funcionando.</summary>
    private List<StoredSave> ReadCloud()
    {
        _cloudProblem = null;
        if (!Cloud.IsConnected)
            return _online = [];
        try { return _online = SaveArchive.List(Cloud.Read()).Saves; }
        catch (Exception ex)
        {
            _cloudProblem = ex.Message;
            return _online;
        }
    }

    private Row ToRow(ShelfItem item)
    {
        var info = GameCatalog.Get(item.Save.Version);
        var trainer = item.Save.Trainer.Length == 0 ? "" : $"{item.Save.Trainer}, {item.Save.PlayTime} h. ";
        var place = item.Path is null ? "En la nube" : item.CloudName is null ? "En el teléfono" : "En el teléfono y en la nube";
        var cover = Art.CachedCover(item.Save.Version);
        return new(() => cover ?? Art.Sprite((ushort)info.Mascot, 0, 0, 0, info.Version.Context, false), info.Title, $"{trainer}{item.Save.Date:d MMM yyyy, HH:mm}\n{place}", () => ShowItem(item), cover is not null);
    }

    private void ShowItem(ShelfItem item)
    {
        if (_busy)
            return;
        var save = item.Save;
        var remove = new List<Tile>();
        if (item.CloudName is { } name)
            remove.Add(new(Resource.Drawable.ic_trash, "Quitar de la nube", Ui.Alert, () => AskRemove("de la nube", item.Path is not null, () => { Cloud.Edit(z => SaveArchive.Remove(z, name)); return null; })));
        if (item.Path is { } path)
            remove.Add(new(Resource.Drawable.ic_trash, "Quitar de aquí", Ui.Alert, () => AskRemove("del teléfono", item.CloudName is not null, () => { System.IO.File.Delete(path); return null; })));
        List<Tile> tiles = [new(Resource.Drawable.ic_gamepad, "Cargar en el juego", Ui.Play, () => ChooseGame(item), true)];
        if (GamesFor(save).Find(z => z.Save is not null && z.Trainer == save.Trainer) is { } current)
            tiles.Add(new(Resource.Drawable.ic_refresh, "Traer del juego", Ui.Machine, () => Refresh(item, current)));
        tiles.Add(new(Resource.Drawable.ic_share, "Exportar", Ui.Files, () => Export(item)));
        if (item.Path is null)
            tiles.Add(new(Resource.Drawable.ic_download, "Descargar", Ui.Files, () => Run("Descargando…", () => { SaveShelf.Add(SaveShelf.Load(item)); return null; })));
        if (item.CloudName is null)
            tiles.Add(new(Resource.Drawable.ic_cloud, "A la nube", Ui.Files, () => Upload(item)));
        Dialogs.Menu(_root, GameCatalog.Get(save.Version).Title, $"{(save.Trainer.Length == 0 ? "" : $"{save.Trainer}, {save.PlayTime} h\n")}{save.Date:d MMM yyyy, HH:mm}", [.. tiles, .. remove]);
    }

    private void AskRemove(string place, bool hasCopy, Func<string?> remove) => Dialogs.Show(_root,
        hasCopy ? $"¿Quitar esta partida {place}? La otra copia se queda." : $"¿Borrar esta partida {place}? Es la única copia en la lista y no se puede recuperar. Tu juego no cambia.",
        ("No", null), ("Sí, quitar", () => Run("Quitando…", remove)));

    // --- Cargar en un juego

    /// <summary>Un archivo suelto no es un destino: cuenta su ROM, como juego sin partida.</summary>
    private List<GameEntry> GamesFor(StoredSave save) => [.. (_game is null ? Scanner.Library : [_game]).Where(z => z.CanImport && SaveFiles.Matches(save.Version, z.Version))
        .Select(z => z.IsLoose ? z with { Save = null, Trainer = "", PlayTime = "", Emulator = "" } : z)
        .Where(z => z.Save is not null || z.Rom is not null).OrderBy(z => z.Save is null).DistinctBy(z => (object?)z.Rom ?? z.Save)];

    private void ChooseGame(ShelfItem item)
    {
        var games = GamesFor(item.Save);
        if (games.Count == 0)
        {
            Dialogs.Show(_root, $"No encontré {GameCatalog.Get(item.Save.Version).Title} en el teléfono. La partida se queda en la lista para cuando lo tengas.", ("Entendido", null));
            return;
        }
        if (games.Count == 1)
        {
            AskApply(item, games[0]);
            return;
        }
        Dialogs.Show(_root, "¿En qué juego la cargo?", [("Cancelar", null), .. games.Select(z => ($"{z.Title}{(z.Emulator.Length == 0 ? ", sin partida" : $", {z.Emulator}")}", (Action?)(() => AskApply(item, z))))]);
    }

    /// <summary>My Boy! no deja que otra app toque sus partidas: se ofrece un emulador que sí, o su propia importación.</summary>
    private void OfferAlternative(ShelfItem item, GameEntry game, Emulator closed)
    {
        var options = new List<(string, Action?)> { ("Cancelar", null), ($"Prepararla para {closed.Name}", () => Run("Preparando…", () =>
        {
            SaveShelf.PrepareForMyBoy(SaveShelf.Load(item), game);
            return $"Ahora, en {closed.Name}: Settings, Misc, Import saves, Select folder. Elige la carpeta Documentos/PcPokemon/MyBoy y acepta.\n\nLo que juegues ahí no se verá en esta app.";
        })) };
        if (Launcher.GetOpenAlternative(game) is { } other)
            options.Add(($"Jugarlo en {other.Name} y cargarla", () => { Launcher.Choose(game, other); AskApply(item, game); }));
        Dialogs.Show(_root, $"{closed.Name} guarda en una carpeta que Android no deja abrir a otras apps. Por eso no puedo ver ni cambiar sus partidas.", [.. options]);
    }

    private void AskApply(ShelfItem item, GameEntry game)
    {
        if (game.Rom is not null && Launcher.GetChosen(game) is { IsClosed: true } closed)
        {
            OfferAlternative(item, game, closed);
            return;
        }
        static string Describe(string trainer, string time) => trainer.Length == 0 ? "" : $" de {trainer} con {time} h";
        var text = $"Se cargará en {game.Title} la partida{Describe(item.Save.Trainer, item.Save.PlayTime)}, del {item.Save.Date:d MMM yyyy}.";
        if (game.Save is not null)
            text += $"\n\nReemplaza la que tiene ahora{Describe(game.Trainer, game.PlayTime)}. Antes guardo una copia: puedes volver con «Deshacer un cambio».";
        text += "\n\nCierra antes el juego en el emulador y no cargues un estado rápido anterior: borraría esta partida.";
        Dialogs.Show(_root, text, ("Cancelar", null), ("Cargar partida", () => Apply(item, game)));
    }

    private void Apply(ShelfItem item, GameEntry game) => Run("Cargando la partida… No cierres la app.", () =>
    {
        if (Scanner.FindTarget(game) is not { } target)
        {
            return $"{game.Title} aún no tiene dónde guardar. Ábrelo una vez con «Jugar», ciérralo y vuelve a intentarlo."
                + (game.Info.Console is "GameCube" ? " En GameCube hay que guardar una vez dentro del juego." : "")
                + "\n\nSi el emulador guarda en una carpeta protegida, conéctala desde la biblioteca.";
        }
        if (SaveShelf.Apply(SaveShelf.Load(item), game, target) is { } error)
            return error;
        Scanner.RequestFull(); // la partida pudo estrenarse en una carpeta nueva
        Scanner.Scan(false, () => { }, CancellationToken.None);
        if (_game is not null)
            _game = Scanner.Library.FirstOrDefault(z => z.Version == _game.Version && z.Rom == _game.Rom) ?? _game;
        return $"Listo: {game.Title} tiene ahora esta partida. Ábrelo y elige continuar.";
    });

    // --- Guardar

    private static StoredSave ReadCurrent(GameEntry game)
    {
        var file = game.Save!;
        var date = file.Document is null ? System.IO.File.GetLastWriteTime(file.Path) : file.Date;
        return SaveFiles.Read(file.Read(), file.Name, date) ?? throw new InvalidDataException("la partida del juego está dañada.");
    }

    /// <summary>En el teléfono siempre; en la nube también, si está conectada.</summary>
    private static string? Store(IReadOnlyList<StoredSave> saves)
    {
        foreach (var save in saves)
            SaveShelf.Add(save);
        if (!Cloud.IsConnected || saves.Count == 0)
            return null;
        try
        {
            Cloud.Edit(zip => saves.Aggregate(zip, SaveArchive.Add));
            return null;
        }
        catch (Exception ex) { return $"Quedó en el teléfono, pero no en la nube: {ex.Message}"; }
    }

    private void SaveCurrent()
    {
        if (_busy)
            return;
        var games = (_game is null ? Scanner.Library : [_game]).Where(z => z.Save is not null).ToList();
        if (games.Count == 0)
        {
            Dialogs.Show(_root, _game is null ? "No hay ninguna partida en tus juegos todavía." : $"{_game.Title} todavía no tiene partida.", ("Entendido", null));
            return;
        }
        void Save(GameEntry game) => Run("Guardando una copia…", () => Store([ReadCurrent(game)]));
        if (games.Count == 1)
            Save(games[0]);
        else
            Dialogs.Show(_root, "¿De qué juego guardo la partida?", [("Cancelar", null), .. games.Select(z => ($"{z.Title}{(z.Trainer.Length == 0 ? "" : $", {z.Trainer}")}", (Action?)(() => Save(z))))]);
    }

    private void Refresh(ShelfItem item, GameEntry game) => Run("Actualizando…", () =>
    {
        var now = ReadCurrent(game);
        if (now.Id == item.Save.Id)
            return "Ya estaba al día: el juego tiene esta misma partida.";
        // Primero se guarda la nueva; la vieja solo se quita de donde ya está la nueva.
        if (Store([now]) is { } problem)
            return problem;
        if (item.CloudName is { } name && Cloud.IsConnected)
            Cloud.Edit(z => SaveArchive.Remove(z, name));
        if (item.Path is { } path)
            System.IO.File.Delete(path);
        return null;
    });

    private void Upload(ShelfItem item)
    {
        if (Cloud.IsConnected)
            Run("Subiendo…", () => { Cloud.Edit(z => SaveArchive.Add(z, SaveShelf.Load(item))); return null; });
        else
            ShowCloud();
    }

    // --- Archivos del PC

    private static Uri Documents => DocumentsContract.BuildDocumentUri("com.android.externalstorage.documents", "primary:Documents")!;

    private void PickFile() => StartActivityForResult(new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable)!.SetType("*/*")!
        .PutExtra(Intent.ExtraAllowMultiple, true), PickRequest);

    private void Export(ShelfItem item)
    {
        _export = item;
        var rom = (_game is null ? Scanner.Library : [_game]).FirstOrDefault(z => z.Rom is not null && SaveFiles.Matches(item.Save.Version, z.Version))?.Rom?.Name;
        StartActivityForResult(new Intent(Intent.ActionCreateDocument).AddCategory(Intent.CategoryOpenable)!.SetType("application/octet-stream")!
            .PutExtra(DocumentsContract.ExtraInitialUri, Documents)!.PutExtra(Intent.ExtraTitle, SaveFiles.GetPcName(item.Save, rom)), ExportRequest);
    }

    private void Import(List<Uri> files)
    {
        ShelfItem? only = null;
        Run("Leyendo el archivo…", () =>
        {
            var saves = new List<StoredSave>();
            var rejected = new List<string>();
            foreach (var uri in files)
            {
                var (name, date, size) = Describe(uri);
                var save = size > 0x1000000 ? null : SaveFiles.Read(new GameFile("", name, size, 0, uri.ToString()).Read(), name, date);
                if (save is null)
                    rejected.Add($"{name}: no es una partida de Pokémon que la app reconozca, o está dañada.");
                else if (_game is not null && !SaveFiles.Matches(save.Version, _game.Version))
                    rejected.Add($"{name}: es de {GameCatalog.Get(save.Version).Title}, no de {_game.Title}. Impórtala desde «Partidas guardadas».");
                else
                    saves.Add(save);
            }
            var problem = Store(saves);
            if (rejected.Count != 0 || problem is not null)
                return string.Join("\n\n", new[] { saves.Count == 0 ? null : saves.Count == 1 ? "Entró 1 partida." : $"Entraron {saves.Count} partidas.", problem }.Concat(rejected).Where(z => z is not null));
            if (saves.Count == 1)
                only = SaveShelf.List([]).Items.Find(z => z.Save.Id == saves[0].Id);
            return saves.Count > 1 ? $"Entraron {saves.Count} partidas. Toca una para cargarla en su juego." : null;
        }, () =>
        {
            if (only is not null)
                ChooseGame(only);
        });
    }

    private (string Name, DateTime Date, long Size) Describe(Uri uri)
    {
        string name = "partida";
        long date = 0, size = 0;
        using (var cursor = ContentResolver!.Query(uri, null, null, null, null))
        {
            if (cursor?.MoveToFirst() == true)
            {
                int n = cursor.GetColumnIndex("_display_name"), d = cursor.GetColumnIndex("last_modified"), s = cursor.GetColumnIndex("_size");
                name = n < 0 ? name : cursor.GetString(n) ?? name;
                date = d < 0 ? 0 : cursor.GetLong(d);
                size = s < 0 ? 0 : cursor.GetLong(s);
            }
        }
        return (name, date == 0 ? DateTime.Now : DateTimeOffset.FromUnixTimeMilliseconds(date).LocalDateTime, size);
    }

    // --- Nube

    private void ShowCloud()
    {
        if (_busy)
            return;
        if (Cloud.IsConnected)
        {
            Dialogs.Show(_root, $"Tus partidas se guardan en {Cloud.Service}, en un solo archivo .zip. En el PC lo abres desde tu cuenta y ahí están todas.\n\nSi desconectas, el archivo se queda en tu cuenta.",
                ("Cerrar", null), ("Desconectar", () => Run("Desconectando…", () => { Cloud.Disconnect(); return null; })));
            return;
        }
        Dialogs.Show(_root, "Guarda tus partidas en tu propia cuenta de Google Drive, OneDrive u otra app de nube que tengas instalada. No hay que registrarse.\n\nEn la siguiente pantalla abre el menú de arriba a la izquierda, elige tu cuenta y pulsa «Guardar». La app solo ve ese archivo.",
            ("Cancelar", null),
            ("Ya tengo mi archivo de otro teléfono", () => StartCloud(new Intent(Intent.ActionOpenDocument).SetType("*/*")!, OpenCloudRequest)),
            ("Crear mi espacio", () => StartCloud(new Intent(Intent.ActionCreateDocument).SetType("application/zip")!.PutExtra(Intent.ExtraTitle, "Partidas PC Pokemon.zip")!, NewCloudRequest)));
    }

    private void StartCloud(Intent intent, int request) => StartActivityForResult(intent.AddCategory(Intent.CategoryOpenable)!
        .AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission), request);

    protected override void OnActivityResult(int request, Result result, Intent? data)
    {
        base.OnActivityResult(request, result, data);
        if (result != Result.Ok || data is null)
            return;
        var files = data.ClipData is { } clip ? Enumerable.Range(0, clip.ItemCount).Select(z => clip.GetItemAt(z)!.Uri!).ToList() : data.Data is { } one ? [one] : [];
        if (files.Count == 0)
            return;
        switch (request)
        {
            case PickRequest:
                Import(files);
                break;
            case ExportRequest when _export is { } item:
                Run("Preparando el archivo…", () =>
                {
                    var save = SaveShelf.Load(item);
                    var file = new GameFile("", "el archivo", 0, 0, files[0].ToString());
                    file.Write(save.Data);
                    if (!file.Read().AsSpan().SequenceEqual(save.Data))
                        throw new System.IO.IOException("el archivo no se escribió completo.");
                    return GetPcHelp(save);
                });
                break;
            case NewCloudRequest or OpenCloudRequest:
                Run("Conectando…", () => { Cloud.Connect(files[0]); return $"Conectado con {Cloud.Service}. Desde ahora, cada partida que guardes o importes también queda ahí. Las que ya estaban en la lista súbelas con «Guardar en línea»."; });
                break;
        }
    }

    private static string GetPcHelp(StoredSave save) => "Listo. " + GameCatalog.Get(save.Version).Console switch
    {
        "Nintendo 3DS" or "Switch" => "En el emulador del PC, abre la carpeta de datos guardados del juego y reemplaza el archivo del mismo nombre. Guarda antes una copia del que tengas.",
        "GameCube" => "En Dolphin, impórtala desde el administrador de tarjetas de memoria.",
        "Nintendo 64" => "Ponla en la carpeta de partidas del emulador, con el nombre que use para ese juego.",
        "Wii" => "Ponla en la carpeta de datos del juego dentro de Dolphin.",
        _ => "En el PC, ponla donde tu emulador guarda las partidas, con el mismo nombre que tu ROM. Si usas DeSmuME, borra o aparta el .dsv anterior de ese juego.",
    };
}
