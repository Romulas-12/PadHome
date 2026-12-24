using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace PadHome;

/// <summary>
/// Входи в магазини, за бажанням користувача. На диску лежать профіль браузера (його шифрує Windows) і список ігор; токенів і паролів PadHome не записує.
/// Стан міняється лише в потоці інтерфейсу.
/// </summary>
internal static class Accounts
{
    public sealed class State
    {
        public bool SignedIn { get; set; }
        /// <summary>Магазин сам завершив вхід; список лишається з минулого разу.</summary>
        public bool Expired { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public List<OwnedGame> Games { get; set; } = [];
        internal bool Busy;
        internal string Error = "";
    }

    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "accounts");
    private static readonly Dictionary<string, State> States = [];

    public static event Action? Changed;

    /// <summary>Підключені магазини, які вміють показати акаунт.</summary>
    public static IEnumerable<IAccountStore> Available => Stores.Active.OfType<IAccountStore>();

    public static string Folder(IStore store) => Path.Combine(Root, store.Id);
    private static string Profile(IStore store) => Path.Combine(Folder(store), "web");
    private static string FileOf(IStore store) => Path.Combine(Folder(store), "games.json");

    public static State Of(IStore store)
    {
        if (States.TryGetValue(store.Id, out var state)) return state;
        try { state = JsonSerializer.Deserialize<State>(File.ReadAllText(FileOf(store))); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return States[store.Id] = state ?? new();
    }

    private static void Save(IStore store)
    {
        try { Directory.CreateDirectory(Folder(store)); File.WriteAllText(FileOf(store), JsonSerializer.Serialize(Of(store))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"{store.Name}, список ігор не збережено: {ex.Message}"); }
    }

    public static bool IsOn(IStore store, StoreOption option) => option.Default != Settings.Current.StoreOptions.Contains($"{store.Id}:{option.Key}");
    public static void Toggle(IStore store, StoreOption option)
    {
        var key = $"{store.Id}:{option.Key}";
        if (!Settings.Current.StoreOptions.Remove(key)) Settings.Current.StoreOptions.Add(key);
        Settings.Current.Save();
        Changed?.Invoke();
    }

    /// <summary>Ігри акаунта з урахуванням налаштувань, готові до показу.</summary>
    public static List<Game> Games() => [.. Available.SelectMany(store =>
    {
        var hidden = store.Options.Where(o => !IsOn(store, o)).Select(o => o.Key).ToHashSet();
        return Of(store).Games.Where(g => !hidden.Contains(g.Kind)).Select(store.Available);
    })];

    public static async void SignIn(IAccountStore store)
    {
        if (Of(store).Busy) return;
        try
        {
            if (await SignInWindow.Show(store, Profile(store)) is not { } browser) return;
            await browser.KeepSession();
            var state = Of(store);
            (state.SignedIn, state.Expired, state.Error) = (true, false, "");
            Log.Write($"{store.Name}: вхід виконано");
            Save(store);
            Changed?.Invoke();
            Refresh(store, browser);   // у тому ж браузері: вхід у ньому точно діє
        }
        catch (Exception ex) { Fail(store, ex); }
    }

    /// <summary>Стирає вхід і список ігор із цього ПК.</summary>
    public static async void SignOut(IAccountStore store)
    {
        States[store.Id] = new();
        try
        {
            using (var browser = await Browser.Open(Profile(store))) await browser.Web.Profile.ClearBrowsingDataAsync();
            File.Delete(FileOf(store));
            if (Directory.Exists(Covers.Folder(store.Id))) Directory.Delete(Covers.Folder(store.Id), true);
            Log.Write($"{store.Name}: вихід");
        }
        catch (Exception ex) { Fail(store, ex); }
        Changed?.Invoke();
    }

    public static async void Refresh(IAccountStore store, Browser? signedIn = null)
    {
        var state = Of(store);
        if (!state.SignedIn || state.Busy) { signedIn?.Dispose(); return; }
        (state.Busy, state.Error) = (true, "");
        Changed?.Invoke();
        try
        {
            using var browser = signedIn ?? await Browser.Open(Profile(store));
            var games = await store.Fetch(browser);
            if (Of(store) != state) return;   // поки чекали, користувач вийшов
            state.Expired = games is null;
            if (games is not null) (state.Games, state.UpdatedAt) = (games, DateTime.Now);
            if (games is not null) await browser.KeepSession();
            Log.Write(games is null ? $"{store.Name}: вхід більше не діє, сторінка {browser.Address?.Host}{browser.Address?.AbsolutePath}" : $"{store.Name}: ігор на акаунті {games.Count}");
            Save(store);
        }
        catch (Exception ex) { Fail(store, ex); }
        finally { state.Busy = false; Changed?.Invoke(); }
    }

    /// <summary>Нові покупки з'являються самі: раз на пів доби, а коли відкривають усі ігри, то частіше.</summary>
    public static void RefreshOld() => RefreshOld(TimeSpan.FromHours(12));
    public static void RefreshOld(TimeSpan age)
    {
        foreach (var store in Available) if (Of(store) is { Expired: false } s && (s.UpdatedAt is null || DateTime.Now - s.UpdatedAt > age)) Refresh(store);
    }

    private static void Fail(IStore store, Exception ex)
    {
        // Адреси запитів містять токен: у журнал іде лише вид помилки.
        Log.Write($"{store.Name}, акаунт: {ex.GetType().Name} {(ex is HttpRequestException http ? http.StatusCode : ex is HttpRequestException or TaskCanceledException ? "" : ex.Message)}");
        Of(store).Error = ex is Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException ? Lang.T("На ПК нема Microsoft Edge WebView2", "Microsoft Edge WebView2 is missing") : Lang.T("Магазин не відповідає, спробуйте пізніше", "The store is not responding, try again later");
        Changed?.Invoke();
    }
}
