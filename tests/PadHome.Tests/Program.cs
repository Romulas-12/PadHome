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

// Кілька геймпадів: після кожного звіту, хто активний
static string Pads(params (string Pad, PadButtons Buttons, double Stick, int Ms)[] steps)
{
    var c = new PadChoice<string>();
    return string.Join("", steps.Select(s => { c.Report(s.Pad, s.Buttons, new(0, s.Stick, 0), Ms(s.Ms)); return c.Active; }));
}
Check("first pad is active, an idle one does not take over", Pads(("a", None, 0, 0), ("b", None, 0, 1), ("a", None, 0, 2)) == "aaa");
Check("a press takes over and stays", Pads(("a", None, 0, 0), ("b", None, 0, 1), ("b", Ps, 0, 2), ("a", None, 0, 3), ("b", None, 0, 4)) == "aabbb");
Check("the stick takes over", Pads(("a", None, 0, 0), ("b", None, 0, 1), ("b", None, 0.2, 2), ("b", None, 0.9, 3)) == "aaab");
Check("held before connecting is not a press", Pads(("a", None, 0, 0), ("b", Ps, 0, 1), ("b", Ps, 0, 2)) == "aaa");
Check("one pad seen twice does not press twice", Pads(("a", None, 0, 0), ("b", None, 0, 1), ("a", Ps, 0, 2), ("b", Ps, 0, 3), ("a", None, 0, 90), ("b", None, 0, 91)) == "aaaaaa");
Check("a stuck button does not keep the pad active", Pads(("a", Ps, 0, 0), ("b", None, 0, 1), ("b", Ps, 0, 1900), ("b", None, 0, 1950), ("b", Ps, 0, 2100)) == "aaaab");
var pads = new PadChoice<string>();
Check("becoming active is reported once", pads.Report("a", None, default, Ms(0)) && !pads.Report("a", Ps, default, Ms(1)));
pads.Report("b", None, default, Ms(2));
Check("another pad leaving changes nothing", !pads.Gone("b") && pads.Active == "a");
pads.Report("b", None, default, Ms(3));
Check("the other pad replaces a disconnected one", pads.Gone("a") && pads.Active is null && pads.Report("b", None, default, Ms(4)) && pads.Active == "b");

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

static byte[] Real(int field, double value) => [(byte)(field << 3 | 1), .. BitConverter.GetBytes(value)];
byte[] loading = Bytes(1, [.. Str(1, "s1"), .. Str(2, "s1"), .. Bytes(3, Str(1, "C:/s1")), .. Bytes(4, [.. Bytes(1, [0x08, 0, 0x10, 0]), .. Bytes(4, [.. Real(2, 0.25), 0x20, 100, 0x28, 75])])]);
Check("battle.net progress", BattleNetDb.Parse(loading) is [{ Ready: false, Part: 0.25, ToDownload: 100, Remaining: 75 }] && products[0] is { Part: 0, ToDownload: 0 });
Check("steam manifest progress", SteamApp.Parse("\"AppState\" { \"appid\" \"42\" \"name\" \"A\" \"StateFlags\" \"1026\" \"SizeOnDisk\" \"7\" \"BytesToDownload\" \"9\" \"BytesDownloaded\" \"3\" }") is { Ready: false, Size: 7, ToDownload: 9, Downloaded: 3, Leaving: false }
    && SteamApp.Parse(Acf("42", "2052")) is { Leaving: true });

// Справжні записи Steam, номер гри змінено.
string steamLog = """
    [2026-12-24 10:22:57] AppID 42 state changed : Update Required,
    [2026-12-24 10:22:57] AppID 42 state changed : Update Required,Update Queued,
    [2026-12-24 10:22:58] AppID 42 state changed : Update Required,Update Queued,Update Running,
    [2026-12-24 10:22:58] AppID 42 App update changed : Running Update,
    [2026-12-24 10:23:05] AppID 42 App update changed : Running Update,Preallocating,
    [2026-12-24 10:23:10] AppID 42 update started : download 0/21981612320, store 0/0, reuse 0/0, delta 0/0, stage 0/26698424380 
    [2026-12-24 10:23:10] AppID 42 state changed : Update Required,Update Queued,Update Running,Update Started,
    [2026-12-24 10:23:10] AppID 42 App update changed : Running Update,Downloading,Staging,
    [2026-12-24 10:23:11] Increasing target number of download connections to 9 (rate was 0.000, now 365.460)
    [2026-12-24 10:23:24] Increasing target number of download connections to 10 (rate was 365.460, now 679.131)
    [2026-12-24 10:23:36] Increasing target number of download connections to 11 (rate was 679.131, now 816.189)
    [2026-12-24 10:24:12] Current download rate: 867.217 Mbps
    [2026-12-24 10:25:13] Current download rate: 876.075 Mbps
    [2026-12-24 10:26:14] Current download rate: 879.688 Mbps
    [2026-12-24 10:26:53] AppID 42 App update changed : Running Update,
    [2026-12-24 10:26:53] AppID 42 App update changed : Running Update,Committing,
    """;
string Until(string time) => string.Join('\n', steamLog.Split('\n').Where(l => string.CompareOrdinal(l.Trim()[12..20], time) <= 0).Select(l => l.Trim()));
InstallState Steam(string log, string time) => SteamDownloads.Read(log, "42", DateTime.Parse("2026-12-24 " + time))!.Value.State;
Check("steam log: queued, then downloading", Steam(Until("10:22:57"), "10:22:59") is { Phase: InstallPhase.Queued, Total: 0 } && Steam(Until("10:24:12"), "10:24:12") is { Phase: InstallPhase.Downloading, Total: 21981612320, Part: > 0.2 and < 0.35 });
Check("steam log: grows between records", Steam(Until("10:24:12"), "10:24:42").Done > Steam(Until("10:24:12"), "10:24:12").Done + 3_000_000_000);
Check("steam log: never done before the store says so", Steam(Until("10:26:14"), "10:59:00").Part == 0.99 && Steam(steamLog.Replace("    ", ""), "10:26:55") is { Phase: InstallPhase.Finishing, Part: 1 });
Check("steam log: paused does not grow", Steam(Until("10:24:12") + "\n[2026-12-24 10:24:20] AppID 42 state changed : Update Required,Update Paused,", "10:24:20") is { Phase: InstallPhase.Paused, Speed: 0 } p1
    && Steam(Until("10:24:12") + "\n[2026-12-24 10:24:20] AppID 42 state changed : Update Required,Update Paused,", "10:50:00").Done == p1.Done);
Check("steam log: uninstalled game starts over", SteamDownloads.Read(Until("10:26:14") + "\n[2026-12-24 10:27:00] AppID 42 state changed : Uninstalled,", "42", DateTime.Parse("2026-12-24 10:27:01")) is null
    && Steam(Until("10:26:14") + "\n[2026-12-24 10:27:00] AppID 42 state changed : Uninstalled,\n[2026-12-24 10:28:00] AppID 42 state changed : Update Required,", "10:28:01") is { Phase: InstallPhase.Queued, Total: 0 });
