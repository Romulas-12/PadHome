using PadHome;

int failed = 0, total = 0;
void Check(string name, bool ok) { total++; if (!ok) { failed++; Console.WriteLine($"FAIL {name}"); } }
static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);
static string Run(PadInterpreter p, params (PadButtons Buttons, int Ms)[] steps) => string.Join(",", steps.SelectMany(s => p.Update(s.Buttons, Ms(s.Ms)).ToArray()));

// Звіти: Bluetooth скорочений, Bluetooth повний, USB
static byte[] Report(byte id, int length, int stick, int face, int ps, byte faceValue, byte psValue, byte y = 128)
{
    var r = new byte[length]; r[0] = id; r[stick] = 128; r[stick + 1] = y; r[face] = faceValue; r[ps] = psValue; return r;
}
foreach (var (name, bt, make) in new (string, bool, Func<byte, byte, byte, byte[]>)[]
{
    ("bt-short", true, (f, p, y) => Report(0x01, 78, 1, 5, 7, f, p, y)),
    ("bt-full", true, (f, p, y) => Report(0x31, 78, 2, 9, 11, f, p, y)),
    ("usb", false, (f, p, y) => Report(0x01, 64, 1, 8, 10, f, p, y))
})
{
    PadButtons Parse(byte f, byte p, byte y = 128) => DualSenseReport.TryParse(make(f, p, y), bt, out var b) ? b : (PadButtons)(-1);
    Check($"{name} idle", Parse(8, 0) == PadButtons.None);
    Check($"{name} ps", Parse(8, 1) == PadButtons.Ps);
    Check($"{name} touchpad is not ps", Parse(8, 2) == PadButtons.None);
    Check($"{name} cross", Parse(0x28, 0) == PadButtons.Cross);
    Check($"{name} circle", Parse(0x48, 0) == PadButtons.Circle);
    Check($"{name} square", Parse(0x18, 0) == PadButtons.Square);
    Check($"{name} left", Parse(6, 0) == PadButtons.Left);
    Check($"{name} right", Parse(2, 0) == PadButtons.Right);
    Check($"{name} up", Parse(0, 0) == PadButtons.Up);
    Check($"{name} down", Parse(4, 0) == PadButtons.Down);
    Check($"{name} triangle", Parse(0x88, 0) == PadButtons.Triangle);
    var extra = make(8, 0, 128); extra[name == "usb" ? 9 : name == "bt-full" ? 10 : 6] = 0x33;
    Check($"{name} shoulders", DualSenseReport.TryParse(extra, bt, out var s) && s == (PadButtons.L1 | PadButtons.R1 | PadButtons.Create | PadButtons.Options));
    var side = make(8, 0, 128); side[name == "bt-full" ? 2 : 1] = 0;
    Check($"{name} stick left", DualSenseReport.TryParse(side, bt, out var l) && l == PadButtons.Left);
    Check($"{name} stick up", Parse(8, 0, 0) == PadButtons.Up);
    Check($"{name} stick down", Parse(8, 0, 255) == PadButtons.Down);
}
Check("unknown report", !DualSenseReport.TryParse([0x05, 0, 0], true, out _));
Check("short report", !DualSenseReport.TryParse([0x31, 0, 0], true, out _));
Check("empty report", !DualSenseReport.TryParse([], true, out _));

PadInterpreter New() => new(Ms(800), Ms(250));
const PadButtons Ps = PadButtons.Ps, None = PadButtons.None;
// Натискання, виміряні на справжньому геймпаді
foreach (int ms in new[] { 125, 163, 246, 256, 373, 499, 619 })
    Check($"short {ms}", Run(New(), (Ps, 0), (None, ms), (None, ms + 100), (None, ms + 251), (None, ms + 400)) == "PsShort");
