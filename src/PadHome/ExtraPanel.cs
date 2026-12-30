using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Невелике вікно під значком розширення. Вміст дає розширення й може міняти його будь-коли, тому вибране пам'ятаємо за назвою, а не за номером.</summary>
/// <param name="anchor">Де зараз значок.</param>
internal sealed class ExtraPanel(Func<IExtra, Rect> anchor)
{
    private const double Width = 480, Pad = 14, HeadHeight = 50, LineHeight = 50, PersonHeight = 46, ButtonHeight = 76, Gap = 21;
    private double _w, _h, _k, _shown, _scroll;
    private IExtra? _extra;
    private string? _chosen;
    private int _at;               // де було вибране, якщо воно зникло
    private bool _fresh;           // користувач ще нічого не вибирав
    private string? _key;
    private double? _read;         // докуди догортали текст; null: кінець, і нове видно одразу
    private bool _jump;            // стати на місце без руху

    public bool IsOpen { get; private set; }
    public object? Hovered { get; set; }
    public object Selection => (IsOpen, _chosen);

    public void Resize(double w, double h, double k) => (_w, _h, _k) = (w, h, k);

    public void Open(IExtra extra)
    {
        (_extra, IsOpen, _scroll, _chosen, _at, _fresh, _key, _read) = (extra, true, 0, null, 0, true, null, null);
        extra.Watched(true);
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Hovered = null;
        _extra!.Watched(false);
    }

    // ---------- вибір ----------

    /// <summary>Заголовок, що веде вище. У тексті ↑ ↓ гортають, тож туди веде лише ○ або миша.</summary>
    private const string UpId = "^up";
    private static List<string> Column(ExtraView v) => [.. v.Up is not null && !v.Reading ? new[] { UpId } : [], .. v.Lines.Where(l => l.CanSelect).Select(l => l.Id)];
    private static List<string> Targets(ExtraView v) => [.. Column(v), .. v.Buttons.Select(b => b.Id)];

    private string? Chosen(ExtraView v)
    {
        var all = Targets(v);
        if (_key != v.Key) (_key, _fresh, _read, _jump) = (v.Key, true, null, true);   // інший екран того самого вікна
        if (all.Count == 0) return _chosen = null;
        // Доки нічого не натиснули, тримаємось того, що радить розширення: вміст ще може довантажитися.
        if (_fresh) _chosen = v.Start is { } start && all.Contains(start) ? start : all.Find(t => t != UpId) ?? all[0];
        else if (_chosen is null || !all.Contains(_chosen)) _chosen = all[Math.Clamp(_at, 0, all.Count - 1)];
        _at = all.IndexOf(_chosen!);
        return _chosen;
    }

    public (string, string)[] Hints
    {
        get
        {
            if (_extra?.View is not { } v) return [];
            var id = Chosen(v);
            var line = v.Lines.FirstOrDefault(l => l.CanSelect && l.Id == id);
            var hints = new List<(string, string)>();
            if (line?.Slide is not null) hints.Add(("◂ ▸", T("Гучність", "Volume")));
            if ((id == UpId ? v.Up?.Verb : line?.Press is not null ? line.Verb : v.Buttons.FirstOrDefault(b => b.Id == id)?.Verb) is { Length: > 0 } verb) hints.Add(("✕", verb));
            if (v.Reading && !Input.Pointing) hints.Add((Input.Pad ? "▴ ▾" : "↑ ↓", T("Гортати", "Scroll")));
            if (v.Quick is { } quick) hints.Add(("□", quick.Name));
            if (v.Other is { } other) hints.Add(("△", other.Name));
            if (v.Turn is not null) hints.Add(("L1 R1", v.TurnName));
            hints.Add(("○", v.Back is null ? T("Закрити", "Close") : T("Назад", "Back")));
            return [.. hints];
        }
    }