Check("steam log: other games and rubbish", SteamDownloads.Read(steamLog, "4", DateTime.Now) is null && SteamDownloads.Read("[x]\n\n[2026-12-24 10:22:57]\nабв", "42", DateTime.Now) is null);
var shop = SteamFound.Parse("""{"response":{"store_items":[{"appid":1,"name":"Hades™ II","type":0,"visible":true,"assets":{"asset_url_format":"steam/apps/1/${FILENAME}?t=5","library_capsule":"ab/c.jpg"},"best_purchase_option":{"formatted_final_price":"276,00₴","formatted_original_price":"460,00₴","discount_pct":40}},{"appid":2,"name":"OST","type":11},{"appid":6,"name":"Adult","type":0,"content_descriptorids":[1,3]},{"appid":3,"name":"Free","type":0,"is_free":true},{"appid":4,"name":"Next","type":0,"release":{"is_coming_soon":true}},{"appid":5,"name":"US","type":0,"best_purchase_option":{"formatted_final_price":"$24.99"}},7]}}""");
Check("store search: games only", shop.Select(f => f.Id).SequenceEqual(["1", "3", "4", "5"]) && shop[0] == new SteamFound("1", "Hades II", false, false, "276 ₴", "460 ₴", 40, SteamFound.Images + "steam/apps/1/ab/c.jpg?t=5"));
Check("store search: free, coming, other money", shop[1] is { Free: true, Price: "", Cover: "" } && shop[2] is { Soon: true } && shop[3].Price == "$24.99" && SteamFound.Parse("<html>").Count == 0 && SteamFound.Parse("{\"response\":{}}").Count == 0);
Check("store search: request and readings", SteamFound.Request("a\"b", "english", "UA").Contains("\"country_code\":\"UA\"") && GameSearch.Readings("hades").Length == 1 && GameSearch.Readings("рфвуі").Contains("hades") && GameSearch.Readings("діабло").Contains("diablo"));
var lent = SteamAccount.Family("""{"response":{"apps":[{"appid":1,"name":"A","owner_steamids":["7","8"]},{"appid":2,"name":"B","owner_steamids":["9"]}]}}""")!;
var named = SteamAccount.WithOwners([.. lent, new("3", "Mine")], """{"players":[{"steamid":"7","personaname":"Олена","avatarfull":"https://avatars.steamstatic.com/a.jpg"},{"steamid":"8","personaname":"Ann","avatarfull":"http://x/y.jpg"}]}""");
Check("family games name their owners", named[0] is { Owner: "Олена, Ann", Face: "https://avatars.steamstatic.com/a.jpg" } && named[1] is { Owner: "", Face: "" } && named[2].Owner == "" && SteamAccount.WithOwners(lent, "<html>").All(g => g.Owner == ""));
string Sha(byte[] b) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(b));
byte[] library = [1, 2, 3];
string ModuleJson(string tag, string file, string sha, string more = "") => $"{{\"tag_name\":\"{tag}\",\"body\":\"- x\"{more},\"assets\":[{{\"name\":\"{file}\",\"digest\":\"sha256:{sha}\",\"size\":3,\"browser_download_url\":\"https://github.com/Romulas-12/PadHome/releases/download/{tag}/{file}\"}}]}}";
var modules = ModuleRelease.Parse($"[{ModuleJson("steam-v1.0.9", "PadHome.Store.Steam-1.0.9-c1.dll", Sha(library))},{ModuleJson("steam-v1.0.10", "PadHome.Store.Steam-1.0.10-c1.dll", Sha(library))},{ModuleJson("steam-v2.0.0", "PadHome.Store.Steam-2.0.0-c2.dll", Sha(library))},{ModuleJson("v9.0.0", "PadHome-9.0.0.zip", Sha(library))},{ModuleJson("battlenet-v1.0.1", "PadHome.Store.BattleNet-1.0.1-c1.dll", Sha(library), ",\"draft\":true")}]", 1);
Check("module releases: newest that fits", modules.Count == 1 && modules["steam"].Version == new Version(1, 0, 10) && modules["steam"].File == "PadHome.Store.Steam");
Check("module releases: wrong names and rubbish", ModuleRelease.Parse($"[{ModuleJson("steam-v1.0.1", "PadHome.Store.Epic-1.0.1-c1.dll", Sha(library))},{ModuleJson("steam-v1.0.1", "PadHome.Store.Steam-1.0.2-c1.dll", Sha(library))},{ModuleJson("steam-v1.0.1", "PadHome.Store.Steam-1.0.1-c1.dll", "00")},5]", 1).Count == 0
    && ModuleRelease.Parse("{}", 1).Count == 0 && ModuleRelease.Parse("<html>", 1).Count == 0);
string shelfRoot = Path.Combine(Path.GetTempPath(), "padhome-modules-" + Guid.NewGuid().ToString("N")), basic = Path.Combine(shelfRoot, "basic"), own = Path.Combine(shelfRoot, "own");
Directory.CreateDirectory(basic);
File.WriteAllText(Path.Combine(basic, "PadHome.Store.Steam.dll"), "1.0.5"); File.WriteAllText(Path.Combine(basic, "Other.dll"), "9.9.9");
string placed = modules["steam"].Place(library, own);
File.WriteAllText(placed, "1.0.10");
Directory.CreateDirectory(Path.Combine(own, "steam", "1.0.4")); File.WriteAllText(Path.Combine(own, "steam", "1.0.4", "PadHome.Store.Steam.dll"), "1.0.4");
Directory.CreateDirectory(Path.Combine(own, "steam", "7.0.0")); File.WriteAllText(Path.Combine(own, "steam", "7.0.0", "PadHome.Store.BattleNet.dll"), "7.0.0");
Version? Read(string path) => Version.TryParse(File.ReadAllText(path), out var v) ? v : null;
var moduleFiles = ModuleFiles.Find(basic, own, Read);
Check("module moduleFiles: newer own first, then built-in", moduleFiles.Count == 1 && moduleFiles["steam"].Select(f => f.Version.ToString()).SequenceEqual(["1.0.10", "1.0.5"]) && moduleFiles["steam"][0].Own && !moduleFiles["steam"][1].Own);
ModuleFiles.SetTries(placed, 2);
Check("module moduleFiles: failed starts are remembered until a new install", ModuleFiles.Tries(placed) == 2 && ModuleFiles.Tries(Path.Combine(basic, "PadHome.Store.Steam.dll")) == 0 && ModuleFiles.Tries(modules["steam"].Place(library, own)) == 0);
bool refused = false; try { modules["steam"].Place([1, 2, 4], own); } catch (InvalidDataException) { refused = true; }
Check("module file with another checksum is refused", refused);
Directory.Delete(shelfRoot, true);
string Apps(string fields) => """{"response":{"bytes_available":"3625243463680","apps":[{"appid":7},{"appid":48000,"app":"LIMBO",""" + fields + "}]}}";
Check("steam client: room for a game", SteamClient.Room(Apps("\"bytes_required\":\"103683209\""), "48000") == (103683209, 3625243463680) && SteamClient.Room(Apps("\"x\":1"), "48000") is null && SteamClient.Room(Apps("\"x\":1"), "5") is null && SteamClient.Room("<html>", "5") is null);
Check("steam client: progress", SteamClient.State(Apps("\"num_downloading\":1,\"bytes_downloaded\":\"78596352\",\"bytes_to_download\":\"91084128\",\"installed\":true,\"estimated_seconds_remaining\":90,\"queue_position\":0"), "48000") is { Phase: InstallPhase.Downloading, Short: "86 %", Line: "75 з 87 МБ   ·   лишилося близько 2 хв" }
    && SteamClient.State(Apps("\"installed\":true,\"queue_position\":0"), "48000") is { Phase: InstallPhase.Downloading, Part: null }
    && SteamClient.State(Apps("\"installed\":true,\"queue_position\":2,\"bytes_to_download\":\"9\""), "48000") is { Phase: InstallPhase.Queued } && SteamClient.State(Apps("\"installed\":true,\"queue_position\":-1,\"bytes_to_download\":\"9\""), "48000") is { Phase: InstallPhase.Paused }
    && SteamClient.State(Apps("\"installed\":true,\"queue_position\":-1,\"bytes_downloaded\":\"9\",\"bytes_to_download\":\"9\""), "48000") is { Phase: InstallPhase.Finishing } && SteamClient.State(Apps("\"queue_position\":-1"), "48000") is null);
