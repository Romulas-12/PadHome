using System.IO;
using System.Runtime.InteropServices;

namespace PadHome;

internal enum Gadget { Pad, Mouse, Bluetooth }
internal sealed record Battery(Gadget Kind, string Name, int Percent, bool Charging);

/// <summary>
/// Заряд бездротових пристроїв. DualSense повідомляє його сам, миші ROG питаємо через приймач Omni,
/// решту Bluetooth-пристроїв беремо з Windows. Пристрій, що заряду не повідомляє, не показуємо.
/// </summary>
internal static class Batteries
{
    private static volatile Battery? _pad;
    private static volatile Battery[] _others = [];
    private static int _busy;
    private static long _readAt = long.MinValue / 2;

    public static event Action? Changed;
    public static IEnumerable<Battery> All => _pad is { } pad ? _others.Prepend(pad) : _others;

    /// <summary>З потоку геймпада, на кожен звіт.</summary>
    public static void SetPad((int Percent, bool Charging)? state)
    {
        var next = state is { } s ? new Battery(Gadget.Pad, "DualSense", s.Percent, s.Charging) : null;
        if (next == _pad) return;
        _pad = next;
        Changed?.Invoke();
    }

    /// <summary>Перечитує у фоні, але не частіше ніж раз на 20 секунд: кожен запит будить радіо миші.</summary>
    public static void Refresh()
    {
        if (Environment.TickCount64 - Interlocked.Read(ref _readAt) < 20_000 || Interlocked.Exchange(ref _busy, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                var found = new List<Battery>();
                if (RogMouse() is { } mouse) found.Add(mouse);
                found.AddRange(Bluetooth());
                bool same = _others.SequenceEqual(found);
                _others = [.. found];
                if (!same) Changed?.Invoke();
            }
            catch (Exception ex) { Log.Write($"Заряд: {ex.Message}"); }
            finally { Interlocked.Exchange(ref _readAt, Environment.TickCount64); Interlocked.Exchange(ref _busy, 0); }
        });
    }

    // ---------- миші ROG через приймач Omni ----------

    private static Battery? RogMouse()
    {
        foreach (var path in Native.FindHid(0x0B05, 0x1ACE, 0xFF01))
        {
            using var stream = Native.OpenShared(path, write: true);
            if (stream is null) continue;
            using var stop = new CancellationTokenSource(1500);
            try
            {
                var question = new byte[64];
                RogMouseReport.Question.CopyTo(question, 0);
                stream.WriteAsync(question, stop.Token).AsTask().GetAwaiter().GetResult();
                var answer = new byte[64];
                while (true)   // між запитом і відповіддю можуть прийти сторонні звіти
                {
                    int n = stream.ReadAsync(answer, stop.Token).AsTask().GetAwaiter().GetResult();
                    if (n == 0) break;
                    if (RogMouseReport.Parse(answer.AsSpan(0, n)) is { } state) return state.Percent > 0 ? new(Gadget.Mouse, "ROG", state.Percent, state.Charging) : null;   // 0: миша спить
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException) { }
        }
        return null;
    }

    // ---------- те, що знає Windows ----------

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public int Id; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, int length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out int device, string id, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_PropertyW(int device, ref PropertyKey key, out uint type, [Out] byte[] buffer, ref int size, uint flags);

    private static List<Battery> Bluetooth()
    {
        var result = new List<Battery>();
        foreach (var kind in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE", "BTHHFENUM" })
        {
            const uint presentOfKind = 0x1 | 0x100;
            if (CM_Get_Device_ID_List_SizeW(out int length, kind, presentOfKind) != 0 || length < 2) continue;
            var ids = new char[length];
            if (CM_Get_Device_ID_ListW(kind, ids, length, presentOfKind) != 0) continue;
            foreach (var id in new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (CM_Locate_DevNodeW(out int device, id, 0) != 0) continue;
                if (Property(device, new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2) is not { Length: > 0 } level || level[0] is 0 or > 100) continue;
                var name = Property(device, new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14) is { } text ? System.Text.Encoding.Unicode.GetString(text).TrimEnd('\0') : id;
                if (result.All(b => b.Name != name)) result.Add(new(Gadget.Bluetooth, name, level[0], false));
            }
        }
        return result;
    }

    private static byte[]? Property(int device, Guid format, int id)
    {
        var key = new PropertyKey { Format = format, Id = id };
        var buffer = new byte[512];
        int size = buffer.Length;
        return CM_Get_DevNode_PropertyW(device, ref key, out _, buffer, ref size, 0) == 0 ? buffer[..size] : null;
    }
}