    public void Do(PadEvent e)
    {
        var v = _extra!.View;
        var id = Chosen(v);
        var column = Column(v);
        int row = id is null ? -1 : column.IndexOf(id), button = row >= 0 ? -1 : v.Buttons.ToList().FindIndex(b => b.Id == id);
        var line = row >= 0 ? v.Lines.FirstOrDefault(l => l.CanSelect && l.Id == id) : null;
        void Choose(string to) => (_chosen, _fresh) = (to, false);
        switch (e)
        {
            case PadEvent.Back: if (v.Back is { } back) back(); else Close(); break;
            case PadEvent.More: v.Other?.Run(); break;
            case PadEvent.Up or PadEvent.Down when v.Reading: Scroll(e == PadEvent.Up ? -140 * _k : 140 * _k); break;
            case PadEvent.PageLeft: v.Turn?.Invoke(-1); break;
            case PadEvent.PageRight: v.Turn?.Invoke(1); break;
            case PadEvent.Close: v.Quick?.Run(); break;
            case PadEvent.Up when button >= 0: if (column.Count > 0) Choose(column[^1]); break;
            case PadEvent.Up when row > 0: Choose(column[row - 1]); break;
            case PadEvent.Down when row >= 0: if (row + 1 < column.Count) Choose(column[row + 1]); else if (v.Buttons.Count > 0) Choose(v.Buttons[0].Id); break;
            case PadEvent.Left when button > 0: Choose(v.Buttons[button - 1].Id); break;
            case PadEvent.Right when button >= 0 && button + 1 < v.Buttons.Count: Choose(v.Buttons[button + 1].Id); break;
            case PadEvent.Left or PadEvent.Right when line is not null: line.Slide?.Invoke(e == PadEvent.Left ? -1 : 1); break;
            case PadEvent.Accept: if (id == UpId) v.Up!.Value.Run(); else if (line is not null) line.Press?.Invoke(); else if (button >= 0) v.Buttons[button].Press(); break;
        }
    }

    // ---------- розташування ----------

    private const double BodyLeft = 60, BodySize = 17;
    private const double RuleHeight = 17;
    private double HeightOf(ExtraLine l) => (l.Rule ? RuleHeight : 0) + RowHeight(l);
    private double RowHeight(ExtraLine l) => l.Body is not null ? 24 + Body(l).Height / _k + 22 : l.Person ? PersonHeight : LineHeight;

    /// <summary>Розкладка тексту дорога, а потрібна щокадру.</summary>
    private readonly Dictionary<string, (string Text, double K, Brush Ink, FormattedText Laid)> _bodies = [];
    private FormattedText Body(ExtraLine l)
    {
        if (_bodies.TryGetValue(l.Id, out var known) && known.Text == l.Body && known.K == _k && known.Ink == Fore) return known.Laid;
        if (_bodies.Count > 300) _bodies.Clear();
        var laid = Layout(l.Body!, BodySize * _k, Fore, BodyFont, (Width - 2 * Pad - BodyLeft - 14) * _k, 30);
        _bodies[l.Id] = (l.Body!, _k, Fore, laid);
        return laid;
    }
    private static readonly Typeface BodyFont = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private Rect Panel(ExtraView v)
    {
        var icon = anchor(_extra!);
        bool side = Themes.Current.SideMenu;
        double x = side ? icon.Right + 24 * _k : icon.X - 12 * _k, y = side ? icon.Y : 96 * _k;
        double wanted = (2 * Pad + HeadHeight + Gap + v.Lines.Sum(HeightOf) + (v.Buttons.Count > 0 ? Gap + ButtonHeight : 0)) * _k, most = _h - 150 * _k;
        double height = Math.Min(wanted, most);
        return new(Math.Min(x, _w - (Width + 20) * _k), Math.Min(y, _h - 54 * _k - height), Width * _k, height);
    }

    private Rect ListBox(ExtraView v, Rect p)
    {
        double top = p.Y + (Pad + HeadHeight + Gap / 2 + 5) * _k, bottom = p.Bottom - (Pad + (v.Buttons.Count > 0 ? ButtonHeight + Gap / 2 + 5 : 0)) * _k;
        return new(p.X + Pad * _k, top, p.Width - 2 * Pad * _k, Math.Max(bottom - top, 0));
    }