string Sessions(params string[] names) => "{\"response\":{\"sessions\":[" + string.Join(',', names.Select((n, i) => $"{{\"client_instanceid\":\"{i + 1}\",\"machine_name\":\"{n}\"}}")) + "]}}";
Check("steam client: which one is here", SteamClient.Here(Sessions("OTHER", "mypc"), "MYPC") == (1, "2") && SteamClient.Here(Sessions("MYPC", "MYPC"), "MYPC") == (2, null) && SteamClient.Here(Sessions("OTHER"), "MYPC") == (0, null) && SteamClient.Here("", "MYPC") == (0, null));
Check("progress text", new InstallState(InstallPhase.Downloading, 12_240_656_793, 28_024_661_606, 40_000_000).Line == "11,4 з 26,1 ГБ   ·   лишилося близько 7 хв"
    && new InstallState(InstallPhase.Downloading, 44, 100) is { Short: "44 %", Line: "Встановлюється" } && new InstallState(InstallPhase.Queued) is { Short: "У черзі", Part: null } && InstallState.Size(26698424380) == "24,9 ГБ" && InstallState.Size(3625243463680) == "3,3 ТБ");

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
bool Named(string package, string expected) => UpdateFiles.Unpack(good.File, Path.Combine(temp, "named"), good.Release, package) is var made && File.ReadAllText(Path.Combine(made, "AppxManifest.xml")) is var text && text.Contains($"<Identity Name=\"{expected}\" ") && text.Contains("Publisher=\"CN=PadHome\"") && text.Contains("1.2.3");
Check("update keeps the name of the package", Named("PadHome", "PadHome") && Named("PadHome.Second", "PadHome.Second"));
Check("update refuses a strange package name", new[] { "", "a", "Pad Home", "Pad\"Home", "../PadHome" }.All(n => { try { UpdateFiles.Unpack(good.File, Path.Combine(temp, "strange"), good.Release, n); return false; } catch (InvalidDataException) { return true; } }));
Check("update is unpacked next to other versions", UpdateFiles.Unpack(good.File, Path.Combine(temp, "root"), good.Release) is var made && File.Exists(Path.Combine(made, "PadHome.exe")) && !Directory.Exists(made + ".new") && Path.GetFileName(made) == "1.2.3");
Directory.Delete(temp, true);
Check("one previous version is kept", UpdateFiles.Old(["a/0.9.0", "a/0.10.0", "a/0.2.0", "a/1.0.0", "a/1.1.0", "a/notes"], new(1, 0, 0)).SequenceEqual(["a/0.9.0", "a/0.2.0"]));

Check("steam sign-in cookie", SteamAccount.Token("76561190000000001%7C%7Cabc.def") == ("76561190000000001", "abc.def") && new[] { null, "", "x", "7656%7C%7C", "abc%7C%7Cd", "1%7C%7Ca%7C%7Cb" }.All(c => SteamAccount.Token(c) is null));
var owned = SteamAccount.Owned("""{"response":{"game_count":4,"games":[{"appid":10,"name":"Гра™ A","playtime_forever":90,"rtime_last_played":1700000000},{"appid":20,"name":"B","rtime_last_played":86400},{"appid":228980,"name":"Steamworks"},{"appid":30},5]}}""")!;
Check("steam owned games", owned.Count == 2 && owned[0] is { Id: "10", Name: "Гра A", Minutes: 90, Kind: "" } && owned[0].LastPlayed?.Year == 2023 && owned[1] is { Id: "20", LastPlayed: null });
Check("steam answer without a list keeps the old one", new[] { "", "[]", "{}", """{"response":{}}""", "<html>" }.All(j => SteamAccount.Owned(j) is null && SteamAccount.Family(j) is null && SteamAccount.FamilyGroup(j) is null));
Check("steam family games", SteamAccount.Family("""{"response":{"apps":[{"appid":1,"name":"A","app_type":1,"exclude_reason":0},{"appid":2,"name":"B","exclude_reason":3},{"appid":3,"name":"Tool","app_type":4},{"appid":4,"name":"D","rt_playtime":5}]}}""")!.Select(g => g.Id + g.Kind).SequenceEqual(["1family", "4family"]));
Check("steam family group", SteamAccount.FamilyGroup("""{"response":{"family_groupid":"77"}}""") == "77" && SteamAccount.FamilyGroup("""{"response":{"is_not_member_of_any_group":true,"family_groupid":"0"}}""") is null);
string added = """{"response":{"apps":[{"appid":1,"name":"Free","owner_steamids":["7"],"exclude_reason":3,"app_type":1},{"appid":2,"name":"Other's","owner_steamids":["8"],"exclude_reason":3},{"appid":3,"name":"Bought","owner_steamids":["7"],"exclude_reason":0},{"appid":4,"name":"Tool","owner_steamids":["7"],"exclude_reason":3,"app_type":4}]}}""";
Check("free games the user added", SteamAccount.Free(added, "7") is [{ Id: "1", Kind: "free" }] && SteamAccount.Free("{}", "7") is null);
string[] shelf = ["INSIDE", "Diablo IV", "Warcraft III: Reforged", "Відьмак 3: Дикий гін", "Sid Meier's Civilization VII", "Anno 1800"];
string Search(string query) => string.Join('|', shelf.Where(GameSearch.Best(shelf, query)));
Check("search in the wrong layout", Search("штішву") == "INSIDE" && Search("ШТІШВУ") == "INSIDE" && Search("dslmvfr") == "Відьмак 3: Дикий гін" && Search("вшфидщ шм") == "Diablo IV");
Check("search by sound", Search("діабло") == "Diablo IV" && Search("варкрафт") == "Warcraft III: Reforged" && Search("цивіліза") == "Sid Meier's Civilization VII" && Search("анно") == "Anno 1800");
Check("search as typed comes first", Search("inside") == "INSIDE" && Search("відьмак") == "Відьмак 3: Дикий гін" && Search("") == string.Join('|', shelf) && Search("зщшгз") == "");
Check("names in another language", OwnedGame.WithAliases([new("1", "Відьмак"), new("2", "ANNO")], [new("1", "The Witcher"), new("2", "ANNO")]) is [{ Alias: "The Witcher" }, { Alias: "" }]);
bool Finds(string name, string query) => GameSearch.Matches(name, query);
Check("search ignores case, order and marks", Finds("The Witcher 3: Wild Hunt", "wild witcher") && Finds("Pokémon", "pokemon") && Finds("Baldur's Gate 3", "baldurs") && Finds("S.T.A.L.K.E.R. 2", "stalker") && Finds("Half-Life 2", "halflife") && Finds("Їжак", "їжак") && Finds("x", ""));
Check("search does not guess", !Finds("Half-Life 2", "life 3") && !Finds("Їжак", "іжак") && !Finds("Doom", "dooom"));

