using Android.Content;
using Android.Graphics;
using Android.Views;
using PcPokemon.Engine;
using PKHeX.Core;

namespace PcPokemon.App;

/// <summary>Una máquina: la partida de un juego con sus cajas y su equipo, o el banco de la app.</summary>
public sealed class PcPane : LinearLayout
{
    private readonly PcActivity _owner;
    private readonly TextView _boxName;
    private readonly SlotGrid _grid, _party;
    private readonly List<SlotView> _boxSlots = [], _partySlots = [];
    private int _box;

    /// <summary>Partida abierta; null si esta máquina es el banco.</summary>
    public GameEntry? Game { get; }
    public OpenSave? Open { get; private set; }
    public Bank? Bank { get; }
    public SaveFile Save => Open!.Save;
    public string Title => Game?.Info.Title ?? "Banco Pokémon";
    private int BoxCount => Bank?.BoxCount ?? Save.BoxCount;
    private int SlotsPerBox => Bank is null ? Save.BoxSlotCount : Bank.SlotsPerBox;
    private Casing Look => Bank is null ? Casing.Of(Save) : Casing.Bank;
    public IEnumerable<SlotView> Slots => _boxSlots.Concat(_partySlots);

    public PcPane(PcActivity owner, GameEntry? game, OpenSave? open, Bank? bank) : base(owner)
    {
        (_owner, Game, Open, Bank) = (owner, game, open, bank);
        Orientation = Orientation.Vertical;
        Background = new CaseDrawable(Look);
        SetPadding(Ui.Dp(8), 0, Ui.Dp(8), Ui.Dp(4));

        var bar = new LinearLayout(owner) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        var title = Ui.Text(owner, game is null ? Title : $"{Title}\n{(game.Trainer.Length == 0 ? game.Emulator : game.Trainer)}", 15, Color.White, Ui.Pixel);
        title.SetMaxLines(2);
        title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        bar.AddView(title, Ui.Size(0, Ui.Wrap, 1));
        bar.AddView(Arrow(Resource.Drawable.ic_left, "Caja anterior", -1), Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        _boxName = Ui.Text(owner, "", 17, Ui.Ink, Ui.Pixel);
        _boxName.Gravity = GravityFlags.Center;
        _boxName.SetSingleLine(true);
        _boxName.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        _boxName.Background = Ui.Pressable(new Window(Ui.Paper, Ui.Ink));
        _boxName.SetPadding(Ui.Dp(8), 0, Ui.Dp(8), 0);
        _boxName.Click += (_, _) => ChooseBox();
        bar.AddView(_boxName, Ui.Size(Ui.Dp(124), Ui.Dp(40)));
        bar.AddView(Arrow(Resource.Drawable.ic_right, "Caja siguiente", 1), Ui.Size(Ui.Dp(48), Ui.Dp(48)));
        AddView(bar, Ui.Size(Ui.Match, Ui.Dp(48)));

        int slots = SlotsPerBox;
        _grid = new SlotGrid(owner, slots % 6 == 0 ? 6 : 5, MoveBox);
        Fill(_grid, _boxSlots, slots);
        AddView(_grid, Ui.Size(Ui.Match, 0, 1));

        _party = new SlotGrid(owner, 6, null);
        if (bank is null && TradeService.HasParty(Save))
        {
            Fill(_party, _partySlots, 6);
            var p = Ui.Size(Ui.Match, Ui.Dp(58));
            p.TopMargin = Ui.Dp(4);
            _party.Background = new Window(Look.Dark, Look.Dark);
            _party.ContentDescription = "Equipo";
            AddView(_party, p);
        }
        _box = bank is null ? Math.Clamp(Save.CurrentBox, 0, BoxCount - 1) : 0;
        Render();
    }

    private View Arrow(int icon, string label, int step)
    {
        var view = Ui.Icon(Context!, icon, label, () => MoveBox(step));
        // Mantener el Pokémon sobre la flecha pasa de caja sin soltarlo.
        bool over = false;
        void Turn()
        {
            if (!over)
                return;
            MoveBox(step);
            view.PostDelayed(Turn, 800);
        }
        view.Drag += (_, e) =>
        {
            e.Handled = true;
            if (e.Event!.Action == DragAction.Entered)
            {
                over = true;
                view.PostDelayed(Turn, 500);
            }
            else if (e.Event.Action is DragAction.Exited or DragAction.Ended or DragAction.Drop)
            {
                over = false;
                e.Handled = e.Event.Action != DragAction.Drop;
            }
        };
        return view;
    }

    private void Fill(SlotGrid grid, List<SlotView> list, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var slot = new SlotView(Context!);
            slot.Click += (_, _) => _owner.OnTap(this, slot);
            slot.LongClick += (_, e) => e.Handled = _owner.OnLift(this, slot);
            slot.Drag += (_, e) => e.Handled = _owner.OnSlotDrag(this, slot, e.Event!);
            grid.AddView(slot);
            list.Add(slot);
        }
    }