Check("short waits for a possible second press", Run(New(), (Ps, 0), (None, 100), (None, 300)) == "");
Check("double", Run(New(), (Ps, 0), (None, 100), (Ps, 250), (None, 350), (None, 900)) == "PsDouble");
Check("double with a long second press gives one event", Run(New(), (Ps, 0), (None, 100), (Ps, 250), (Ps, 1500), (None, 1600), (None, 2000)) == "PsDouble");
Check("two slow presses are two shorts", Run(New(), (Ps, 0), (None, 100), (None, 351), (Ps, 500), (None, 600), (None, 851)) == "PsShort,PsShort");
Check("slow second press without reports in between", Run(New(), (Ps, 0), (None, 100), (Ps, 500), (None, 600), (None, 900)) == "PsShort,PsShort");
Check("long fires while held, once", Run(New(), (Ps, 0), (Ps, 500), (Ps, 801), (Ps, 1200), (None, 1500), (None, 2000)) == "PsLong");
Check("long without reports in between", Run(New(), (Ps, 0), (None, 1071), (None, 2000)) == "PsLong");
Check("held button fires once", Run(New(), (PadButtons.Down, 0), (PadButtons.Down, 50), (None, 60), (PadButtons.Down, 70)) == "Down,Down");
Check("square closes, sides change volume", Run(New(), (PadButtons.Square, 0), (PadButtons.Left, 10), (PadButtons.Right, 20)) == "Close,Left,Right");
var reset = New();
reset.Update(Ps, Ms(0)).ToArray(); reset.Reset();
Check("disconnect while held is not a press", Run(reset, (None, 5000), (None, 6000)) == "");

Check("menu direction repeats while held", Run(New(), (PadButtons.Down, 0), (PadButtons.Down, 440), (PadButtons.Down, 451), (PadButtons.Down, 500), (PadButtons.Down, 572), (None, 600)) == "Down,Down,Down");
Check("menu accept does not repeat", Run(New(), (PadButtons.Cross, 0), (PadButtons.Cross, 900), (None, 1000)) == "Accept");

var grid = new TileGrid([3, 9], 4);   // закріплені: 1 ряд; усі: 3 ряди по 4, 4, 1
Check("tiles fill rows left to right", grid.Place(0) == (0, 0, 0) && grid.Place(2) == (0, 2, 0) && grid.Place(3) == (1, 0, 1) && grid.Place(11) == (1, 0, 3));
Check("right stops at the end of a row", grid.Go(2, Move.Right) == 2 && grid.Go(6, Move.Right) == 6 && grid.Go(3, Move.Right) == 4);
Check("down crosses into the next group", grid.Go(1, Move.Down) == 4 && grid.Go(4, Move.Up) == 1);
Check("short row takes its last tile", grid.Go(6, Move.Up) == 2 && grid.Go(10, Move.Down) == 11);
Check("edges stay put", grid.Go(0, Move.Left) == 0 && grid.Go(3, Move.Left) == 3 && grid.Go(11, Move.Down) == 11 && grid.Go(0, Move.Up) == 0);
Check("empty and missing groups", new TileGrid([0], 4).Go(0, Move.Down) == 0 && new TileGrid([0, 6], 4).Go(0, Move.Down) == 4);
Check("previous window skips the current one", WindowOrder.Previous([1, 2, 3], 1) == 2);
Check("from an unlisted window to the last one", WindowOrder.Previous([1, 2], 9) == 1);
Check("no other window", WindowOrder.Previous([1], 1) is null && WindowOrder.Previous<int>([], 1) is null);

var vdf = Vdf.Parse("// коментар\n\"AppState\"\n{\n \"appid\" \"42\"\n \"name\" \"A \\\"B\\\"™ {C}\"\n \"StateFlags\" \"4\"\n \"LastPlayed\" \"100\"\n \"x\" { \"path\" \"D:\\\\Games\" \"e\" \"}\" }\n}");
Check("vdf nested, escaped and brace values", vdf["AppState", "x", "path"].Value == @"D:\Games" && vdf["AppState", "x", "e"].Value == "}" && vdf["appstate", "none", "deep"].Value is null);
string Acf(string id, string flags) => $"\"AppState\" {{ \"appid\" \"{id}\" \"name\" \"Гра™ 2\" \"StateFlags\" \"{flags}\" \"LastPlayed\" \"100\" }}";
Check("steam game", SteamApp.Parse(Acf("42", "4")) == new SteamApp("42", "Гра 2", true, 100));
Check("steam game still downloading", SteamApp.Parse(Acf("42", "1026")) is { Ready: false });
Check("steam update pending is still ready", SteamApp.Parse(Acf("42", "6")) is { Ready: true });
Check("steam runtime and bad ids are skipped", SteamApp.Parse(Acf("228980", "4")) is null && SteamApp.Parse(Acf("4&x", "4")) is null && SteamApp.Parse("") is null);