Check("blizzard title numbers are codes", BattleNetAccount.Code(5730135) == "WoW" && BattleNetAccount.Code(17459) == "D3" && BattleNetAccount.Code(1465140039) == "WTCG" && new long[] { 0, -1, 1, 1L << 40 }.All(n => BattleNetAccount.Code(n) is null));
Check("battle.net games without repeats", BattleNetAccount.Games("""{"gameAccounts":[{"titleId":5730135,"localizedGameName":"World of Warcraft®"},{"titleId":5730135,"localizedGameName":"World of Warcraft"},{"titleId":21298,"localizedGameName":"StarCraft II"},{"titleId":"x"},{"titleId":17459},7]}""")!.SequenceEqual([("WoW", "World of Warcraft"), ("S2", "StarCraft II")]));
Check("battle.net answer without a list", new[] { "", "[]", "{}", "<html>", """{"gameAccounts":5}""" }.All(j => BattleNetAccount.Games(j) is null && !BattleNetAccount.SignedIn(j)) && BattleNetAccount.SignedIn("""{"authenticated":true}""") && !BattleNetAccount.SignedIn("""{"authenticated":"true"}"""));

(string Name, DateTime? Last, TimeSpan Total, long Size)[] pile =
[
    ("Відьмак", new DateTime(2026, 1, 5), TimeSpan.FromHours(3), 50), ("anno", null, default, 0), ("Doom", new DateTime(2026, 3, 1), TimeSpan.FromHours(90), 0), ("Anno 2", null, default, 0), ("Їжак", new DateTime(2025, 1, 1), TimeSpan.FromHours(3), 70)
];
string Order(GameOrder order) => string.Join('|', GameSort.By(pile, order, g => g).Select(g => g.Name));
Check("sort by last played, never played at the end", Order(GameOrder.Recent) == "Doom|Відьмак|Їжак|anno|Anno 2");
Check("sort by time, equal ones by name", Order(GameOrder.Time) == "Doom|Відьмак|Їжак|anno|Anno 2");
Check("sort by size, unknown at the end", Order(GameOrder.Size).StartsWith("Їжак|Відьмак|anno|Anno 2|"));
Check("sort by name ignores case", GameSort.By(pile.Where(g => g.Name[0] < 128), GameOrder.Name, g => g).Select(g => g.Name).SequenceEqual(["anno", "Anno 2", "Doom"]));
Check("saved order survives, rubbish does not", Enum.GetValues<GameOrder>().All(o => GameSort.Parse(o.ToString(), GameOrder.Name) == o) && new[] { null, "", "7", "Newest" }.All(t => GameSort.Parse(t, GameOrder.Size) == GameOrder.Size));

(string, string)[] places = [("wow", @"C:\Games\WoW"), ("classic", @"C:\Games\WoW\_classic_"), ("anno", @"D:\Steam\common\Anno"), ("none", "")];
Check("running game by its folder", RunLogic.Owner(@"c:\games\wow\_retail_\Wow.exe", places) == "wow" && RunLogic.Owner(@"C:\Games\WoW\_classic_\WowClassic.exe", places) == "classic" && RunLogic.Owner(@"D:\Steam\common\Anno\bin\anno.exe", places) == "anno");
Check("a folder with a similar name is not the game", RunLogic.Owner(@"D:\Steam\common\Anno 1800\anno.exe", places) is null && RunLogic.Owner(@"C:\Windows\explorer.exe", places) is null);
var ran = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2, ["c"] = 3 };
var still = RunLogic.Still(ran, new Dictionary<string, int> { ["c"] = 4, ["d"] = 5 }, (_, process) => process != 2);
Check("a game without a window runs while its process does", still.Count == 3 && still["a"] == 1 && !still.ContainsKey("b"));
Check("a new window of the game wins over the old process", still["c"] == 4 && still["d"] == 5);
Lang.Use("uk");
Check("how long a game runs", RunLogic.Worked(TimeSpan.FromSeconds(40)) == "Щойно запущено" && RunLogic.Worked(TimeSpan.FromMinutes(72)) == "Працює 1 год 12 хв" && RunLogic.Worked(TimeSpan.FromMinutes(120)) == "Працює 2 год" && RunLogic.Worked(TimeSpan.FromMinutes(5)) == "Працює 5 хв");
Check("install folder of a steam game", SteamApp.Parse("\"AppState\" { \"appid\" \"10\" \"name\" \"A\" \"StateFlags\" \"4\" \"installdir\" \"A Game\" }") is { Folder: "A Game", Ready: true });
static TimeSpan Sec(double s) => TimeSpan.FromSeconds(s);
var sleep = new SleepAfter();
Check("sleep: off by default", sleep.Update(Sec(0), false, false) == SleepStep.Off);
sleep.Set(true);
Check("sleep: waits for downloads and a pause between them", sleep.Update(Sec(1), true, false) == SleepStep.Waiting && sleep.Update(Sec(2), false, false) == SleepStep.Waiting && sleep.Update(Sec(9), false, false) == SleepStep.Waiting && sleep.Update(Sec(10), true, false) == SleepStep.Waiting && sleep.Update(Sec(11), false, false) == SleepStep.Waiting && sleep.Update(Sec(20.5), false, false) == SleepStep.Waiting);
Check("sleep: counts down a minute", sleep.Update(Sec(21), false, false) == SleepStep.Countdown && sleep.SecondsLeft == 60 && sleep.Update(Sec(80.5), false, false) == SleepStep.Countdown && sleep.SecondsLeft == 1);
Check("sleep: a started game stops the countdown", sleep.Update(Sec(80.8), false, true) == SleepStep.Waiting && sleep.Update(Sec(90), false, false) == SleepStep.Waiting && sleep.Update(Sec(101), false, false) == SleepStep.Countdown);
Check("sleep: once", sleep.Update(Sec(160.5), false, false) == SleepStep.Now && !sleep.On && sleep.Update(Sec(161), false, false) == SleepStep.Off);
sleep.Set(true); sleep.Update(Sec(200), false, false); sleep.Update(Sec(215), false, false); sleep.Set(false);
Check("sleep: cancelled", sleep.Update(Sec(400), false, false) == SleepStep.Off);

var hdr = new HdrWatch();
Check("hdr stays while a game runs or restarts itself", !hdr.Off(Sec(0), true) && !hdr.Off(Sec(10), false) && !hdr.Off(Sec(17), false) && !hdr.Off(Sec(17.5), true) && !hdr.Off(Sec(20), false) && !hdr.Off(Sec(27.9), false));
Check("hdr goes off once after the game", hdr.Off(Sec(28), false) && !hdr.Off(Sec(28.5), false));

