using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Питання PadHome поверх екрана: встановити чи видалити гру. Поки воно відкрите, кнопки йдуть лише йому.</summary>
internal sealed class ConfirmPage(double width, double height, double k, Action<Game, bool> yes) : Page(width, height, k)
{
    private Game? _game;
    private bool _open, _remove;
    private Offer? _offer;     // null: розмір ще не відомий
    private int _button;
    private double _shown;
    private readonly Glide _outline = new();

    public bool IsOpen => _open;
    public bool Waits(Game game) => _open && !_remove && _offer is null && _game?.Id == game.Id;

    public void Open(Game game, bool remove)
    {
        // Для видалення спершу вибрано «Скасувати»: випадкове натискання нічого не зітре.
        (_game, _remove, _offer, _open, _button) = (game, remove, null, true, remove ? 1 : 0);
    }
    public void Set(Offer offer) => (_offer, _button) = (offer, 0);
    public void Close() => _open = false;

    private bool Full => _offer is { } o && o.Free < o.Needed;
    private (string Text, bool Main, bool Yes)[] Buttons =>
        _remove ? [(T("Видалити", "Uninstall"), false, true), (T("Скасувати", "Cancel"), false, false)]
        : _offer is null ? [(T("Скасувати", "Cancel"), false, false)]
        : Full ? [(T("Зрозуміло", "OK"), true, false)]
        : [(T("Встановити", "Install"), true, true), (T("Скасувати", "Cancel"), false, false)];

    public override object Selection => (_open, _button);
    public override (string, string)[] Hints => [("✕", Buttons[_button].Text), ("○", T("Назад", "Back"))];

    public override Leave Do(PadEvent e)
    {
        switch (e)
        {
            case PadEvent.Left: _button = Math.Max(_button - 1, 0); break;
            case PadEvent.Right: _button = Math.Min(_button + 1, Buttons.Length - 1); break;
            case PadEvent.Accept: Press(_button); break;
            case PadEvent.Back: Close(); break;
        }
        return Leave.Stay;
    }

    private void Press(int i)
    {
        bool agreed = Buttons[i].Yes;
        Close();
        if (agreed) yes(_game!, _remove);
    }

    public override Hover? Under(Point p)
    {
        for (int i = 0; i < Buttons.Length; i++) if (ButtonBox(i).Contains(p)) return new(("confirm", i), ButtonBox(i), 35 * K);
        return null;
    }

    public override Leave Click(Point p)
    {
        for (int i = 0; i < Buttons.Length; i++) if (ButtonBox(i).Contains(p)) { Press(i); return Leave.Stay; }
        if (!Card.Contains(p)) Close();
        return Leave.Stay;
    }

    private double Top => _remove ? 250 : 230;
    private Rect Card => Place(330, Top, 940, _remove ? 360 : 400);
    private Rect ButtonBox(int i) => Place(620 + (i == 0 ? 0 : _remove ? 264 : 314), Top + (_remove ? 250 : 300), _remove || (i == 0 && _offer is null) || i == 1 ? 240 : 290, 70);

    protected override (double At, double End) Scrolled => (0, 0);
    public override bool Step(double dt) => Ease.To(ref _shown, _open ? 1 : 0, dt, 18) | _outline.Step(_open ? ButtonBox(_button) : default, _open && Focused, dt);

    public override void Draw(DrawingContext dc)
    {
        if (_shown < 0.01 || _game is not { } game) return;
        dc.PushOpacity(_shown);
        dc.DrawRectangle(Veil, null, new Rect(0, 0, W, H));
        var card = Card;
        dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1.5 * K), card, Round(20), Round(20));
        Cover(dc, game, new Rect(card.X + 34 * K, card.Y + 34 * K, 219 * K, 292 * K), Round(12), plain: true);
        double x = card.X + 290 * K;
        Write(dc, _remove ? T("Видалити гру?", "Uninstall the game?") : Full ? T("Не вистачає місця", "Not enough space") : T("Встановити гру?", "Install the game?"), x, card.Y + 32 * K, 38 * K, Fore, Font);
        Write(dc, $"{game.Name} · {game.Store}", x, card.Y + 92 * K, 19 * K, Dim, Font, max: 610 * K);
        if (_remove)
        {
            string room = game.Size > 0 ? $"{T("Звільниться", "This frees")} {InstallState.Size(game.Size)}. " : "";
            var text = Layout(room + T("Гра лишиться у вашій бібліотеці, але щоб пограти знову, її доведеться завантажити ще раз.", "The game stays in your library, but to play again you will have to download it once more."), 19 * K, Dim, Font, 610 * K, 4);
            dc.DrawText(text, new Point(x, card.Y + 128 * K));
        }
        else
        {
            string wait = T("Дізнаюся…", "Checking…");
            Line2(dc, card.Y + 150 * K, T("Потрібно місця", "Space needed"), _offer is { } o ? InstallState.Size(o.Needed) : wait, Fore);
            Line2(dc, card.Y + 214 * K, Full ? T("Вільно", "Free") : T("Встановиться на", "Installs to"),
                _offer is not { } p ? wait : Full ? $"{p.Where} · {InstallState.Size(p.Free)}" : $"{p.Where} · {T("вільно", "free")} {InstallState.Size(p.Free)}", Full ? Heart : Fore);
        }
        for (int i = 0; i < Buttons.Length; i++)
        {
            var (label, main, _) = Buttons[i];
            var b = ButtonBox(i);
            dc.DrawRoundedRectangle(main ? ButtonFill : Focus, null, b, 35 * K, 35 * K);
            if (Hovered is ("confirm", int over) && over == i) { dc.PushOpacity(0.12); dc.DrawRoundedRectangle(Fore, null, b, 35 * K, 35 * K); dc.Pop(); }
            var text = Layout(label, 26 * K, main ? ButtonInk : Fore, Font, 0, 1);
            dc.DrawText(text, new Point(b.X + (b.Width - text.Width) / 2, b.Y + (b.Height - text.Height) / 2));
        }
        if (_open) Outline(dc, _outline, 35 * K);
        dc.Pop();
    }

    private void Line2(DrawingContext dc, double y, string name, string value, Brush brush)
    {
        var b = new Rect(Card.X + 290 * K, y, 616 * K, 56 * K);
        dc.DrawRoundedRectangle(PanelGlass, new Pen(Focus, 1 * K), b, Round(12), Round(12));
        Write(dc, name, b.X + 18 * K, b.Y + 14 * K, 19 * K, Dim, Font);
        Write(dc, value, b.Right - 18 * K, b.Y + 14 * K, 19 * K, brush, Font, right: true);
    }

    private static readonly Brush Veil = Frozen(new SolidColorBrush(Color.FromArgb(0xB8, 5, 8, 11)));
}