    private IEnumerable<(ExtraLine Line, Rect Box)> Lines(ExtraView v, Rect list)
    {
        double y = list.Y - _scroll;
        foreach (var l in v.Lines) { if (l.Rule) y += RuleHeight * _k; yield return (l, new(list.X, y, list.Width, RowHeight(l) * _k)); y += RowHeight(l) * _k; }
    }

    private Rect ButtonBox(ExtraView v, Rect p, int i)
    {
        double gap = 10 * _k, inner = p.Width - 2 * Pad * _k, w = (inner - gap * (v.Buttons.Count - 1)) / v.Buttons.Count;
        return new(p.X + Pad * _k + i * (w + gap), p.Bottom - (Pad + ButtonHeight) * _k, w, ButtonHeight * _k);
    }

    // ---------- миша ----------

    public Hover? Under(Point at)
    {
        var v = _extra!.View; var p = Panel(v); var list = ListBox(v, p);
        for (int i = 0; i < v.Buttons.Count; i++) if (ButtonBox(v, p, i).Contains(at)) return new(v.Buttons[i].Id, ButtonBox(v, p, i), 14 * _k);
        if (v.Up is not null && HeadBox(v, p).Contains(at)) return new(UpId, HeadBox(v, p), 12 * _k);
        if (list.Contains(at)) foreach (var (l, box) in Lines(v, list)) if (l.CanSelect && box.Contains(at)) return new(l.Id, box, 12 * _k);
        if (v.Turn is not null) foreach (int by in new[] { -1, 1 }) if (Arrow(p, by).Contains(at)) return new(("turn", by), Arrow(p, by), 17 * _k);
        return null;
    }

    private Rect HeadBox(ExtraView v, Rect p) => new(p.X + Pad * _k, p.Y + Pad * _k, p.Width - (2 * Pad + (v.Turn is null ? 0 : 90)) * _k, HeadHeight * _k);
    private Rect Arrow(Rect p, int by) => new(p.Right - (Pad + (by < 0 ? 78 : 40)) * _k, p.Y + (Pad + 8) * _k, 34 * _k, 34 * _k);

    /// <summary>Клік повз вікно лише закриває його.</summary>
    public void Click(Point at)
    {
        var v = _extra!.View; var p = Panel(v);
        if (!p.Contains(at)) { Close(); return; }
        if (Under(at)?.Id is ("turn", int by)) { v.Turn?.Invoke(by); return; }
        if (Under(at)?.Id is not string id) return;
        if (id == UpId) { v.Up!.Value.Run(); return; }
        (_chosen, _fresh) = (id, false);
        if (v.Buttons.FirstOrDefault(b => b.Id == id) is { } button) { button.Press(); return; }
        var (line, box) = Lines(v, ListBox(v, p)).First(l => l.Line.Id == id);
        // Повзунок гучності: ліва його половина тихіше, права гучніше.
        if (line.Slide is { } slide && at.X >= Bar(box).X - 10 * _k) slide(at.X < Bar(box).X + Bar(box).Width * (line.Level ?? 0) / 200 ? -1 : 1);
        else line.Press?.Invoke();
    }

    public void Wheel(double by) { if (_extra?.View.Reading == true) Scroll(by); else _wheel = Math.Max((_wheel ?? _scroll) + by, 0); }

    private double End(ExtraView v) => Math.Max(v.Lines.Sum(HeightOf) * _k - ListBox(v, Panel(v)).Height, 0);
    private void Scroll(double by)
    {
        double end = End(_extra!.View), to = Math.Clamp((_read ?? end) + by, 0, end);
        _read = to >= end - 1 ? null : to;
    }
    private double? _wheel;
    public void Unwheel() => _wheel = null;

    // ---------- рух і малювання ----------