static byte[] Bytes(int field, byte[] body) => [(byte)(field << 3 | 2), .. body.Length < 128 ? new[] { (byte)body.Length } : [(byte)(body.Length & 127 | 128), (byte)(body.Length >> 7)], .. body];
static byte[] Str(int field, string text) => Bytes(field, System.Text.Encoding.UTF8.GetBytes(text));
static byte[] Product(string uid, string path, bool installed, bool playable) => Bytes(1, [.. Str(1, uid), .. Str(2, uid), .. Bytes(3, [.. Str(1, path), 0x20, 0x02, .. Str(13, "_sub_")]),
    .. Bytes(4, Bytes(1, [0x08, (byte)(installed ? 1 : 0), 0x10, (byte)(playable ? 1 : 0), 0x19, 0, 0, 0, 0, 0, 0, 0, 0]))]);
byte[] db = [.. Product("wow", "C:/" + new string('g', 200), true, true), .. Product("s2", "D:/s2", true, false)];
var products = BattleNetDb.Parse(db);
Check("battle.net products", products.Count == 2 && products[0].Uid == "wow" && products[0].Path.Length == 203 && products[0].Subfolder == "_sub_" && products[0].Ready && !products[1].Ready);
Check("battle.net damaged file", BattleNetDb.Parse(db[..^9]).Count == 1 && BattleNetDb.Parse([0xFF, 0xFF]).Count == 0 && BattleNetDb.Parse([]).Count == 0);

var now = new DateTime(2026, 12, 23, 1, 0, 0);
Check("played today and yesterday", GameText.Played(now, TimeSpan.FromMinutes(43), now) == "Грали сьогодні, 43 хв" && GameText.Played(now.AddHours(-2), TimeSpan.FromHours(42.9), now) == "Грали вчора, 42 год");
Check("played long ago or never", GameText.Played(new DateTime(2026, 11, 5), default, now) == "Грали 5 листопада" && GameText.Played(null, default, now) == "Ще не грали");

Check("grid moves", GridMove.Go(0, Move.Right, 9, 7) == 1 && GridMove.Go(6, Move.Right, 9, 7) == 6 && GridMove.Go(1, Move.Down, 9, 7) == 8 && GridMove.Go(5, Move.Down, 9, 7) == 8 && GridMove.Go(8, Move.Up, 9, 7) == 1);
Check("grid edges", GridMove.Go(8, Move.Down, 9, 7) == 8 && GridMove.Go(8, Move.Right, 9, 7) == 8 && GridMove.Go(3, Move.Up, 9, 7) == 3 && GridMove.Go(0, Move.Down, 0, 7) == 0);
Check("grid left edge leads to the menu", GridMove.Go(7, Move.Left, 9, 7) is null && GridMove.Go(0, Move.Left, 0, 7) is null && GridMove.Go(8, Move.Left, 9, 7) == 7);