// Інсталятор
string zipSum = new('a', 64), netSum = new('b', 128);
string Latest(string tag, string file, string digest, string url = "") => $$"""{"tag_name":"{{tag}}","draft":false,"prerelease":false,"assets":[{"name":"PadHome-Setup.exe","size":5},{"name":"{{file}}","size":8300000,"digest":"{{digest}}","browser_download_url":"{{(url.Length > 0 ? url : $"https://github.com/Romulas-12/PadHome/releases/download/{tag}/{file}")}}"}]}""";
Check("setup: latest PadHome", PadHome.Setup.SetupLogic.PadHome(Latest("v0.4.7", "PadHome-0.4.7.zip", "sha256:" + zipSum)) is { Size: 8300000 } found && found.Version == new Version(0, 4, 7) && found.Hash == zipSum);
Check("setup: refuses other files", PadHome.Setup.SetupLogic.PadHome(Latest("v0.4.7", "PadHome-0.4.6.zip", "sha256:" + zipSum)) is null && PadHome.Setup.SetupLogic.PadHome(Latest("v0.4.7", "PadHome-0.4.7.zip", "")) is null && PadHome.Setup.SetupLogic.PadHome(Latest("v0.4.7", "PadHome-0.4.7.zip", "sha256:" + zipSum, "https://example.com/PadHome-0.4.7.zip")) is null && new[] { "", "[]", "{}", "<html>" }.All(j => PadHome.Setup.SetupLogic.PadHome(j) is null));
string Dotnet(string version, string url) => "{\"windowsdesktop\":{\"version\":\"" + version + "\",\"files\":[{\"name\":\"windowsdesktop-runtime-win-arm64.exe\",\"url\":\"x\",\"hash\":\"y\"},{\"name\":\"windowsdesktop-runtime-win-x64.exe\",\"url\":\"" + url + "\",\"hash\":\"" + netSum.ToUpperInvariant() + "\"}]}}";
string official = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.16/a.exe";
Check("setup: newest .NET, without previews", PadHome.Setup.SetupLogic.Runtime($$"""{"releases":[{{Dotnet("10.1.0-rc.1", official)}},{{Dotnet("10.0.16", official)}},{{Dotnet("10.0.15", official)}}]}""") is { } net && net.Version == new Version(10, 0, 16) && net.Hash == netSum);
Check("setup: .NET only from Microsoft", PadHome.Setup.SetupLogic.Runtime($$"""{"releases":[{{Dotnet("10.0.16", "https://builds.dotnet.microsoft.com.example.com/a.exe")}}]}""") is null && PadHome.Setup.SetupLogic.Runtime("{}") is null);
Check("setup: is .NET 10 here", PadHome.Setup.SetupLogic.HasRuntime([@"C:\x\8.0.4", @"C:\x\10.0.3"]) && !PadHome.Setup.SetupLogic.HasRuntime([@"C:\x\9.0.1", @"C:\x\10.0.0-rc.1"]) && !PadHome.Setup.SetupLogic.HasRuntime([]));
using (var bytes = new MemoryStream("PadHome"u8.ToArray()))
{
    string sum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes.ToArray())), longSum = Convert.ToHexString(System.Security.Cryptography.SHA512.HashData(bytes.ToArray()));
    bool Fits(string h) { bytes.Position = 0; return PadHome.Setup.SetupLogic.Matches(bytes, h); }
    Check("setup: checksums", Fits(sum) && Fits(longSum.ToLowerInvariant()) && !Fits(zipSum) && !Fits(netSum) && !Fits(""));
}
string other = PadHome.Setup.SetupLogic.OtherName("S-1-5-21-1-2-3-1003");
string manifestText = "<Identity Name=\"PadHome\" Publisher=\"CN=PadHome\" Version=\"0.4.7.0\" />";
Check("setup: another name for the second user", other.Length == 17 && other == PadHome.Setup.SetupLogic.OtherName("S-1-5-21-1-2-3-1003") && other != PadHome.Setup.SetupLogic.OtherName("S-1-5-21-1-2-3-1004")
    && PadHome.Setup.SetupLogic.Rename(manifestText, new Version(0, 4, 7), other) == manifestText.Replace("Name=\"PadHome\"", $"Name=\"{other}\"") && PadHome.Setup.SetupLogic.Rename(manifestText, new Version(0, 4, 8), other) is null);
Check("setup: what is installed", PadHome.Setup.SetupLogic.Installed(["Microsoft.X_1.0.0.0_x64__8wekyb3d8bbwe", $"{other}_0.4.7.1_x64__1afdm7j3axrdm"]) is { } have && have.Name == other && have.Family == other + "_1afdm7j3axrdm" && have.Version == new Version(0, 4, 7) && PadHome.Setup.SetupLogic.Installed(["PadHomeOther_1.0.0.0_x64__1afdm7j3axrdm"]) is null);

// Файл досягнень Steam: лічильник 59 має біти 0 і 3, лічильник 2 лише число.
static byte[] Kv(params object[] parts) { using var m = new MemoryStream(); foreach (var p in parts) { if (p is byte b) m.WriteByte(b); else if (p is int n) m.Write(BitConverter.GetBytes(n)); else { m.Write(System.Text.Encoding.UTF8.GetBytes((string)p)); m.WriteByte(0); } } return m.ToArray(); }
const byte Sub = 0, Num = 2, End = 8;
byte[] statsFile = Kv(Sub, "cache", Num, "crc", 77, Num, "PendingChanges", 0, Sub, "59", Num, "data", 9, Sub, "AchievementTimes", Num, "0", 1700000000, Num, "3", 1700000500, End, End, Sub, "2", Num, "data", 41, End, End, End);
var unlocked = SteamAchievements.Got(statsFile);
Check("steam achievements file", unlocked is { Count: 2 } && unlocked[59 * 256] == 1700000000 && unlocked[59 * 256 + 3] == 1700000500);
Check("steam achievements file: cut off or foreign", SteamAchievements.Got(statsFile[..40]) is null && SteamAchievements.Got([5, 65, 0]) is null && SteamAchievements.Got([]) is { Count: 0 });
string listed = """{"response":{"achievements":[{"internal_name":"A","localized_name":"Легке","localized_desc":"d","icon":"aa.jpg","icon_gray":"bb.jpg","player_percent_unlocked":"75.5","internal_key":15104},{"internal_name":"B","localized_name":"Рідкісне","icon":"../x.jpg","icon_gray":"../y.jpg","hidden":true,"player_percent_unlocked":"0.4","internal_key":5},{"internal_name":"C","localized_name":"Середнє","icon":"c.jpg","icon_gray":"d.jpg","player_percent_unlocked":"20","internal_key":6},{"internal_name":"D","localized_name":"Старе","archived":true,"internal_key":7}]}}""";
var awards = SteamAchievements.Parse(listed, "10", unlocked!)!;
Check("steam achievements list", awards.Count == 3 && awards[0] is { Name: "Легке", Percent: 75.5, At: not null } && awards[0].Icon.EndsWith("/10/aa.jpg") && awards[1] is { Hidden: true, At: null, Icon: "" } && awards[2].Icon.EndsWith("/10/d.jpg"));
Check("steam achievements: none and rubbish", SteamAchievements.Parse("""{"response":{}}""", "10", []) is { Count: 0 } && new[] { "", "[]", "{}", "<html>", """{"response":5}""" }.All(j => SteamAchievements.Parse(j, "10", []) is null));
Check("achievements: unlocked first, then the easiest", Achievement.Sorted(awards.AsEnumerable().Reverse()).Select(a => a.Id).SequenceEqual(["A", "C", "B"]));
Check("achievements: what is new", Achievement.Fresh(SteamAchievements.Parse(listed, "10", [])!, awards) is [{ Id: "A" }] && Achievement.Fresh(awards, awards).Count == 0);
var noon = new DateTime(2026, 12, 24, 12, 0, 0);
Check("achievements: dates and share", (awards[0] with { At = noon }).When(noon) == "Сьогодні, 12:00" && (awards[0] with { At = noon.AddDays(-1) }).When(noon) == "Вчора, 12:00" && (awards[0] with { At = new DateTime(2026, 12, 20) }).When(noon) == "20 грудня" && awards[0].Share == "76 % гравців" && awards[1].Share == "0,4 % гравців" && awards[1].When(noon) == "");

