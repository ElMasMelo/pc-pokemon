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
    private sealed record Row(Func<Bitmap?> Sprite, string Title, string Detail, Action Open);
    private sealed record GameData(GameEntry Game, IPersonalTable Personal, IReadOnlyList<Found> Pokemon, IReadOnlyList<(Found Pokemon, ushort Species, ushort Partner)> Evolutions);

    private static readonly string[] Tabs = ["Buscar", "Me faltan", "Evolucionan"];
    /// <summary>Partidas ya leídas; un archivo que cambia deja de ser igual y se vuelve a leer.</summary>
    private static readonly Dictionary<GameFile, GameData> Read = [];

    private FrameLayout _root = null!;
    private LinearLayout _tabs = null!;
    private EditText _search = null!;
    private TextView _status = null!;
    private readonly RowAdapter _adapter = new();
    private List<GameData>? _games;
    private List<Found> _all = [];
    private int _unread, _tab;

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
        column.AddView(_tabs, Ui.Size(Ui.Match, Ui.Wrap));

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
        list.SetSelector(Android.Resource.Color.Transparent);
        list.ItemClick += (_, e) => { Sfx.Play("select"); _adapter.Rows[e.Position].Open(); };
        column.AddView(list, Ui.Size(Ui.Match, 0, 1));
        _root.AddView(column, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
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
            Show();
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
        return new(game, sav.Personal, found, evolutions);
    }

    private void PaintTabs()
    {
        _tabs.RemoveAllViews();
        for (int i = 0; i < Tabs.Length; i++)
        {
            int tab = i;
            bool on = tab == _tab;
            var button = Ui.Button(this, Tabs[i], on ? Ui.Hand : Casing.Bank.Dark, on ? Ui.Ink : Color.White, () => { _tab = tab; PaintTabs(); Show(); });
            button.SetPadding(Ui.Dp(6), 0, Ui.Dp(6), 0);
            button.Selected = on;
            var p = Ui.Size(0, Ui.Dp(48), 1);
            p.LeftMargin = i == 0 ? 0 : Ui.Dp(8);
            _tabs.AddView(button, p);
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
        else if (_tab == 1)
        {
            var owned = _all.Where(z => !z.Pokemon.IsEgg).Select(z => z.Pokemon.Species).ToHashSet();
            var available = Collection.GetAvailable(_games.Select(z => z.Personal));
            _adapter.Rows = [.. available.Where(z => !owned.Contains(z) && Matches(strings[z]))
                .Select(z => new Row(() => Art.Sprite(z, 0, 0, 0, EntityContext.Gen9, false), strings[z], $"N.º {z}", () => ShowPlaces(z, owned)))];
            _status.Text = $"Tienes {available.Count(owned.Contains)} de las {available.Count} especies que existen en tus juegos.";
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

    private static string Where(Found found) => found.Game is { } game ? $"{game.Info.Title}{(game.Trainer.Length == 0 ? "" : $" ({game.Trainer})")}, {found.Place}" : found.Place;

    private Row ToRow(Found found)
    {
        var pk = found.Pokemon;
        var name = pk.IsEgg ? $"Huevo de {found.Species}" : pk.IsNicknamed ? $"{pk.Nickname} ({found.Species})" : found.Species;
        return new(() => Art.Sprite(pk), $"{name}{(pk.IsEgg ? "" : $", nv. {pk.CurrentLevel}")}{(pk.IsShiny ? " ★" : "")}", Where(found), () => ShowFound(found));
    }

    private void ShowFound(Found found)
    {
        var options = new List<(string, Action?)> { ("Cerrar", null) };
        if (found.Game is not null)
            options.Add(("Intercambiar con otro juego", () => { LibraryActivity.TradeFrom = found; Finish(); }));
        options.Add(("Ver en su caja", () => Open(found)));
        Dialogs.Show(_root, PokemonInfo.Build(this, found.Pokemon, found.Game?.Version ?? found.Pokemon.Version), [.. options]);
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

    private sealed class RowAdapter : BaseAdapter<Row>
    {
        public IReadOnlyList<Row> Rows = [];
        public override int Count => Rows.Count;
        public override Row this[int position] => Rows[position];
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View? convert, ViewGroup? parent)
        {
            var view = convert as LinearLayout ?? Create(parent!.Context!);
            var row = Rows[position];
            ((ImageView)view.GetChildAt(0)!).SetImageDrawable(Ui.Sharp(row.Sprite()));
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
}