foreach (var (name, first) in new[] { ("usb", (byte)0x01), ("bluetooth", (byte)0x31) })
{
    var r = new byte[78]; r[0] = first; int at = first == 0x31 ? 2 : 1;
    r[at] = 128; r[at + 1] = 255; r[at + 2] = 1; r[at + 3] = 128;
    Check($"sticks {name}", PadSticks.Parse(r) == new PadSticks(1, -1, 0));
}
(double X, double Y, int Wheel) Drive(PadSticks s, bool active, int ms = 1000)
{
    var c = new StickCursor(1000); double x = 0, y = 0; int wheel = 0;
    c.Update(None, default, Ms(0), active);
    for (int t = 4; t <= ms; t += 4) { var step = c.Update(None, s, Ms(t), active); x += step.X; y += step.Y; wheel += step.Wheel; }
    return (x, y, wheel);
}
Check("cursor full speed", Drive(new(0, 1, 0), true) is { X: > 995 and < 1005, Y: 0 } && Drive(new(0, 0, -1), true) is { X: 0, Y: < -995 });
Check("cursor is precise near the centre", Drive(new(0, 0.3, 0), true) is { X: > 20 and < 80 } && Drive(new(0.1, 0.1, 0), true) == (0, 0, 0));
Check("cursor diagonal is not faster", Drive(new(0, 0.9, 0.9), true) is { X: > 690 and < 725 });
Check("stick down scrolls down", Drive(new(1, 0, 0), true) is { Wheel: < -1700 and > -1810 });
Check("cursor stays put in other windows", Drive(new(1, 1, 1), false) == (0, 0, 0));
string Clicks(params (PadButtons B, bool Active)[] steps) { var c = new StickCursor(1000); int t = 0; return string.Join(",", steps.Select(s => c.Update(s.B, default, Ms(t += 10), s.Active)).Select(s => s.Left switch { true => "down", false => "up", _ => s.Escape ? "esc" : s.Keyboard ? "keys" : "" }).Where(s => s != "")); }
Check("click and drag", Clicks((PadButtons.R2, true), (PadButtons.R2, true), (None, true), (PadButtons.Cross, true), (None, true)) == "down,up,down,up");
Check("button is released when the window changes", Clicks((PadButtons.R2, true), (PadButtons.R2, false), (PadButtons.R2, true), (None, true)) == "down,up");
Check("button held before is ignored", Clicks((PadButtons.Cross, false), (PadButtons.Cross, true), (None, true)) == "");
Check("escape and keyboard", Clicks((PadButtons.Circle, true), (None, true), (PadButtons.Triangle, true), (PadButtons.Triangle, false)) == "esc,keys");

Lang.Use("en");
Check("english text and dates", GameText.Played(now.AddHours(-2), TimeSpan.FromHours(42.9), now) == "Played yesterday, 42 h" && GameText.Played(new DateTime(2026, 11, 5), default, now) == "Played 5 November" && GameText.Played(null, default, now) == "Not played yet");
Lang.Use("uk");
Check("back to ukrainian", GameText.Played(now, TimeSpan.FromMinutes(3), now) == "Грали сьогодні, 3 хв");

static byte[] Charge(byte id, int at, byte value, int length = 78) { var r = new byte[length]; r[0] = id; if (at < length) r[at] = value; return r; }
Check("pad battery bluetooth", DualSenseBattery.Parse(Charge(0x31, 54, 0x07), true) == (75, false) && DualSenseBattery.Parse(Charge(0x31, 54, 0x1A), true) == (100, true));
Check("pad battery usb", DualSenseBattery.Parse(Charge(0x01, 53, 0x14, 64), false) == (45, true) && DualSenseBattery.Parse(Charge(0x01, 53, 0x29, 64), false) == (100, true));
Check("pad battery unknown", DualSenseBattery.Parse(Charge(0x01, 53, 0x05), true) is null && DualSenseBattery.Parse(Charge(0x31, 54, 0xF3), true) is null && DualSenseBattery.Parse(Charge(0x31, 54, 0, 20), true) is null && DualSenseBattery.Parse([], true) is null);
Check("rog mouse battery", RogMouseReport.Parse(Convert.FromHexString("03120700005B0214E20F000001000000")) == (91, false) && RogMouseReport.Parse(new byte[64]) is null && RogMouseReport.Parse([0x03, 0x12, 0x07]) is null);

