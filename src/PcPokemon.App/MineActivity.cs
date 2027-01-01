using System.Globalization;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.App;

/// <param name="Game">Partida donde está, o null si está en el banco.</param>
public sealed record Found(PKM Pokemon, GameEntry? Game, Slot Slot, string Place)
{
    public string Species => GameInfo.Strings.Species[Pokemon.Species];
}

/// <summary>Todos los Pokémon de todas las partidas y del banco: buscar, ver qué falta y qué puede evolucionar.</summary>
[Activity(WindowSoftInputMode = SoftInput.AdjustResize | SoftInput.StateHidden, ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public class MineActivity : Activity
{
    private sealed record GameData(GameEntry Game, IPersonalTable Personal, IReadOnlyList<Found> Pokemon, IReadOnlyList<(Found Pokemon, ushort Species, ushort Partner)> Evolutions, bool Daycare);

    private static readonly string[] Tabs = ["Buscar", "Me faltan", "Evolucionan", "Shiny", "Cintas"];
    /// <summary>Partidas ya leídas; un archivo que cambia deja de ser igual y se vuelve a leer.</summary>
    private static readonly Dictionary<GameFile, GameData> Read = [];

    /// <summary>Ruta que sigue el jugador: identidad del Pokémon y tipo de objetivo.</summary>
    public const string PinnedRoute = "ruta-fijada";
    /// <summary>La biblioteca pide abrir directamente la ruta que se sigue.</summary>
    public static bool StartRoute;

    private FrameLayout _root = null!;
    private LinearLayout _tabs = null!, _goals = null!;
    private EditText _search = null!;
    private TextView _status = null!;
    private readonly RowAdapter _adapter = new();
    private List<GameData>? _games;
    private List<Found> _all = [];
    private int _unread, _tab;
    private GoalKind? _goal;
    private GameEntry? _dex; // null = lo que falta entre todos los juegos
    private (List<Found>? From, GameEntry? Game, IReadOnlyList<DexStep>? Steps) _plan;
    private static readonly (string Name, GoalKind? Kind)[] Goals = [("Todo", null), ("Ligas", GoalKind.League), ("Concursos", GoalKind.Contest), ("Combate", GoalKind.Battle), ("Cuidado", GoalKind.Care)];

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        _root = new FrameLayout(this) { Background = new CaseDrawable(Casing.Bank) };
        var column = new LinearLayout(this) { Orientation = Orientation.Vertical };
        column.SetPadding(Ui.Dp(12), Ui.Dp(8), Ui.Dp(12), 0);

        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.AddView(Ui.Icon(this, Resource.Drawable.ic_back, "Volver", Finish), Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        bar.AddView(Ui.Text(this, "Mis Pokémon", 26, Color.White, Ui.Pixel), Ui.Size(0, Ui.Wrap, 1));
        column.AddView(bar, Ui.Size(Ui.Match, Ui.Wrap));

        _tabs = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        column.AddView(Scroll(_tabs), Ui.Size(Ui.Match, Ui.Wrap));
        _goals = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _goals.SetPadding(0, Ui.Dp(8), 0, 0);
        column.AddView(Scroll(_goals), Ui.Size(Ui.Match, Ui.Wrap));

        _search = new EditText(this) { Hint = "Nombre o mote", Typeface = Ui.Body, Background = new Window(Ui.Paper, Ui.Ink), ImeOptions = Android.Views.InputMethods.ImeAction.Search };
        _search.SetSingleLine(true);
        _search.SetTextColor(Ui.Ink);
        _search.SetHintTextColor(Ui.InkSoft);
        _search.SetPadding(Ui.Dp(14), 0, Ui.Dp(14), 0);
        _search.TextChanged += (_, _) => Show();
        var size = Ui.Size(Ui.Match, Ui.Dp(52));
        size.TopMargin = Ui.Dp(8);
        column.AddView(_search, size);

        _status = Ui.Text(this, "Leyendo tus partidas…", 16, Color.White);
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
        PaintTabs();
    }

    private sealed class BackCallback(MineActivity owner) : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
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

    /// <summary>Se repite al volver del PC: pudo moverse algo.</summary>
    protected override async void OnResume()
    {
        base.OnResume();
        try
        {
            var (games, all, unread) = await Task.Run(Load);
            if (IsDestroyed)
                return;
            (_games, _all, _unread) = (games, all, unread);
            _dex = games.Find(z => z.Game.Save!.Path == _dex?.Save!.Path)?.Game; // una búsqueda nueva crea otras entradas
            PaintTabs(); // los juegos de «Me faltan» ya se conocen
            Show();
            if (StartRoute && FindPinned(all) is { } pinned)
            {
                _goal = pinned.Kind;
                ShowJourney(pinned.Pokemon);
            }
            StartRoute = false;
        }
        catch (Exception ex) { _status.Text = $"No se pudieron leer tus Pokémon: {ex.Message}"; }
    }

    private static (List<GameData>, List<Found>, int) Load()
    {
        Scanner.LoadLast();
        var games = new List<GameData>();
        var used = new HashSet<GameFile>();
        int unread = 0;
        lock (Read)
        {
            foreach (var game in Scanner.Library.Where(z => z is { Save: not null, Problem: null }))
            {
                try
                {
                    // El PC escribe en el mismo archivo: se mira su fecha ahora, no la de la última búsqueda.
                    var file = game.Save!.Document is null && new FileInfo(game.Save.Path) is { Exists: true } info ? game.Save with { Size = info.Length, Modified = info.LastWriteTimeUtc.Ticks } : game.Save;
                    if (file.Document is not null || !Read.TryGetValue(file, out var data))
                        Read[file] = data = ReadGame(game);
                    games.Add(data);
                    used.Add(file);
                }
                catch (Exception) { unread++; } // una partida ilegible no impide ver las demás
            }
            foreach (var old in Read.Keys.Where(z => !used.Contains(z)).ToList())
                Read.Remove(old);
        }
        var all = games.SelectMany(z => z.Pokemon).ToList();
        if (Scanner.HasStorageAccess())
            all.AddRange(Vault.OpenBank().All.Select(z => new Found(z.Pokemon, null, new(false, z.Slot), $"Banco {z.Slot / Bank.SlotsPerBox + 1}")));
        return (games, all, unread);
    }

    private static GameData ReadGame(GameEntry game)
    {
        var sav = PcActivity.OpenGame(game).Save;
        var found = Collection.Read(sav).Select(z => new Found(z.Pokemon, game, z.Slot, z.Slot.Party ? "Equipo" : PcPane.GetBoxName(sav, z.Slot.Index / sav.BoxSlotCount))).ToList();
        var evolutions = found.Select(z => (z, Evolution: Collection.GetTradeEvolution(z.Pokemon, sav))).Where(z => z.Evolution is not null)
            .Select(z => (z.z, z.Evolution!.Value.Species, z.Evolution.Value.Partner)).ToList();
        return new(game, sav.Personal, found, evolutions, Daycare.IsAvailable(sav));
    }

    private static HorizontalScrollView Scroll(View row)
    {
        var scroller = new HorizontalScrollView(row.Context) { HorizontalScrollBarEnabled = false };
        scroller.AddView(row);
        return scroller;
    }

    private void PaintTabs()
    {
        Paint(_tabs, Tabs, _tab, z => _tab = z);
        _goals.Visibility = _tab is 1 or 4 ? ViewStates.Visible : ViewStates.Gone;
        if (_tab == 4)
            Paint(_goals, [.. Goals.Select(z => z.Name)], Array.FindIndex(Goals, z => z.Kind == _goal), z => _goal = Goals[z].Kind);
        else if (_tab == 1)
        {
            GameEntry?[] games = [null, .. (_games ?? []).Select(z => z.Game)];
            Paint(_goals, [.. games.Select(z => z is null ? "Todos" : z.Info.Title)], Math.Max(0, Array.FindIndex(games, z => z?.Save?.Path == _dex?.Save?.Path)), z => _dex = games[z]);
        }
    }

    private void Paint(LinearLayout row, string[] names, int selected, Action<int> choose)
    {
        row.RemoveAllViews();
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            bool on = i == selected;
            var button = Ui.Button(this, names[i], on ? Ui.Hand : Casing.Bank.Dark, on ? Ui.Ink : Color.White, () => { choose(index); PaintTabs(); Show(); });
            button.Selected = on;
            var p = Ui.Size(Ui.Wrap, Ui.Dp(48));
            p.LeftMargin = i == 0 ? 0 : Ui.Dp(8);
            row.AddView(button, p);
        }
    }

    private void Show()
    {
        if (_games is null)
            return;
        var text = _search.Text?.Trim() ?? "";
        bool Matches(params string[] names) => text.Length == 0 || names.Any(z => CultureInfo.InvariantCulture.CompareInfo.IndexOf(z, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
        var strings = GameInfo.Strings.Species;
        if (_tab == 0)
        {
            _adapter.Rows = [.. _all.Where(z => Matches(z.Species, z.Pokemon.Nickname)).OrderBy(z => z.Pokemon.Species).ThenByDescending(z => z.Pokemon.CurrentLevel).Select(ToRow)];
            _status.Text = _adapter.Rows.Count == 1 ? "1 Pokémon" : $"{_adapter.Rows.Count} Pokémon";
        }
        else if (_tab == 1 && _dex is { } game)
        {
            if (_plan.From != _all || _plan.Game != game)
            {
                _adapter.Rows = [];
                _status.Text = "Buscando cómo conseguir cada uno…";
                _adapter.NotifyDataSetChanged();
                PlanDex(game);
                return;
            }
            var owned = _all.Where(z => !z.Pokemon.IsEgg).Select(z => z.Pokemon.Species).ToHashSet();
            var steps = _plan.Steps!;
            _adapter.Rows = [.. steps.Where(z => Matches(strings[z.Species])).Select(z => new Row(() => Art.Sprite(z.Species, 0, 0, 0, EntityContext.Gen9, false), strings[z.Species], z.Way switch
            {
                DexWay.Evolve => $"Evoluciona a tu {_all[z.From].Species}, nv. {_all[z.From].Pokemon.CurrentLevel}. {_all[z.From].Place}",
                DexWay.Bring => $"Tráelo: {Where(_all[z.From])}",
                DexWay.Catch => $"Captúralo: {z.Place}",
                _ => "No sale salvaje aquí: evolución, huevo, evento o intercambio",
            }, () => { if (z.From >= 0) ShowFound(_all[z.From]); else ShowPlaces(z.Species, owned); }))];
            int Ways(DexWay way) => steps.Count(z => z.Way == way);
            _status.Text = steps.Count == 0 ? "No falta ninguno, o este juego no lleva Pokédex." : $"Faltan {steps.Count}: {Ways(DexWay.Evolve)} por evolucionar, {Ways(DexWay.Bring)} por traer, {Ways(DexWay.Catch)} por capturar y {Ways(DexWay.Other)} de otra forma.";
        }
        else if (_tab == 1)
        {
            var owned = _all.Where(z => !z.Pokemon.IsEgg).Select(z => z.Pokemon.Species).ToHashSet();
            var available = Collection.GetAvailable(_games.Select(z => z.Personal));
            _adapter.Rows = [.. available.Where(z => !owned.Contains(z) && Matches(strings[z]))
                .Select(z => new Row(() => Art.Sprite(z, 0, 0, 0, EntityContext.Gen9, false), strings[z], $"N.º {z}", () => ShowPlaces(z, owned)))];
            _status.Text = $"Tienes {available.Count(owned.Contains)} de las {available.Count} especies que existen en tus juegos.";
        }
        else if (_tab == 3)
        {
            var shiny = _all.Where(z => !z.Pokemon.IsEgg && z.Pokemon.IsShiny).OrderBy(z => z.Pokemon.Species).ToList();
            var owned = shiny.Select(z => z.Pokemon.Species).ToHashSet();
            var available = Collection.GetAvailable(_games.Where(z => z.Game.Version.Generation >= 2).Select(z => z.Personal)); // en Gen 1 no se ven
            _adapter.Rows = [.. shiny.Where(z => Matches(z.Species, z.Pokemon.Nickname)).Select(ToRow),
                .. available.Where(z => !owned.Contains(z) && Matches(strings[z])).Select(z => new Row(() => Art.Sprite(z, 0, 0, 0, EntityContext.Gen9, true), strings[z], $"N.º {z}, aún no lo tienes variocolor", () => ShowPlaces(z, owned)))];
            _status.Text = $"Shiny Dex: {owned.Count} de {available.Count} especies{(shiny.Count > owned.Count ? $", {shiny.Count} en total" : "")}.";
        }
        else if (_tab == 4)
        {
            _adapter.Rows = [.. Rank(_goal).Where(z => Matches(z.Pokemon.Species, z.Pokemon.Pokemon.Nickname)).Select(z => ToRow(z.Pokemon) with
            {
                Detail = $"{(z.Got == 1 ? "1 cinta" : $"{z.Got} cintas")}, puede llegar a {z.Possible}. {Where(z.Pokemon)}",
                Open = () => ShowJourney(z.Pokemon),
            })];
            _status.Text = "Primero, los que más cintas pueden reunir. Toca uno para ver su ruta.";
        }
        else
        {
            _adapter.Rows = [.. _games.SelectMany(z => z.Evolutions).Where(z => Matches(z.Pokemon.Species, z.Pokemon.Pokemon.Nickname, strings[z.Species])).Select(z => ToRow(z.Pokemon) with
            {
                Title = $"{z.Pokemon.Species} → {strings[z.Species]}",
                Detail = $"{(z.Partner == 0 ? "" : $"Solo si lo cambias por {strings[z.Partner]}. ")}{Where(z.Pokemon)}",
            })];
            _status.Text = _adapter.Rows.Count == 0 ? "Ninguno está listo para evolucionar por intercambio." : "Evolucionan al intercambiarlos con otra partida.";
        }
        if (_unread != 0)
            _status.Text += _unread == 1 ? " No se pudo leer 1 partida." : $" No se pudieron leer {_unread} partidas.";
        _adapter.NotifyDataSetChanged();
    }

    private async void PlanDex(GameEntry game)
    {
        var all = _all;
        IReadOnlyList<DexStep> steps;
        try { steps = await Task.Run(() => DexPlan.Get(PcActivity.OpenGame(game).Save, [.. all.Select(z => z.Pokemon)], i => all[i].Game == game)); }
        catch (Exception ex)
        {
            _status.Text = $"No se pudo leer la Pokédex: {ex.Message}";
            return;
        }
        if (IsDestroyed || _all != all || _dex != game)
            return; // se eligió otro mientras tanto
        _plan = (all, game, steps);
        if (_tab == 1)
            Show();
    }

    private static string Mark(PKM pk, Goal goal) => $"hecho-{Passport.Key(pk)}-{goal.Name}";
    private static string Pin(PKM pk, GoalKind? kind, bool official) => $"{Passport.Key(pk)}|{kind}{(official ? "|oficial" : "")}";
    private static bool IsOwned(Stage stage) => Scanner.Library.Any(z => !z.IsUpdateOnly && stage.Games.Any(g => g == z.Version || z.Version.Contains(g)));

    /// <summary>El próximo paso entre los juegos que tiene el jugador.</summary>
    private static JourneyStep? GetNext(PKM pk, IEnumerable<JourneyStep> plan) => Journey.GetNext(plan.Where(z => IsOwned(z.Stage)), z => Prefs.Get(Mark(pk, z)) is not null);

    private static (Found Pokemon, GoalKind? Kind, bool Official)? FindPinned(IEnumerable<Found> all)
    {
        // shortcut: al salir de Game Boy cambia la identidad y hay que volver a fijarla; el diario podría seguirla
        if (Prefs.Get(PinnedRoute)?.Split('|') is not [var key, var kind, .. var mode] || all.FirstOrDefault(z => !z.Pokemon.IsEgg && Passport.Key(z.Pokemon) == key) is not { } found)
            return null;
        return (found, Enum.TryParse<GoalKind>(kind, out var goal) ? goal : null, mode.Length != 0);
    }

    /// <summary>El próximo paso de la ruta que se sigue, o null si ese Pokémon ya no aparece.</summary>
    public static string? DescribePinned()
    {
        if (FindPinned(Load().Item2) is not { } pinned)
            return null;
        var pk = pinned.Pokemon.Pokemon;
        var name = pk.IsNicknamed ? pk.Nickname : pinned.Pokemon.Species;
        return GetNext(pk, Journey.Plan(pk, pinned.Kind, pinned.Official)) is not { } next ? $"{name} ya completó su ruta en los juegos que tienes"
            : $"{name}, próximo paso: {next.Stage.Title}. {next.Goals[0].Goal.Name}{(next.Goals.Count > 1 ? $" y {next.Goals.Count - 1} más" : "")}.\n{next.Goals[0].Goal.How}";
    }

    /// <summary>Se calcula una vez por lectura y objetivo: escribir en el buscador no lo repite.</summary>
    private IReadOnlyList<(Found Pokemon, int Got, int Possible)> Rank(GoalKind? kind)
    {
        if (_ranked.From != _all || _ranked.Kind != kind || _ranked.Rows is null)
        {
            _ranked = (_all, kind, [.. _all.Where(z => !z.Pokemon.IsEgg).Select(z => (Pokemon: z, Score: Journey.Estimate(z.Pokemon, kind))).OrderByDescending(z => z.Score.Possible).ThenByDescending(z => z.Score.Got)
                .Select(z => (z.Pokemon, z.Score.Got, z.Score.Possible))]);
        }
        return _ranked.Rows;
    }

    private (List<Found>? From, GoalKind? Kind, IReadOnlyList<(Found Pokemon, int Got, int Possible)>? Rows) _ranked;

    private async void ShowJourney(Found found, bool? mode = null)
    {
        var pk = found.Pokemon;
        var goalKind = _goal;
        bool official = mode ?? Prefs.Get(PinnedRoute) == Pin(pk, goalKind, true);
        var pin = Pin(pk, goalKind, official);
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        list.AddView(Ui.Text(this, $"Ruta de {(pk.IsNicknamed ? pk.Nickname : found.Species)}", 21, Ui.Ink, Ui.Pixel));
        var summary = Add("Calculando por qué juegos puede pasar…", 4);
        Dialogs.Show(_root, list, ("Cerrar", null), ("Ver su ficha", () => ShowFound(found)), Prefs.Get(PinnedRoute) == pin ? ("Dejar de seguir esta ruta", () => Prefs.Set(PinnedRoute, null))
            : ("Seguir esta ruta", () =>
            {
                Prefs.Set(PinnedRoute, pin);
                Toast.MakeText(this, "La biblioteca te recordará el próximo paso.", ToastLength.Long)!.Show();
            }));
        IReadOnlyList<JourneyStep> plan;
        try { plan = await Task.Run(() => Journey.Plan(pk, goalKind, official)); }
        catch (Exception ex) { summary.Text = $"No se pudo calcular: {ex.Message}"; return; }
        var route = plan.Where(z => z.State is StepState.Back or StepState.Here or StepState.Ahead).ToList();
        var next = GetNext(pk, plan)?.Stage;
        summary.Text = route.Count == 0 ? "Con este objetivo no le queda ningún juego."
            : $"Van en el orden en que salieron los juegos.{(route.TrueForAll(z => IsOwned(z.Stage)) ? "" : " Los que no tienes te los puedes saltar.")} Toca un juego para ver sus cintas y cómo conseguirlas.";
        if (pk.Format <= 2)
        {
            var change = Ui.Tool(this, official ? "Ver todos los juegos, en orden" : "Ver solo los pasos oficiales", Ui.Paper, Ui.Ink, () =>
            {
                Dialogs.Close(_root);
                ShowJourney(found, !official);
            });
            var p = Ui.Size(Ui.Match, Ui.Dp(48));
            p.TopMargin = Ui.Dp(10);
            list.AddView(change, p);
        }
        int number = 1;
        bool warned = false;
        foreach (var step in route)
        {
            if (step.Marked && !warned)
            {
                warned = true;
                Title("Desde aquí, con ayuda de la app");
                Add("Nintendo nunca hizo un paso de Game Boy a GBA. La app sí puede pasarlo y se juega igual en el emulador, pero los verificadores lo verán como ilegal en todos los juegos que siguen. Si prefieres que siga siendo legal, toca «Ver solo los pasos oficiales».", 2);
            }
            AddCard(step, $"{number++}. {step.Stage.Title}", step.Stage == next);
        }
        var bridge = plan.Where(z => z.State == StepState.Unofficial).ToList();
        if (bridge.Count != 0)
        {
            Title("Fuera de la ruta");
            Add("La app puede pasarlo a estos juegos, pero nunca hubo un paso oficial y quedaría marcado como ilegal para siempre.", 2);
            foreach (var step in bridge)
                AddCard(step, step.Stage.Title, false);
        }
        var closed = plan.Where(z => z.State == StepState.Closed).ToList();
        if (closed.Count != 0)
        {
            Title("No puede entrar");
            foreach (var step in closed)
                Add($"{step.Stage.Title}: {step.Reason}", 4);
        }

        void AddCard(JourneyStep step, string title, bool isNext)
        {
            var stage = step.Stage;
            var owned = IsOwned(stage);
            var card = new LinearLayout(this) { Orientation = Orientation.Vertical, Background = new Window(Ui.Paper, isNext ? Ui.Hand : Ui.InkSoft) };
            card.SetPadding(Ui.Dp(6), Ui.Dp(6), Ui.Dp(6), Ui.Dp(6));
            var head = new LinearLayout(this) { Orientation = Orientation.Horizontal, Clickable = true, Focusable = true, Background = Ui.Pressable(new Android.Graphics.Drawables.ColorDrawable(Color.Transparent)) };
            head.SetGravity(GravityFlags.CenterVertical);
            head.SetPadding(Ui.Dp(6), Ui.Dp(6), Ui.Dp(6), Ui.Dp(6));
            head.SetMinimumHeight(Ui.Dp(64));
            var cover = new ImageView(this) { Alpha = owned ? 1 : 0.45f };
            cover.SetScaleType(ImageView.ScaleType.FitCenter);
            head.AddView(cover, Ui.Size(Ui.Dp(48), Ui.Dp(52)));
            LoadCover(cover, GameCatalog.Get(stage.Games.FirstOrDefault(z => Scanner.Library.Any(o => !o.IsUpdateOnly && (o.Version == z || o.Version.Contains(z))), stage.Version)));
            var texts = new LinearLayout(this) { Orientation = Orientation.Vertical };
            texts.SetPadding(Ui.Dp(12), 0, Ui.Dp(8), 0);
            texts.AddView(Ui.Text(this, title, 17, Ui.Ink, Ui.BodyBold));
            var detail = Ui.Text(this, "", 15, Ui.InkSoft);
            texts.AddView(detail);
            head.AddView(texts, Ui.Size(0, Ui.Wrap, 1));
            var arrow = Ui.Text(this, "", 20, Ui.Ink, Ui.Pixel);
            arrow.ImportantForAccessibility = ImportantForAccessibility.No;
            head.AddView(arrow);
            card.AddView(head);

            var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.SetPadding(Ui.Dp(8), 0, Ui.Dp(8), Ui.Dp(10));
            if (step.State == StepState.Back)
                body.AddView(Ui.Text(this, "Es un juego anterior al que está ahora: puede volver tal como está.", 15, Ui.Ink));
            if (stage.Note is { } note)
                body.AddView(Ui.Text(this, note, 15, Ui.Ink));
            foreach (var (goal, got) in step.Goals)
                AddGoal(body, goal, got);
            card.AddView(body);

            void Refresh()
            {
                var ribbons = step.Goals.Where(z => z.Goal.Got is not null).ToList();
                int got = ribbons.Sum(z => z.Got), total = ribbons.Sum(z => z.Goal.Total);
                int done = step.Goals.Count(z => z.Goal.Got is null && Prefs.Get(Mark(pk, z.Goal)) is not null), marks = step.Goals.Count - ribbons.Count;
                var count = total != 0 ? got >= total ? "Todas las cintas conseguidas" : $"{got} de {total} {(total == 1 ? "cinta" : "cintas")}" : done == marks ? "Hecho" : $"Sin cintas, {(marks == 1 ? "1 reto" : $"{marks} retos")}";
                bool here = found.Game is { } game && stage.Games.Any(z => game.Version == z || game.Version.Contains(z));
                detail.Text = $"{stage.Years}. {count}{(owned ? "" : "\nNo lo tienes")}{(here ? "\nEstá aquí ahora" : "")}{(isNext ? "\nPróximo paso" : "")}";
            }

            void Toggle(bool open)
            {
                body.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
                arrow.Text = open ? "▲" : "▼";
                if (OperatingSystem.IsAndroidVersionAtLeast(30))
                    head.StateDescription = open ? "Desplegado" : "Plegado";
            }

            head.Click += (_, _) => { Refresh(); Toggle(body.Visibility != ViewStates.Visible); };
            Refresh();
            Toggle(isNext);
            var p = Ui.Size(Ui.Match, Ui.Wrap);
            p.TopMargin = Ui.Dp(8);
            list.AddView(card, p);
        }

        async void LoadCover(ImageView view, GameInfoEntry game)
        {
            try
            {
                if (await Art.CoverAsync(game) is { } cover && !IsDestroyed)
                    view.SetImageBitmap(cover);
            }
            catch (Exception) { } // sin portada la tarjeta se entiende igual
        }

        void AddGoal(LinearLayout body, Goal goal, int got)
        {
            if (goal.Got is not null)
            {
                body.AddView(Meter.Row(this, goal.Name, goal.How, got, goal.Total));
                return;
            }
            // shortcut: la marca va con los datos fijos del Pokémon; si salta de Game Boy a otro formato hay que volver a ponerla
            var key = Mark(pk, goal);
            var check = new CheckBox(this) { Text = $"{goal.Name}\n{goal.How}", Typeface = Ui.Body, Checked = Prefs.Get(key) is not null };
            check.SetTextSize(Android.Util.ComplexUnitType.Sp, 16);
            check.SetTextColor(Ui.Ink);
            check.ButtonTintList = Android.Content.Res.ColorStateList.ValueOf(Casing.App.Case);
            check.SetMinHeight(Ui.Dp(48));
            check.CheckedChange += (_, e) => Prefs.Set(key, e.IsChecked ? "1" : null);
            var p = Ui.Size(Ui.Match, Ui.Wrap);
            p.TopMargin = Ui.Dp(8);
            body.AddView(check, p);
        }

        void Title(string text)
        {
            var view = Ui.Text(this, text, 19, Casing.Bank.Case, Ui.Pixel);
            view.SetPadding(0, Ui.Dp(20), 0, 0);
            list.AddView(view);
        }

        TextView Add(string text, int top)
        {
            var view = Ui.Text(this, text, 16, Ui.Ink);
            view.SetPadding(0, Ui.Dp(top), 0, 0);
            list.AddView(view);
            return view;
        }
    }

    private static string Where(Found found) => found.Game is { } game ? $"{game.Info.Title}{(game.Trainer.Length == 0 ? "" : $" ({game.Trainer})")}, {found.Place}" : found.Place;

    private Row ToRow(Found found)
    {
        var pk = found.Pokemon;
        var name = pk.IsEgg ? $"Huevo de {found.Species}" : pk.IsNicknamed ? $"{pk.Nickname} ({found.Species})" : found.Species;
        return new(() => Art.Sprite(pk), $"{name}{(pk.IsEgg ? "" : $", nv. {pk.CurrentLevel}")}{(pk.IsShiny ? " ★" : "")}", Where(found), () => ShowFound(found));
    }

    private void ShowFound(Found found)
    {
        var tiles = new List<Tile>();
        if (found.Game is not null)
        {
            tiles.Add(new(Resource.Drawable.ic_bank, "Pasar al banco", Ui.Vault, () =>
            {
                PcActivity.DepositStart = true;
                Open(found);
            }, true));
            tiles.Add(new(Resource.Drawable.ic_trade, "Intercambiar", Ui.Swap, () => { LibraryActivity.TradeFrom = found; Finish(); }));
        }
        tiles.Add(new(Resource.Drawable.ic_pc, "Ver su caja", Ui.Machine, () => Open(found)));
        if (!found.Pokemon.IsEgg)
            tiles.Add(new(Resource.Drawable.ic_route, "Ruta y diario", Ui.Goals, () => ShowMore(found)));
        tiles.Add(new(Resource.Drawable.ic_close, "Cerrar", Ui.Paper, null));
        Dialogs.Menu(_root, PokemonInfo.Build(this, found.Pokemon, found.Game?.Version ?? found.Pokemon.Version), [.. tiles]);
    }

    private void ShowMore(Found found)
    {
        List<Tile> tiles = [new(Resource.Drawable.ic_route, "Ruta de cintas", Ui.Goals, () => ShowJourney(found)), new(Resource.Drawable.ic_book, "Diario", Ui.Files, () => ShowDiary(found))];
        if (_games?.Find(z => z.Game == found.Game) is { Daycare: true } game)
            tiles.Add(new(Resource.Drawable.ic_egg, "Crianza", Ui.Mine, () => ShowCouples(found, game)));
        Dialogs.Menu(_root, $"¿Qué quieres ver de {(found.Pokemon.IsNicknamed ? found.Pokemon.Nickname : found.Species)}?", "", [.. tiles]);
    }

    private void ShowDiary(Found found)
    {
        var pk = found.Pokemon;
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        list.AddView(Ui.Text(this, $"Diario de {(pk.IsNicknamed ? pk.Nickname : found.Species)}", 21, Ui.Ink, Ui.Pixel));
        var travels = Diary.Of(pk);
        var start = travels.Count == 0 ? DateTime.MaxValue : travels[0].Date;
        if (pk.Format >= 3)
            Add("Origen", $"{GameCatalog.Get(pk.Version).Title}. Entrenador original: {pk.OriginalTrainerName}.");
        foreach (var (generation, left) in Passport.GetPast(pk).Where(z => z.Generation != pk.Format && z.Left < start.AddMinutes(-1))) // si sigue en ese formato, aquel viaje se deshizo
            Add($"{left:d MMM yyyy}", $"Salió de un juego de {generation}.ª generación. La app aún no llevaba diario.");
        for (int i = 0; i < travels.Count; i++)
        {
            var travel = travels[i];
            int ribbons = travel.Ribbons - (i == 0 ? 0 : travels[i - 1].Ribbons);
            Add($"{travel.Date:d MMM yyyy, HH:mm}", $"De {travel.From} a {travel.To}. Era {GameInfo.Strings.Species[travel.Species]}, nv. {travel.Level}.{(ribbons > 0 ? i == 0 ? $" Llevaba {ribbons} cintas." : $" Ganó {ribbons} cintas antes de irse." : "")}");
        }
        Add("Hoy", $"{found.Species}, nv. {pk.CurrentLevel}, en {Where(found)}.");
        Dialogs.Show(_root, list, ("Cerrar", null));

        void Add(string when, string what)
        {
            var title = Ui.Text(this, when, 17, Casing.Bank.Case, Ui.BodyBold);
            title.SetPadding(0, Ui.Dp(14), 0, 0);
            list.AddView(title);
            list.AddView(Ui.Text(this, what, 16, Ui.Ink));
        }
    }

    private async void ShowCouples(Found found, GameData game)
    {
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        list.AddView(Ui.Text(this, $"Parejas para {found.Species} en {game.Game.Info.Title}", 21, Ui.Ink, Ui.Pixel));
        var summary = Ui.Text(this, "Buscando parejas…", 16, Ui.Ink);
        list.AddView(summary);
        Dialogs.Show(_root, list, ("Cerrar", null));
        var others = game.Pokemon.Where(z => z != found).ToList();
        IReadOnlyList<Couple> couples;
        try { couples = await Task.Run(() => Daycare.GetCouples(found.Pokemon, [.. others.Select(z => z.Pokemon)], game.Game.Version)); }
        catch (Exception ex) { summary.Text = $"No se pudo calcular: {ex.Message}"; return; }
        int format = found.Pokemon.Format;
        summary.Text = couples.Count == 0 ? "Ninguno de los que tienes en esta partida puede criar con él. Hace falta uno del otro sexo y del mismo grupo huevo, o un Ditto."
            : $"{(couples.Count == 1 ? "Hay 1 pareja" : $"Hay {couples.Count} parejas")} en esta partida. Primero, las que enseñan más movimientos huevo."
            + (format >= 3 ? " Para que la cría herede una naturaleza, dale al padre o la madre que la tiene una Piedra Eterna" + (format <= 4 ? "; en estos juegos no siempre funciona." : ".") : "");
        foreach (var couple in couples.Take(40)) // más no se leen, y cada fila es una vista
        {
            var pk = others[couple.Partner].Pokemon;
            var title = Ui.Text(this, $"{others[couple.Partner].Species}{(pk.Gender switch { 0 => " ♂", 1 => " ♀", _ => "" })}, nv. {pk.CurrentLevel}", 17, Casing.Bank.Case, Ui.BodyBold);
            title.SetPadding(0, Ui.Dp(14), 0, 0);
            list.AddView(title);
            var lines = new List<string> { $"Huevo de {GameInfo.Strings.Species[couple.Egg]}. {others[couple.Partner].Place}." };
            if (couple.Moves.Count != 0)
                lines.Add($"Puede heredar: {string.Join(", ", couple.Moves.Select(z => GameInfo.Strings.Move[z]))}.");
            int perfect = Daycare.GetPerfect(pk);
            if (format >= 3)
                lines.Add($"Naturaleza {GameInfo.Strings.Natures[(int)pk.Nature]}, {perfect} IV perfectos.");
            else
                lines.Add($"{perfect} DV perfectos.");
            list.AddView(Ui.Text(this, string.Join("\n", lines), 16, Ui.Ink));
        }
    }

    private void Open(Found found)
    {
        PcActivity.WithBank = found.Game is null;
        PcActivity.Games = found.Game is null ? [] : [found.Game];
        PcActivity.StartAt = found.Slot;
        StartActivity(new Intent(this, typeof(PcActivity)));
    }

    /// <summary>Buscar lugares en todos los juegos tarda: se hace solo para la especie que se toca.</summary>
    private async void ShowPlaces(ushort species, HashSet<ushort> owned)
    {
        var name = GameInfo.Strings.Species[species];
        var body = Ui.Text(this, $"{name}\n\nBuscando en tus juegos…", 17, Ui.Ink);
        Dialogs.Show(_root, body, ("Cerrar", null));
        var games = _games!.Where(z => z.Personal.IsSpeciesInGame(species)).DistinctBy(z => z.Game.Version).ToList();
        var lines = await Task.Run(() =>
        {
            var result = new List<string>();
            foreach (var game in games)
            {
                IReadOnlyList<string> places;
                try { places = Habitat.Find(species, game.Game.Version); }
                catch (Exception) { continue; } // almacenes como Stadium no tienen lugares
                if (places.Count != 0)
                    result.Add($"{game.Game.Info.Title}\n{string.Join("\n", places.Take(6))}{(places.Count > 6 ? $"\ny {places.Count - 6} lugares más" : "")}");
            }
            var previous = games.SelectMany(z => Collection.GetPreviousStages(species, z.Game.Version.Context)).Distinct().ToList();
            if (previous.Count != 0)
                result.Add($"Evoluciona desde {string.Join(" o ", previous.Select(z => GameInfo.Strings.Species[z] + (owned.Contains(z) ? " (ya lo tienes)" : "")))}.");
            return result;
        });
        body.Text = $"{name}\n\n{(lines.Count == 0 ? "No aparece en la naturaleza en tus juegos: se consigue por evento, huevo o intercambio." : string.Join("\n\n", lines))}";
    }
}