    public void MoveBox(int step)
    {
        _box = (_box + step + BoxCount) % BoxCount;
        Render();
    }

    private void ChooseBox()
    {
        var list = new LinearLayout(Context) { Orientation = Orientation.Vertical };
        for (int i = 0; i < BoxCount; i++)
        {
            int box = i, count = Enumerable.Range(box * SlotsPerBox, SlotsPerBox).Count(s => GetPokemon(s) is { Species: not 0 });
            var row = Ui.Text(Context!, $"{GetBoxName(i)}  ({count}/{SlotsPerBox})", 18, Ui.Ink, Ui.Pixel);
            row.Gravity = GravityFlags.CenterVertical;
            row.Background = Ui.Pressable(new Android.Graphics.Drawables.ColorDrawable(i == _box ? Ui.Hand : Color.Transparent));
            row.SetPadding(Ui.Dp(8), 0, Ui.Dp(8), 0);
            row.Click += (_, _) => { Dialogs.Close(_owner.Root); _box = box; Render(); };
            list.AddView(row, Ui.Size(Ui.Match, Ui.Dp(48)));
        }
        Dialogs.Show(_owner.Root, list, ("Cerrar", null));
    }

    private PKM? GetPokemon(int index) => Bank is null ? Save.GetBoxSlotAtIndex(index) : Bank.Get(index);

    private string GetBoxName(int box)
    {
        if (Bank is not null)
            return $"Banco {box + 1}";
        return GetBoxName(Save, box);
    }

    public static string GetBoxName(SaveFile sav, int box)
    {
        var name = sav is IBoxDetailNameRead named ? named.GetBoxName(box) : "";
        return string.IsNullOrWhiteSpace(name) || name == BoxDetailNameExtensions.GetDefaultBoxName(box) ? $"Caja {box + 1}" : name;
    }

    /// <summary>Primera casilla de la caja que se ve.</summary>
    public int BoxStart => _box * SlotsPerBox;

    public void GoTo(Slot slot)
    {
        if (slot.Party)
            return; // el equipo siempre está a la vista
        _box = Math.Clamp(slot.Index / SlotsPerBox, 0, BoxCount - 1);
        Render();
    }

    public void Reload(OpenSave? open)
    {
        Open = open;
        _box = Math.Min(_box, BoxCount - 1);
        Render();
    }

    private void Render()
    {
        _boxName.Text = GetBoxName(_box);
        _boxName.ContentDescription = $"{_boxName.Text}. Elegir otra caja";
        _grid.SetWallpaper(Bank is null ? Art.Wallpaper(Save, _box) : Art.BankWallpaper(_box));
        for (int i = 0; i < _boxSlots.Count; i++)
        {
            int index = _box * SlotsPerBox + i;
            _boxSlots[i].Bind(new Slot(false, index), GetPokemon(index), Bank?.IsLocked(index) ?? Save.IsBoxSlotOverwriteProtected(index));
        }
        for (int i = 0; i < _partySlots.Count; i++)
            _partySlots[i].Bind(new Slot(true, i), i < Save.PartyCount ? Save.GetPartySlotAtIndex(i) : Save.BlankPKM, false);
        _owner.OnRendered();
    }
}