var plain = new ThemeSpec();
var custom = ThemeSpec.Parse("""{ "name": "Моя", "colors": { "text": "#102030", "dim": "червоний", "background": ["#111111", "#222222"], "tiles": ["#010203", "x"], "lights": [] }, "layout": { "menu": "left", "sections": ["library", "зайве", "library", "info"], "columns": 99 }, "animation": { "speed": 0.01, "transition": "вибух" }, }""", "my", plain);
Check("theme values", custom is { Id: "my", NameUk: "Моя", NameEn: "Моя", Text: 0x102030, SideMenu: true, Columns: 10, Speed: 0.3 } && custom.Sections.SequenceEqual(["library", "info"]) && custom.Tiles.SequenceEqual([0x010203]) && custom.Lights.Length == 0);
Check("theme keeps the base for bad values", custom.Dim == plain.Dim && custom.Background == plain.Background && custom.Transition == "slide");
Check("theme needs games on screen", ThemeSpec.Parse("""{ "layout": { "sections": ["info", "favorites"] } }""", "x", plain).Sections == plain.Sections);
Check("theme types do not matter", ThemeSpec.Parse("""{ "name": 5, "colors": [], "shape": { "corners": "x" }, "background": { "moves": 1 } }""", "x", plain) is { NameUk: "x", Corners: 1, Moves: true });
bool Throws(string json) { try { ThemeSpec.Parse(json, "x", plain); return false; } catch (System.Text.Json.JsonException) { return true; } }
Check("theme that is not json", Throws("{") && Throws("[]") && Throws(""));
Check("theme picture stays in its folder", ThemeSpec.FileName("bg.jpg") == "bg.jpg" && new[] { "../a.png", "C:\a.png", "sub/a.png", "a.exe", "..png/..", "", null, "\\host\a.png" }.All(n => ThemeSpec.FileName(n) is null));

// Вбудовані теми: читаються, а текст видно на тлі.
double Contrast(int a, int b) => ThemeSpec.Contrast(a, b);
var folder = Directory.GetCurrentDirectory();
while (!Directory.Exists(Path.Combine(folder, "themes")) && Path.GetDirectoryName(folder) is { } up) folder = up;
var files = Directory.GetDirectories(Path.Combine(folder, "themes")).ToDictionary(d => Path.GetFileName(d), d => File.ReadAllText(Path.Combine(d, "theme.json")));
Check("the default theme is the only one", files.Keys.SequenceEqual(["default"]));
foreach (bool light in new[] { false, true })
    foreach (int accent in new[] { 0x0078D4, 0xD0000C, 0xFFB900, 0x000040, 0xFFFFFF, 0x000000, 0x107C10, 0xE3008C, 0x7A7574 })
    {
        var look = new WindowsLook(light, accent);
        var t = ThemeSpec.Parse(files["default"], "default", plain, look).Resolve(look);
        string name = $"default theme, {(light ? "light" : "dark")}, #{accent:X6}";
        Check($"{name}: text", t.Background.Append(t.Focus).Append(t.Panel).All(b => Contrast(t.Text, b) >= 4.5) && t.Background.Append(t.Panel).All(b => Contrast(t.Dim, b) >= 4) && Contrast(t.Button, t.ButtonText) >= 4.5);
        Check($"{name}: accent is visible", t.Background.All(b => Contrast(t.Outline, b) >= 3) && t.Tiles.All(c => Contrast(0xFFFFFF, c) >= 4.5));
        Check($"{name}: mode", Contrast(t.Background[1], 0) > 10 == light);
    }
Check("a readable accent is not changed", ThemeSpec.Readable(0x0078D4, [0x101010]) == 0x0078D4);
var modes = """{ "colors": { "text": "#111111", "accent": "windows" }, "light": { "text": "#222222" }, "dark": { "dim": "#333333" } }""";
Check("theme with modes", ThemeSpec.Parse(modes, "x", plain, new(true, 1)) is { Text: 0x222222 } a && a.Dim == plain.Dim && ThemeSpec.Parse(modes, "x", plain, new(false, 1)) is { Text: 0x111111, Dim: 0x333333 });
Check("theme without modes looks the same in both", ThemeSpec.Parse("""{ "colors": { "text": "#111111" } }""", "x", plain, new(true, 1)).Resolve(new(true, 1)) is { Text: 0x111111 } same && same.Background.SequenceEqual(plain.Background) && same.Outline == plain.Outline);
var child = ThemeSpec.Parse("""{ "colors": { "background": ["#FFFFFF", "#FFFFFF", "#FFFFFF"] } }""", "y", ThemeSpec.Parse(modes, "x", plain)).Resolve(new(false, 0xFFFF00));
Check("inherited windows colour suits the new background", Contrast(child.Accent, 0xFFFFFF) >= 3);