    public bool Step(double dt)
    {
        bool moving = Ease.To(ref _shown, IsOpen ? 1 : 0, dt, 18);
        if (_extra is null || (!IsOpen && !moving)) return moving;
        var v = _extra.View; var list = ListBox(v, Panel(v));
        double end = Math.Max(v.Lines.Sum(HeightOf) * _k - list.Height, 0), target = _wheel ?? 0;
        var id = Chosen(v);
        if (v.Reading) target = _read ?? end;
        else if (_wheel is null)
        {
            var box = Lines(v, list).FirstOrDefault(l => l.Line.CanSelect && l.Line.Id == id).Box;
            // Кнопки завжди на виду, тож із них список не гортаємо.
            target = box.Height > 0 ? box.Y + _scroll - list.Y - (list.Height - box.Height) / 2 : _scroll;
        }
        if (_jump) (_scroll, _jump) = (Math.Clamp(target, 0, end), false);
        return moving | Ease.To(ref _scroll, Math.Clamp(target, 0, end), dt, 14, 0.3);
    }

    private static readonly Brush Veil = Frozen(new SolidColorBrush(Color.FromArgb(0x66, 5, 8, 11))), Green = Solid(0x4E, 0xC0, 0x7A), Ring = Solid(0x3B, 0xA5, 0x5D), Red = Solid(0xFF, 0x6B, 0x7D), RedFill = Solid(0xA1, 0x2D, 0x3C);

