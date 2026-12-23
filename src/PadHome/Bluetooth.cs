using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace PadHome;

internal sealed record BluetoothItem(string Id, string Name, bool Connected, ulong Address = 0);

/// <summary>Пристрої Bluetooth самої Windows: додане тут видно в «Параметрах», і навпаки.</summary>
internal static class Bluetooth
{
    // Звичайний Bluetooth і Bluetooth LE.
    private const string Protocols = "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\")";
    private static readonly TimeSpan SearchTime = TimeSpan.FromSeconds(60);

    private static readonly object Gate = new();
    private static readonly Dictionary<string, DeviceInformation> Near = [];
    private static readonly List<string> Order = [];
    private static DeviceWatcher? _watcher;
    private static Timer? _stop;
    private static Radio? _radio;
    private static TaskCompletionSource<bool>? _answer;

    /// <summary>null, доки не прочитано.</summary>
    public static bool? Present { get; private set; }
    public static bool On { get; private set; }
    public static IReadOnlyList<BluetoothItem> Paired { get; private set; } = [];
    public static bool Searching => _watcher is not null;
    /// <summary>Триває з'єднання або видалення.</summary>
    public static bool Busy { get; private set; }
    /// <summary>Що сталося чи що зробити користувачеві.</summary>
    public static string Status { get; private set; } = "";
    /// <summary>Код, який треба звірити з екраном пристрою.</summary>
    public static string? Code { get; private set; }

    /// <summary>Не з потоку інтерфейсу.</summary>
    public static event Action? Changed;

    public static IReadOnlyList<BluetoothItem> Found
    {
        get { lock (Gate) return [.. Order.Select(id => Near[id]).Where(d => d.Name.Length > 0 && !d.Pairing.IsPaired).Select(d => new BluetoothItem(d.Id, d.Name, false)).DistinctBy(d => d.Name + Address(d.Id))]; }
    }

    // Ідентифікатор закінчується адресою пристрою; той самий пристрій може озватися обома протоколами.
    private static string Address(string id) => id[(id.LastIndexOf('-') + 1)..];

    public static void Refresh() => Run(ReadAsync);