string Keys(GamepadKeys g, bool active, params (PadButtons B, int Ms)[] steps) => string.Join(",", steps.SelectMany(x => g.Update(x.B, Ms(x.Ms), () => active)).Select(k => $"{k.Key:X}{(k.Up ? "^" : "")}"));
Check("xbox press and release", Keys(new(), true, (PadButtons.Cross, 0), (PadButtons.Cross, 600), (None, 700)) == "C3,C3^");
Check("xbox direction repeats", Keys(new(), true, (PadButtons.Down, 0), (PadButtons.Down, 440), (PadButtons.Down, 451), (PadButtons.Down, 500), (PadButtons.Down, 572), (None, 600)) == "CC,CC,CC,CC^");
Check("other window gets nothing", Keys(new(), false, (PadButtons.Cross, 0), (None, 100), (PadButtons.Down, 200), (PadButtons.Down, 900)) == "");
var moved = new GamepadKeys();
Check("key is released after the window changes", Keys(moved, true, (PadButtons.Cross, 0)) == "C3" && Keys(moved, false, (None, 100)) == "C3^");
var late = new GamepadKeys();
Check("button held before Xbox came to front is ignored", Keys(late, false, (PadButtons.Cross, 0)) == "" && Keys(late, true, (PadButtons.Cross, 500), (None, 600)) == "");
Check("PS is never sent", Keys(new(), true, (Ps, 0), (None, 100)) == "");


string Alerts(params (int Percent, bool Charging)[] steps) { var a = new BatteryAlert(); return string.Concat(steps.Select(x => a.Update("pad", x.Percent, x.Charging) ? '!' : '.')); }
Check("low battery is told once", Alerts((40, false), (15, false), (14, false), (5, false)) == ".!..");
Check("low battery is told again after charging", Alerts((10, false), (12, true), (12, false), (30, false), (15, false)) == "!.!.!");
Check("a level that jumps around is told once", Alerts((15, false), (18, false), (15, false)) == "!..");
var two = new BatteryAlert();
Check("each device has its own alert", two.Update("pad", 10, false) && two.Update("mouse", 10, false) && !two.Update("pad", 9, false));

string[] basis = ["msedge.exe", "chrome.exe"];
List<string> on = [], off = [];
bool Has(string? exe, string? id) => CursorApps.Has(basis, on, off, exe, id);
bool Flip(string? exe, string id) => CursorApps.Toggle(basis, on, off, exe, id);
Check("cursor in apps from extensions", Has(@"C:\Program Files\Edge\MSEDGE.EXE", null) && !Has(@"C:\Games\wow.exe", null) && !Has(null, null));
Check("cursor app added by id", Flip(null, "App_123!App") && Has(@"C:\Windows\ApplicationFrameHost.exe", "app_123!app") && !Flip(null, "App_123!App") && !Has(null, "App_123!App") && on.Count == 0 && off.Count == 0);
Check("app from an extension can be switched off and on", !Flip(@"C:\x\chrome.exe", "Chrome") && !Has("chrome.exe", "Chrome") && !Has("chrome.exe", null) && Flip(@"C:\x\chrome.exe", "Chrome") && Has("chrome.exe", null) && off.Count == 0);

var mine = ExtensionSpec.Parse("""{ "name": { "uk": "Моє", "en": "Mine" }, "cursor": ["Radio.EXE", "C:\\x\\evil.exe", "notes.txt", 5], }""", "mine")!;
Check("extension", mine.NameUk == "Моє" && mine.NameEn == "Mine" && mine.Cursor.SequenceEqual(["radio.exe"]));
Check("empty extension", ExtensionSpec.Parse("{}", "x") is null);
Check("usual cursor apps", CursorApps.Has(CursorApps.Usual, [], [], "C:\\x\\MSEDGE.EXE", null) && !CursorApps.Has(CursorApps.Usual, [], [], "wow.exe", null));