    /// <param name="icon">Малює значок і позначку ще раз, уже над затемненням.</param>
    public void Draw(DrawingContext dc, Action icon)
    {
        if (_shown < 0.01 || _extra is null) return;
        var v = _extra.View; var p = Panel(v); var list = ListBox(v, p);
        var id = Input.Mouse ? Hovered as string : Chosen(v);
        dc.PushOpacity(_shown);
        dc.DrawRectangle(Veil, null, new Rect(0, 0, _w, _h));
        icon();
        dc.PushTransform(new TranslateTransform(0, (_shown - 1) * 16 * _k));
        dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1.5 * _k), p, 20 * _k, 20 * _k);
        DrawHead(dc, v, p, id == UpId);
        dc.PushClip(new RectangleGeometry(new Rect(list.X - 3 * _k, list.Y - 3 * _k, list.Width + 6 * _k, list.Height + 6 * _k)));
        foreach (var (l, box) in Lines(v, list)) 
        {
            if (box.Bottom <= list.Y || box.Y - RuleHeight * _k >= list.Bottom) continue;
            if (l.Rule) Rule(dc, p, box.Y - RuleHeight / 2 * _k);
            DrawLine(dc, l, box, l.CanSelect && l.Id == id);
        }
        dc.Pop();
        if (v.Buttons.Count > 0) Rule(dc, p, ButtonBox(v, p, 0).Y - Gap / 2 * _k);
        for (int i = 0; i < v.Buttons.Count; i++) DrawButton(dc, v.Buttons[i], ButtonBox(v, p, i), v.Buttons[i].Id == id);
        dc.Pop(); dc.Pop();
    }

    private void Rule(DrawingContext dc, Rect p, double y) => dc.DrawRectangle(Focus, null, new Rect(p.X + Pad * _k, y, p.Width - 2 * Pad * _k, _k));

    private void Square(DrawingContext dc, string title, string initials, double x, double middle)
    {
        dc.DrawRoundedRectangle(Tiles[Math.Abs(StableHash(title)) % Tiles.Length], null, new Rect(x, middle - 18 * _k, 36 * _k, 36 * _k), 11 * _k, 11 * _k);
        var letters = Layout(initials, 14 * _k, White, Font, 0, 1);
        dc.DrawText(letters, new Point(x + 18 * _k - letters.Width / 2, middle - letters.Height / 2));
    }

    private void DrawHead(DrawingContext dc, ExtraView v, Rect p, bool on)
    {
        double x = p.X + (Pad + 14) * _k, y = p.Y + Pad * _k, right = p.Right - (Pad + 14) * _k;
        if (v.Up is not null)
        {
            if (on) dc.DrawRoundedRectangle(Focus, Input.Mouse ? null : new Pen(Line, 2.5 * _k), HeadBox(v, p), 12 * _k, 12 * _k);
            Write(dc, "\uE72B", x + 9 * _k, y + 16 * _k, 18 * _k, Fore, Glyphs, center: true);
            x += 34 * _k;
        }
        if (v.Initials is { Length: > 0 } initials) { Square(dc, v.Title, initials, x, y + 25 * _k); x += 50 * _k; }
        if (v.Turn is not null)
        {
            if (Input.Mouse) foreach (int by in new[] { -1, 1 })
                {
                    var b = Arrow(p, by);
                    if (Hovered is ("turn", int over) && over == by) dc.DrawRoundedRectangle(Focus, null, b, 17 * _k, 17 * _k);
                    Write(dc, by < 0 ? "\uE76B" : "\uE76C", b.X + b.Width / 2, b.Y + 10 * _k, 14 * _k, Fore, Glyphs, center: true);
                }
            else Write(dc, Input.Label("L1 R1"), right, y + 15 * _k, 15 * _k, Dim, Font, right: true);
            right -= 90 * _k;
        }
        var title = Layout(v.Title, 19 * _k, Fore, Font, right - x, 1);
        dc.DrawText(title, new Point(x, y + (HeadHeight * _k - title.Height) / 2));
        Rule(dc, p, y + (HeadHeight + Gap / 2) * _k - 5 * _k);
    }

    private Rect Bar(Rect row) => new(row.Right - 190 * _k, row.Y + row.Height / 2 - 3.5 * _k, 120 * _k, 7 * _k);

    private void DrawMessage(DrawingContext dc, ExtraLine l, Rect box)
    {
        double x = box.X + 14 * _k, y = box.Y + 6 * _k;
        Face(dc, l, new Point(x + 16 * _k, y + 18 * _k), 16);
        x = box.X + BodyLeft * _k;
        var name = Layout(l.Text, 17 * _k, Fore, Font, box.Width - (BodyLeft + 120) * _k, 1);
        dc.DrawText(name, new Point(x, y));
        Write(dc, l.Note, x + name.Width + 10 * _k, y + 3 * _k, 14 * _k, Dim, Font);
        dc.DrawText(Body(l), new Point(x, y + 24 * _k));
    }

    private void Face(DrawingContext dc, ExtraLine l, Point center, double radius)
    {
        dc.DrawEllipse(Tiles[Math.Abs(StableHash(l.Tint ?? l.Id)) % Tiles.Length], null, center, radius * _k, radius * _k);
        var letter = Layout(System.Globalization.StringInfo.GetNextTextElement(l.Text).ToUpper(Culture), 13 * _k, White, Font, 0, 1);
        dc.DrawText(letter, new Point(center.X - letter.Width / 2, center.Y - letter.Height / 2));
    }

    private void DrawLine(DrawingContext dc, ExtraLine l, Rect box, bool on)
    {
        if (l.Body is not null) { DrawMessage(dc, l, box); return; }
        double indent = l.Person ? 32 * _k : 0, x = box.X + indent + 14 * _k, right = box.Right - 14 * _k, middle = box.Y + box.Height / 2;
        if (on) dc.DrawRoundedRectangle(Focus, Input.Mouse ? null : new Pen(Line, 2.5 * _k), new Rect(box.X + indent, box.Y + _k, box.Width - indent, box.Height - 2 * _k), 12 * _k, 12 * _k);
        if (l.Person)
        {
            var center = new Point(x + 16 * _k, middle);
            if (l.Talking) dc.DrawEllipse(null, new Pen(Ring, 3 * _k), center, 18.5 * _k, 18.5 * _k);
            Face(dc, l, center, 15);
            x += 46 * _k;
        }
        else if (l.Initials is { Length: > 0 } initials) { Square(dc, l.Text, initials, x, middle); x += 50 * _k; }
        else if (l.Face) { Face(dc, l, new Point(x + 16 * _k, middle), 16); x += 46 * _k; }
        else if (l.Glyph is { } glyph) { Icon(dc, glyph, x + 10 * _k, middle - 10 * _k, 20 * _k, l.Here ? Green : Fore); x += 34 * _k; }

        if (l.Into) { Write(dc, "\uE76C", right - 7 * _k, middle - 7 * _k, 13 * _k, Dim, Glyphs, center: true); right -= 26 * _k; }
        if (l.Voices > 0)
        {
            var count = Layout(l.Voices.ToString(), 15 * _k, Dim, Font, 0, 1);
            dc.DrawText(count, new Point(right - count.Width, middle - count.Height / 2));
            right -= count.Width + 18 * _k;
            Icon(dc, "\uE767", right, middle - 8 * _k, 16 * _k, Green);
            right -= 18 * _k;
        }
        if (l.Near is { } near) { var t = Layout(near, 15 * _k, Green, Font, 0, 1); dc.DrawText(t, new Point(right - t.Width, middle - t.Height / 2)); right -= t.Width + 12 * _k; }
        if (l.Unread > 0)
        {
            var count = Layout(l.Unread.ToString(), 14 * _k, White, Font, 0, 1);
            double w = Math.Max(count.Width + 14 * _k, 24 * _k);
            dc.DrawRoundedRectangle(RedFill, null, new Rect(right - w, middle - 12 * _k, w, 24 * _k), 12 * _k, 12 * _k);
            dc.DrawText(count, new Point(right - w / 2 - count.Width / 2, middle - count.Height / 2));
            right -= w + 10 * _k;
        }
        if (l.Mark is { } mark) { Icon(dc, mark, right - 9 * _k, middle - 9 * _k, 18 * _k, Red); right -= 30 * _k; }
        if (l.Level is { } level && (on || level != 100))
        {
            Write(dc, $"{level} %", right, middle - 10 * _k, 15 * _k, Dim, Font, right: true);
            right -= 58 * _k;
            if (on)
            {
                var bar = Bar(new Rect(box.X, box.Y, box.Width - (l.Mark is null ? 0 : 30 * _k), box.Height));
                dc.DrawRoundedRectangle(PanelFill, null, bar, 3.5 * _k, 3.5 * _k);
                dc.DrawRoundedRectangle(Accent, null, new Rect(bar.X, bar.Y, bar.Width * level / 200, bar.Height), 3.5 * _k, 3.5 * _k);
                right = bar.X - 12 * _k;
            }
        }
        else if (l.Note.Length > 0) { var note = Layout(l.Note, 15 * _k, Dim, Font, 170 * _k, 1); dc.DrawText(note, new Point(right - note.Width, middle - note.Height / 2)); right -= note.Width + 14 * _k; }
        var name = Layout(l.Text, (l.Person ? 18 : 19) * _k, l.Here ? Green : Fore, Font, Math.Max(right - x, 1), 1);
        dc.DrawText(name, new Point(x, middle - name.Height / 2));
    }

    private void DrawButton(DrawingContext dc, ExtraButton b, Rect box, bool on)
    {
        dc.DrawRoundedRectangle(b.Alarm ? RedFill : Focus, null, box, 14 * _k, 14 * _k);
        if (on && !Input.Mouse) dc.DrawRoundedRectangle(null, new Pen(Line, 3 * _k), Rect.Inflate(box, 3 * _k, 3 * _k), 16 * _k, 16 * _k);
        var ink = b.Alarm ? White : Fore;
        if (on && Input.Mouse) { dc.PushOpacity(0.12); dc.DrawRoundedRectangle(ink, null, box, 14 * _k, 14 * _k); dc.Pop(); }
        Icon(dc, b.Glyph, box.X + box.Width / 2, box.Y + 13 * _k, 25 * _k, ink);
        var name = Layout(b.Name, 15 * _k, ink, Font, box.Width - 12 * _k, 1);
        dc.DrawText(name, new Point(box.X + (box.Width - name.Width) / 2, box.Y + 46 * _k));
    }

    /// <summary>Позначка праворуч від значка розширення.</summary>
    /// <returns>Її ширина.</returns>
    public static double DrawBadge(DrawingContext? dc, ExtraBadge badge, double x, double middle, double k)
    {
        var text = Layout(badge.Text, 15 * k, Fore, Font, 0, 1);
        double width = text.Width + 44 * k;
        if (dc is null) return width;
        dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1.5 * k), new Rect(x, middle - 14 * k, width, 28 * k), 14 * k, 14 * k);
        Icon(dc, badge.Glyph, x + 18 * k, middle - 7.5 * k, 15 * k, badge.Alarm ? Red : Fore);
        dc.DrawText(text, new Point(x + 32 * k, middle - text.Height / 2));
        return width;
    }
}