    private static async Task ReadAsync()
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync();
        _radio = adapter is null ? null : await adapter.GetRadioAsync();
        Present = _radio is not null;
        On = _radio?.State == RadioState.On;
        var found = new List<BluetoothItem>();
        await ForPaired((id, name, connected, address, _) => { found.Add(new(id, name.Length > 0 ? name : "Bluetooth", connected, address)); return Task.CompletedTask; });
        // Пристрій з обома протоколами має два записи з однією адресою.
        Paired = [.. found.OrderByDescending(d => d.Connected).DistinctBy(d => d.Address).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Готові переліки Windows. Власний запит за протоколами чекав би на пошук довкола, десятки секунд.</summary>
    private static async Task ForPaired(Func<string, string, bool, ulong, DeviceInformationPairing, Task> act)
    {
        foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)))
        {
            using var b = await BluetoothDevice.FromIdAsync(d.Id);
            if (b is not null) await act(d.Id, b.Name, b.ConnectionStatus == BluetoothConnectionStatus.Connected, b.BluetoothAddress, b.DeviceInformation.Pairing);
        }
        foreach (var d in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)))
        {
            using var b = await BluetoothLEDevice.FromIdAsync(d.Id);
            if (b is not null) await act(d.Id, b.Name, b.ConnectionStatus == BluetoothConnectionStatus.Connected, b.BluetoothAddress, b.DeviceInformation.Pairing);
        }
    }

    public static void TurnOn() => Run(async () =>
    {
        if (_radio is { } radio && await radio.SetStateAsync(RadioState.On) != RadioAccessStatus.Allowed) Status = Lang.T("Windows не дозволила ввімкнути Bluetooth", "Windows did not allow turning Bluetooth on");
        await ReadAsync();
    });

    /// <summary>Пошук заважає вже під'єднаним пристроям, тому триває не довше хвилини.</summary>
    public static void Search()
    {
        StopSearch();
        Status = "";
        lock (Gate) { Near.Clear(); Order.Clear(); }
        try
        {
            var watcher = DeviceInformation.CreateWatcher($"{Protocols} AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#False", [], DeviceInformationKind.AssociationEndpoint);
            watcher.Added += (_, d) => { lock (Gate) { if (Near.TryAdd(d.Id, d)) Order.Add(d.Id); } Changed?.Invoke(); };
            watcher.Updated += (_, u) => { lock (Gate) if (Near.TryGetValue(u.Id, out var d)) d.Update(u); Changed?.Invoke(); };   // назва часто приходить пізніше
            watcher.Removed += (_, u) => { lock (Gate) if (Near.Remove(u.Id)) Order.Remove(u.Id); Changed?.Invoke(); };
            watcher.Start();
            _watcher = watcher;
            _stop = new Timer(_ => StopSearch(), null, SearchTime, Timeout.InfiniteTimeSpan);
        }
        catch (Exception ex) { Log.Write($"Bluetooth: {ex.Message}"); Status = ex.Message; }
        Changed?.Invoke();
    }

    public static void StopSearch()
    {
        _stop?.Dispose();
        _stop = null;
        if (Interlocked.Exchange(ref _watcher, null) is not { } watcher) return;
        try { if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop(); }
        catch (Exception ex) { Log.Write($"Bluetooth: {ex.Message}"); }
        Changed?.Invoke();
    }

    public static void Pair(string id)
    {
        DeviceInformation? device;
        lock (Gate) Near.TryGetValue(id, out device);
        if (device is null || Busy) return;
        Status = $"{Lang.T("Додаю", "Adding")}: {device.Name}";
        Run(async () =>
        {
            var custom = device.Pairing.Custom;
            custom.PairingRequested += OnRequest;
            try
            {
                var result = await custom.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.DisplayPin | DevicePairingKinds.ConfirmPinMatch);
                bool ok = result.Status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired;
                Log.Write($"Bluetooth, додати: {result.Status}");
                Status = ok ? $"{Lang.T("Додано", "Added")}: {device.Name}" : $"{device.Name}: {Lang.T("не вдалося додати. Увімкніть на пристрої режим з'єднання й спробуйте ще раз", "could not be added. Put the device in pairing mode and try again")}";
                if (ok) lock (Gate) if (Near.Remove(id)) Order.Remove(id);
            }
            finally { custom.PairingRequested -= OnRequest; Code = null; _answer = null; }
            await ReadAsync();
        }, true);
    }

    private static async void OnRequest(DeviceInformationCustomPairing sender, DevicePairingRequestedEventArgs args)
    {
        switch (args.PairingKind)
        {
            case DevicePairingKinds.ConfirmOnly: args.Accept(); break;
            case DevicePairingKinds.DisplayPin:
                Status = $"{Lang.T("Наберіть на пристрої код", "Type this code on the device")}: {args.Pin}";
                args.Accept();
                Changed?.Invoke();
                break;
            case DevicePairingKinds.ConfirmPinMatch:
                using (var wait = args.GetDeferral())
                {
                    var answer = _answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    Code = args.Pin;
                    Status = Lang.T("Звірте код з екраном пристрою", "Compare the code with the one on the device");
                    Changed?.Invoke();
                    if (await Task.WhenAny(answer.Task, Task.Delay(30_000)) == answer.Task && answer.Task.Result) args.Accept();
                    Code = null;
                    wait.Complete();
                }
                break;
        }
    }

    public static void Answer(bool same) => _answer?.TrySetResult(same);

    public static void Remove(BluetoothItem item)
    {
        if (Busy) return;
        Status = $"{Lang.T("Видаляю", "Removing")}: {item.Name}";
        Run(async () =>
        {
            bool ok = true;
            await ForPaired(async (_, _, _, address, pairing) =>
            {
                if (address != item.Address) return;
                var status = (await pairing.UnpairAsync()).Status;
                Log.Write($"Bluetooth, видалити: {status}");
                ok &= status is DeviceUnpairingResultStatus.Unpaired or DeviceUnpairingResultStatus.AlreadyUnpaired;
            });
            Status = ok ? $"{Lang.T("Видалено", "Removed")}: {item.Name}" : $"{item.Name}: {Lang.T("Windows не змогла видалити", "Windows could not remove it")}";
            await ReadAsync();
        }, true);
    }

    public static void ClearStatus() => Status = "";

    private static async void Run(Func<Task> work, bool busy = false)
    {
        if (busy) { Busy = true; Changed?.Invoke(); }
        try { await Task.Run(work); }
        catch (Exception ex) { Log.Write($"Bluetooth: {ex.Message}"); Status = Lang.T("Bluetooth не відповідає", "Bluetooth is not responding"); Present ??= false; }
        if (busy) Busy = false;
        Changed?.Invoke();
    }
}