string Json(string tag = "v1.2.3", string? url = null, string? digest = null, string extra = "") => System.Text.Json.JsonSerializer.Serialize(new { tag_name = tag, body = "### Українською\r\n- Нове\r\n### English\r\n- New\r\n- More", assets = new[] { new { name = "PadHome-1.2.3.zip", size = 10, browser_download_url = url ?? "https://github.com/Romulas-12/PadHome/releases/download/v1.2.3/PadHome-1.2.3.zip", digest = digest ?? "sha256:" + new string('a', 64) } } })[..^1] + extra + "}";
Check("release", Release.Parse(Json()) is { Size: 10 } made1 && made1.Version == new Version(1, 2, 3) && made1.News(true).SequenceEqual(["Нове"]) && made1.News(false).SequenceEqual(["New", "More"]));
Check("release must be ready and verifiable", new[] { Json("v1.2.4"), Json("1.2.3"), Json("v1.2.3-beta"), Json(url: "https://example.com/PadHome-1.2.3.zip"), Json(url: "http://github.com/Romulas-12/PadHome/releases/download/v1.2.3/PadHome-1.2.3.zip"), Json(digest: ""), Json(digest: "md5:1"), Json(extra: ", \"draft\": true"), Json(extra: ", \"prerelease\": true"), "[]", "{", "{}" }.All(j => Release.Parse(j) is null));

var temp = Directory.CreateTempSubdirectory("padhome-test").FullName;
(string File, Release Release) Pack(string version, string name = "PadHome", string entry = "PadHome.exe")
{
    var file = Path.Combine(temp, Guid.NewGuid() + ".zip");
    using (var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create))
        foreach (var (path, text) in new[] { (entry, "exe"), ("AppxManifest.xml", $"<Identity Name=\"{name}\" Publisher=\"CN=PadHome\" Version=\"{version}\" />") })
            using (var w = new StreamWriter(zip.CreateEntry(path).Open())) w.Write(text);
    var bytes = File.ReadAllBytes(file);
    return (file, new(new Version(1, 2, 3), "", "", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), bytes.Length, ""));
}
bool Refused((string File, Release Release) p) { try { UpdateFiles.Unpack(p.File, Path.Combine(temp, "root"), p.Release); return false; } catch (Exception e) when (e is InvalidDataException or IOException) { return !Directory.Exists(Path.Combine(temp, "root", "1.2.3")); } }
Check("update with another version or name is refused", Refused(Pack("1.2.4.0")) && Refused(Pack("1.2.3.0", "Other")) && Refused(Pack("1.2.3.0", entry: "Else.exe")));
Check("update cannot write outside its folder", Refused(Pack("1.2.3.0", entry: "../../evil.exe")) && !File.Exists(Path.Combine(temp, "evil.exe")));
var good = Pack("1.2.3.0");
Check("changed file is refused", Refused((good.File, good.Release with { Sha256 = new string('0', 64) })) && Refused((good.File, good.Release with { Size = 1 })));
Check("update is unpacked next to other versions", UpdateFiles.Unpack(good.File, Path.Combine(temp, "root"), good.Release) is var made && File.Exists(Path.Combine(made, "PadHome.exe")) && !Directory.Exists(made + ".new") && Path.GetFileName(made) == "1.2.3");
Directory.Delete(temp, true);
Check("one previous version is kept", UpdateFiles.Old(["a/0.9.0", "a/0.10.0", "a/0.2.0", "a/1.0.0", "a/1.1.0", "a/notes"], new(1, 0, 0)).SequenceEqual(["a/0.9.0", "a/0.2.0"]));

Console.WriteLine($"{total - failed}/{total} пройдено");
return failed == 0 ? 0 : 1;