// Записи, обірвані вимкненням живлення: порожній файл, половина, нулі.
string safeRoot = Path.Combine(Path.GetTempPath(), "padhome-safe-" + Guid.NewGuid().ToString("N")), safe = Path.Combine(safeRoot, "deep", "a.json");
var said = new List<string>();
string? ReadSafe() => SafeFile.Read<List<string>>(safe, said.Add) is { } list ? string.Join(',', list) : null;
Check("safe file: nothing yet, nothing to report", ReadSafe() is null && said.Count == 0);
SafeFile.Write(safe, new List<string> { "1" });
Check("safe file: first write has no copy", ReadSafe() == "1" && !File.Exists(safe + ".bak"));
SafeFile.Write(safe, new List<string> { "1", "2" });
Check("safe file: the previous one stays as a copy", ReadSafe() == "1,2" && File.ReadAllText(safe + ".bak") == "[\"1\"]" && !File.Exists(safe + ".tmp") && said.Count == 0);
foreach (var (name, broken) in new[] { ("empty", ""), ("half", "[\"1\",\"2"), ("zeros", new string('\0', 40)), ("null", "null") })
{
    said.Clear();
    File.WriteAllText(safe, broken);
    Check($"safe file: {name} is replaced by the copy", ReadSafe() == "1" && File.ReadAllText(safe + ".bad") == broken && said.Count == 2);
    SafeFile.Write(safe, new List<string> { "3" });
    Check($"safe file: {name} never becomes the copy", ReadSafe() == "3" && File.ReadAllText(safe + ".bak") == "[\"1\"]");
}
File.WriteAllText(safe + ".tmp", "[\"9");
Check("safe file: an unfinished write is ignored", ReadSafe() == "3");
using (new FileStream(safe, FileMode.Open, FileAccess.Read, FileShare.None))
{
    bool denied = false;
    try { SafeFile.Write(safe, new List<string> { "4" }); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { denied = true; }
    Check("safe file: a busy file is not thrown away", denied && ReadSafe() == "1" && File.Exists(safe));
}
Check("safe file: whole after a denied write", ReadSafe() == "3");
File.WriteAllText(safe, ""); File.WriteAllText(safe + ".bak", "");
Check("safe file: both broken", ReadSafe() is null);
SafeFile.Write(safe, new List<string> { "5" });
SafeFile.Delete(safe);
Check("safe file: deleted with every copy", Directory.GetFiles(Path.GetDirectoryName(safe)!).Length == 0);
Directory.Delete(safeRoot, true);

// Бібліотеки користувачів
static Library Lib(params string[] games) => new() { Games = [.. games] };
Check("nobody else has the game: erase", LibraryRules.Remove("steam:1", [Lib("steam:2"), Lib()]) == Fate.Erase && LibraryRules.Remove("steam:1", []) == Fate.Erase);
Check("someone else has the game: keep", LibraryRules.Remove("steam:1", [Lib("steam:1")]) == Fate.Keep && LibraryRules.Remove("steam:1", [null, Lib("steam:1")]) == Fate.Keep);
Check("unknown library: wait", LibraryRules.Remove("steam:1", [Lib("steam:2"), null]) == Fate.Wait);
var moving = Lib();
Check("nothing moves before the sign-in", !LibraryRules.Move(moving, [("steam:1", false), ("battlenet:wow", false)]) && moving.Games.Count == 0 && moving.Moved.Count == 0);
Check("own games move, others' do not", LibraryRules.Move(moving, [("steam:1", true), ("steam:2", false), ("battlenet:wow", false)]) && moving.Games.SetEquals(["steam:1"]) && moving.Moved.SetEquals(["steam"]));
moving.Games.Clear();
Check("a removed game does not come back", !LibraryRules.Move(moving, [("steam:1", true)]) && moving.Games.Count == 0);
Check("another store moves later", LibraryRules.Move(moving, [("steam:1", true), ("battlenet:wow", true)]) && moving.Games.SetEquals(["battlenet:wow"]));
Library Waiting(params string[] games) => new() { Waiting = [.. games] };
var here = new HashSet<string> { "steam:1", "steam:2" };
var left = Waiting("steam:1");
Check("still unknown: keep waiting", LibraryRules.Settle(left, [null], here, out bool touched).Count == 0 && !touched && left.Waiting.Count == 1);
Check("known and unneeded: erase", LibraryRules.Settle(left, [Lib("steam:2")], here, out _) is ["steam:1"]);
Check("someone took it: stop waiting", LibraryRules.Settle(left, [Lib("steam:1")], here, out touched).Count == 0 && touched && left.Waiting.Count == 0);
left = Waiting("steam:3");
Check("already gone: stop waiting", LibraryRules.Settle(left, [], here, out touched).Count == 0 && touched && left.Waiting.Count == 0);
left = Waiting("steam:1"); left.Games.Add("steam:1");
Check("added back: stop waiting", LibraryRules.Settle(left, [], here, out _).Count == 0 && left.Waiting.Count == 0);
Check("library survives the file", System.Text.Json.JsonSerializer.Deserialize<Library>(System.Text.Json.JsonSerializer.Serialize(moving)) is { } copied && copied.Games.SetEquals(moving.Games) && copied.Moved.SetEquals(moving.Moved));
var owned42 = SteamApp.Parse("\"AppState\" { \"appid\" \"42\" \"name\" \"A\" \"StateFlags\" \"4\" \"LastOwner\" \"76561197960265733\" }")!;
Check("steam owner", owned42.Of("5") && !owned42.Of("6") && !owned42.Of(null) && !SteamApp.Parse(Acf("42", "4"))!.Of("0"));
Check("battle.net: WoW on the account covers its other versions", BattleNetAccount.Has(["WoW", "Pro"], "wowf", "WoWF") && BattleNetAccount.Has(["WoW"], "wow_classic_era", null) && BattleNetAccount.Has(["WoW", "Pro"], "prometheus", "Pro"));
Check("battle.net: a game not on the account is not mine", !BattleNetAccount.Has(["Pro"], "wowf", "WoWF") && !BattleNetAccount.Has(["WoW"], "fenris", "Fen") && !BattleNetAccount.Has([], "wow", "WoW") && !BattleNetAccount.Has(["WoW"], "other", null));
Check("battle.net played games", BattleNetConfig.Played("""{"Games":{"battle_net":{"ServerUid":"1"},"wowf":{"ServerUid":"","LastPlayed":"1766580000"},"pro":{"LastPlayed":"0"}}}""").SetEquals(["wowf"])
    && BattleNetConfig.Played("[]").Count == 0 && BattleNetConfig.Played("{").Count == 0);


// Discord
static System.Text.Json.Nodes.JsonNode J(string s) => System.Text.Json.Nodes.JsonNode.Parse(s)!;
static string Member(string id, string extra = "", string state = "") => "{\"nick\":\"N" + id + "\",\"volume\":100,\"mute\":false" + extra + ",\"voice_state\":{" + state + "},\"user\":{\"id\":\"" + id + "\",\"username\":\"u" + id + "\"}}";
var voice = new DiscordVoice();
voice.Enter(J("{\"id\":\"c1\",\"guild_id\":\"g1\",\"name\":\"Raid\",\"voice_states\":[" + Member("1") + "," + Member("2", state: "\"self_mute\":true") + "]}"));
Check("discord channel", voice.Channel == "c1" && voice.Guild == "g1" && voice.People is [{ Name: "N1", Muted: false }, { Muted: true }]);
Check("discord someone joins", voice.Apply("VOICE_STATE_CREATE", J(Member("3"))) && voice.People.Count == 3);
Check("discord same state is no news", !voice.Apply("VOICE_STATE_UPDATE", J(Member("3"))));
Check("discord volume changes", voice.Apply("VOICE_STATE_UPDATE", J(Member("3").Replace("\"volume\":100", "\"volume\":59.6"))) && voice.People[2].Volume == 60);
Check("discord speaking", voice.Apply("SPEAKING_START", J("{\"user_id\":\"3\"}")) && voice.Talks("3") && !voice.Apply("SPEAKING_START", J("{\"user_id\":\"9\"}")) && voice.Apply("SPEAKING_STOP", J("{\"user_id\":\"3\"}")) && !voice.Talks("3"));
voice.Apply("SPEAKING_START", J("{\"user_id\":\"3\"}"));
Check("discord someone leaves", voice.Apply("VOICE_STATE_DELETE", J(Member("3"))) && voice.People.Count == 2 && !voice.Talks("3"));
Check("discord mute", voice.Apply("VOICE_SETTINGS_UPDATE", J("{\"mute\":true,\"deaf\":false}")) && voice.Muted && !voice.Apply("VOICE_SETTINGS_UPDATE", J("{\"mute\":true,\"deaf\":false}")));
voice.Enter(null);
Check("discord left", voice.Channel is null && voice.People.Count == 0 && voice.Muted);
Check("discord strange json", DiscordPerson.Parse(J("[1]")[0]) is null && DiscordPerson.Parse(J("{\"user\":{\"id\":5}}")) is null && !voice.Apply("SPEAKING_START", null) && DiscordChannels.Voice(null).Count == 0 && DiscordChannels.Guilds(J("{\"guilds\":7}")).Count == 0);
Check("discord name without nick", DiscordPerson.Parse(J("{\"nick\":null,\"user\":{\"id\":\"1\",\"username\":\"u\",\"global_name\":\"G\"}}"))?.Name == "G");
Check("discord voice channels only", DiscordChannels.Voice(J("{\"channels\":[{\"id\":\"1\",\"name\":\"a\",\"type\":0},{\"id\":\"2\",\"name\":\"b\",\"type\":2}]}")) is [{ Id: "2", Name: "b" }]);
var detailed = new DiscordChannel("1", "a", null).With(J("{\"position\":7,\"voice_states\":[{},{}]}"));
Check("discord channel details", detailed is { People: 2, Position: 7 } && detailed.With(null) is { People: null, Position: 7 });
Check("discord initials", new DiscordGuild("1", "вечірні ігри разом").Initials == "ВІ" && new DiscordGuild("1", "🎮 Raid").Initials == "R" && new DiscordGuild("1", "").Initials == "");
Check("discord unknown people", DiscordChannels.People(J("{\"id\":\"1\"}")) is null && DiscordChannels.People(J("{\"voice_states\":[]}")) == 0);

Lang.Use("uk");
var who = new Dictionary<string, string> { ["5"] = "Зоряна" };
Check("discord text", DiscordText.Clean("**Привіт**, <@!5> і <@9> <a:wave:123> <#7> <@&3>\n\n\n> `так` ||секрет||", who) == "Привіт, @Зоряна і @… :wave: #канал @роль\nтак [спойлер]");
Check("discord text keeps ordinary signs", DiscordText.Clean("a_b * c < 5 > 3 #1 |x|") == "a_b * c < 5 > 3 #1 |x|");
static string Msg(string id, string text, string time = "2026-12-24T10:00:00+00:00", string more = "") => "{\"id\":\"" + id + "\",\"content\":\"" + text + "\",\"timestamp\":\"" + time + "\",\"author\":{\"id\":\"1\",\"username\":\"u\",\"global_name\":\"G\"}" + more + "}";
Check("discord message", DiscordMessage.Parse(J(Msg("1", "x"))) is { Author: "G", Text: "x", AuthorId: "1" } && DiscordMessage.Parse(J(Msg("1", ""))) is null && DiscordMessage.Parse(J(Msg("1", "x", more: ",\"blocked\":true"))) is null && DiscordMessage.Parse(J("[]")) is null);
Check("discord attachment", DiscordMessage.Parse(J(Msg("1", "", more: ",\"attachments\":[{\"content_type\":\"image/png\"},{\"filename\":\"a.zip\"}]")))?.Text == "[зображення]\n[a.zip]");
var chat = new DiscordChat("c", "# a");
chat.Fill(J("{\"messages\":[" + Msg("2", "b", "2026-12-24T10:05:00+00:00") + "," + Msg("1", "a") + "]}"));
Check("discord chat from the oldest", chat.Read && chat.Messages.Select(m => m.Id).SequenceEqual(["1", "2"]));
string Event(string id, string text, string channel = "c") => "{\"channel_id\":\"" + channel + "\",\"message\":" + Msg(id, text) + "}";
Check("discord chat events", chat.Apply("MESSAGE_CREATE", J(Event("3", "c"))) && !chat.Apply("MESSAGE_CREATE", J(Event("4", "c", "other"))) && chat.Apply("MESSAGE_UPDATE", J(Event("3", "d"))) && !chat.Apply("MESSAGE_UPDATE", J(Event("8", "d")))
    && chat.Messages is [_, _, { Text: "d" }] && chat.Apply("MESSAGE_DELETE", J("{\"channel_id\":\"c\",\"message\":{\"id\":\"3\"}}")) && chat.Messages.Count == 2);
var recent = new DiscordRecent();
recent.Add("a", "A"); recent.Add("b", "B"); recent.Add("a", "A");
Check("discord recent", recent.Talks is [{ Channel: "a", Unread: 2 }, { Channel: "b", Unread: 1 }] && recent.Unread == 3);
recent.Seen("a"); for (int i = 0; i < 20; i++) recent.Add("x" + i, "X");
Check("discord recent is short", recent.Talks.Count == 8 && recent.Talks[0].Channel == "x19");
Check("discord text channels", DiscordChannels.Text(J("{\"channels\":[{\"id\":\"1\",\"name\":\"a\",\"type\":0},{\"id\":\"2\",\"name\":\"b\",\"type\":2},{\"id\":\"3\",\"name\":\"n\",\"type\":5}]}")).Count == 2);

// Кнопка мікрофона
static byte[] MicReport(bool full, bool down, bool muted) { var r = new byte[78]; r[0] = (byte)(full ? 0x31 : 0x01); int at = full ? 11 : 10; r[at] = (byte)(down ? 4 : 0); r[at + 44] = (byte)(muted ? 4 : 0); return r; }
string Mic(bool bluetooth, params (bool Down, bool Muted, int Ms)[] steps) { var b = new MicButton(); return string.Join(",", steps.Select(s => b.Update(MicReport(bluetooth, s.Down, s.Muted), bluetooth, Ms(s.Ms), out var m) ? m?.ToString() ?? "press" : null).OfType<string>()); }
Check("mic button follows the controller", Mic(false, (false, false, 0), (true, false, 10), (true, true, 50), (false, true, 100), (false, true, 250), (false, true, 500)) == "True");
Check("mic button turns it back on", Mic(false, (false, true, 0), (true, false, 10), (false, false, 250)) == "False");
Check("mic button without own state", Mic(true, (false, false, 0), (true, false, 10), (false, false, 250), (true, false, 900), (true, false, 1200)) == "press,press");
Check("mic button in a short report", !new MicButton().Update(new byte[78].Select((b, i) => (byte)(i == 0 ? 1 : 4)).ToArray(), true, Ms(0), out _));
// Звук геймпада
static byte[] Jack(byte state) { var r = new byte[64]; r[0] = 1; r[54] = state; return r; }
Check("pad sound state", DualSenseAudio.Parse(Jack(0x08)) == (false, false) && DualSenseAudio.Parse(Jack(0x0B)) == (true, false) && DualSenseAudio.Parse(Jack(0x0C)) == (false, true));
Check("pad sound state unknown", DualSenseAudio.Parse(new byte[64]) is null && DualSenseAudio.Parse([1, 0]) is null && DualSenseAudio.Parse([]) is null);
var speak = DualSenseAudio.Command(true, false, 64); var quiet = DualSenseAudio.Command(false, false, 48); var phones = DualSenseAudio.Command(true, true, 64);
Check("pad speaker on", speak.Length == 64 && speak[0] == 2 && speak[8] == 0x31 && speak[6] > 0);
Check("pad headphones keep the built-in microphone", phones[1] == 0x80 && phones[2] == 0 && phones[8] == 0x01);
Check("pad speaker off", quiet.Length == 48 && quiet[1] == 0x80 && quiet[8] == 0);
Check("pad sound leaves rumble, triggers and lights alone", (speak[1] & 0x0F) == 0 && (speak[2] & 0x7F) == 0 && (quiet[1] & 0x0F) == 0 && quiet[2] == 0);
Check("pad command survives an unknown length", DualSenseAudio.Command(true, false, 0).Length == 48);
Check("pad address", DualSenseAudio.Address([9, 0xF6, 0xE5, 0xD4, 0xC3, 0xB2, 0xA1, 8]) == 0xA1B2C3D4E5F6 && DualSenseAudio.Address(new byte[20]) is null && DualSenseAudio.Address([9, 0, 0, 0, 0, 0, 0]) is null && DualSenseAudio.Address([9, 1]) is null);
var hum = Enumerable.Range(0, 4800).Select(i => (float)(0.2 * Math.Sin(2 * Math.PI * 1000 * i / 48000))).ToArray();
Check("tone heard", Math.Abs(DualSenseAudio.Tone(hum, 1000, 48000) - 0.2) < 0.001 && DualSenseAudio.Tone(hum, 1500, 48000) < 0.001 && DualSenseAudio.Tone([], 1000, 48000) == 0);
Check("voice level", DualSenseAudio.Level(0) == 0 && DualSenseAudio.Level(1) == 100 && DualSenseAudio.Level(0.0001) == 0 && DualSenseAudio.Level(0.0316) is >= 49 and <= 51);
var idle = new PadNews(); var held = new PadNews(); held.Used(Sec(100), true);
Check("pad message waits for the first press", !idle.Ready(Sec(5)) && !idle.Used(Sec(6), false) && idle.Used(Sec(7), true) && !idle.Used(Sec(8), true));
Check("pad message at once while the pad is used", held.Ready(Sec(130)) && !held.Used(Sec(131), true) && !held.Ready(Sec(300)));
held.Gone();
Check("pad message is dropped with the cable", !held.Used(Sec(301), true));
var guard = new OutputGuard(null); string[] both = ["tv", "pad"];
Check("output unknown: leave it", guard.Update("pad", "pad", both, true) is null);
Check("output elsewhere: remember", guard.Update("tv", "pad", both, true) is null && guard.Keep == "tv");
Check("output taken by the pad: return", guard.Update("pad", "pad", both, true) == "tv");
Check("output chosen later: leave it", guard.Update("pad", "pad", both, false) is null && guard.Keep == "tv");
Check("output gone: leave it", guard.Update("pad", "pad", ["pad"], true) is null && guard.Update(null, "pad", both, true) is null);
Check("output from the last run", new OutputGuard("tv").Update("pad", "pad", both, true) == "tv");

// Заставка запуску
static IntroClock Play(double seconds, double? ready = null, double? press = null)
{
    var c = new IntroClock();
    for (int i = 0; i < Math.Round(seconds * 100); i++)
    {
        if (ready is { } r && i == (int)Math.Round(r * 100)) c.Arrived();
        if (press is { } p && i == (int)Math.Round(p * 100)) c.Press();
        c.Step(0.01);
    }
    return c;
}
Check("intro plays to the end when the library is quick", Play(2, 0.3) is { Holds: true } && Play(2.2, 0.3) is { Holds: false, Done: false } && Play(3.2, 0.3) is { Done: true, Home: 1 });
Check("intro waits for a slow library", Play(8.9, 9) is { Holds: true, Message: 1 } && Play(9.1, 9) is { Holds: false } && Play(3.9) is { Message: 0 });
Check("intro gives up", Play(19.9).Holds && !Play(20.1).Holds);
Check("intro skipped when ready", Play(1.1, 0.5, 1) is { Holds: false, Cut: not null, End: null } && Play(1.7, 0.5, 1).Done);
Check("intro skipped as soon as ready", Play(2.9, 3, 1) is { Holds: true } && Play(3.1, 3, 1) is { Holds: false, Cut: not null });
Check("intro lets go of a long wait", Play(5.1, null, 5) is { Holds: false, Cut: not null });
Check("intro press after the end changes nothing", Play(2.6, 0.3, 2.4) is { Cut: null, End: not null });
var sparks = Spark.Lay((x, y) => y < 128 ? 0 : 2);
Check("intro sparks all land before the end", sparks.Count > 5000 && sparks.All(s => s.At < IntroClock.Least && s.At > 0.5 && s.Sits(IntroClock.Least, 0) && s.Fly(IntroClock.Least, 0) is null));
Check("intro sparks all leave", sparks.All(s => !s.Sits(3, 0.31) && s.Fly(3, 0.95) is null && s.Fly(3, s.Out + 0.1) is not null));
Check("intro sparks land without a jump", sparks.All(s => s.Fly(s.At - 0.001, 0) is { Near: > 0.99, Opacity: > 0.99 }));
Check("intro sparks leave no gaps", Spark.Step / Math.Sqrt(3) < Spark.Radius);

Console.WriteLine($"{total - failed}/{total} пройдено");
return failed == 0 ? 0 : 1;
