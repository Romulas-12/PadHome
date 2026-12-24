using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PadHome;

public sealed class DiscordException(int code, string message) : Exception($"{code}: {message}") { public int Code => code; }

/// <summary>З'єднання із запущеним Discord через локальний канал. Кадр: код дії, довжина (по 4 байти), далі JSON.</summary>
public sealed class DiscordRpc : IDisposable
{
    private const int Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4, MaxFrame = 16_000_000;
    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _waiting = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Exception> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>З фонового потоку, по черзі.</summary>
    public event Action<string, JsonNode?>? Event;
    /// <summary>Завершується, коли з'єднання обірвалося.</summary>
    public Task<Exception> Closed => _closed.Task;

    private DiscordRpc(NamedPipeClientStream pipe) => _pipe = pipe;

    /// <returns>null, якщо Discord цього користувача не запущено.</returns>
    public static async Task<DiscordRpc?> Connect(string application)
    {
        // Дивимося, чи канал є, замість чекати на нього: чекання навантажує процесор.
        var names = Directory.EnumerateFiles(@"\\.\pipe\").Select(Path.GetFileName).Where(n => n is { Length: 13 } && n.StartsWith("discord-ipc-", StringComparison.Ordinal)).Order().ToList();
        foreach (var name in names)
        {
            var pipe = new NamedPipeClientStream(".", name!, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await pipe.ConnectAsync(500); }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { pipe.Dispose(); continue; }
            // На ПК може бути ще один користувач зі своїм Discord.
            if (!IsMine(pipe)) { pipe.Dispose(); continue; }
            var rpc = new DiscordRpc(pipe);
            _ = rpc.Read();
            try
            {
                await rpc.Send(Handshake, new JsonObject { ["v"] = 1, ["client_id"] = application });
                await rpc._ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
                return rpc;
            }
            catch { rpc.Dispose(); throw; }
        }
        return null;
    }

    private static bool IsMine(NamedPipeClientStream pipe)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint id)) return false;
        try { using var server = Process.GetProcessById((int)id); using var me = Process.GetCurrentProcess(); return server.SessionId == me.SessionId; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint process);

    /// <returns>Поле data відповіді. Кидає DiscordException, якщо Discord відмовив, TimeoutException або IOException.</returns>
    public async Task<JsonNode?> Call(string command, JsonObject? args = null, string? evt = null, int seconds = 10)
    {
        string nonce = Guid.NewGuid().ToString();
        var answer = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[nonce] = answer;
        try
        {
            if (Closed.IsCompleted) throw new IOException("Discord від'єднався");
            var message = new JsonObject { ["cmd"] = command, ["args"] = args ?? [], ["nonce"] = nonce };
            if (evt is not null) message["evt"] = evt;
            await Send(Frame, message);
            return await answer.Task.WaitAsync(TimeSpan.FromSeconds(seconds));
        }
        catch (ObjectDisposedException) { throw new IOException("Discord від'єднався"); }
        finally { _waiting.TryRemove(nonce, out _); }
    }

    private Task Send(int op, JsonNode message) => Send(op, JsonSerializer.SerializeToUtf8Bytes(message));

    private async Task Send(int op, byte[] body)
    {
        var data = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data, op);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), body.Length);
        body.CopyTo(data, 8);
        await _write.WaitAsync();
        try { await _pipe.WriteAsync(data); }
        finally { _write.Release(); }
    }

    private async Task Read()
    {
        try
        {
            var head = new byte[8];
            while (true)
            {
                await _pipe.ReadExactlyAsync(head).ConfigureAwait(false);
                int op = BinaryPrimitives.ReadInt32LittleEndian(head), length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4));
                if (length is < 0 or > MaxFrame) throw new InvalidDataException($"кадр на {length} байтів");
                var body = new byte[length];
                await _pipe.ReadExactlyAsync(body).ConfigureAwait(false);
                if (op == Ping) { await Send(Pong, body).ConfigureAwait(false); continue; }
                if (op is not (Frame or Close)) continue;
                var json = JsonNode.Parse(body);
                if (op == Close) throw new DiscordException((int?)json?["code"] ?? 0, (string?)json?["message"] ?? "Discord закрив з'єднання");
                Handle(json);
            }
        }
        catch (Exception ex)
        {
            var why = ex as DiscordException ?? (Exception)new IOException("Discord від'єднався", ex);
            _closed.TrySetResult(why);
            _ready.TrySetException(why);
            foreach (var w in _waiting.Values) w.TrySetException(why);
        }
    }

    private void Handle(JsonNode? json)
    {
        string? evt = (string?)json?["evt"], nonce = (string?)json?["nonce"];
        var data = json?["data"];
        if (nonce is not null)
        {
            if (!_waiting.TryGetValue(nonce, out var answer)) return;
            if (evt == "ERROR") answer.TrySetException(new DiscordException((int?)data?["code"] ?? 0, (string?)data?["message"] ?? "помилка без опису"));
            else answer.TrySetResult(data);
        }
        else if (evt == "READY") _ready.TrySetResult();
        else if (evt is not null) Event?.Invoke(evt, data);
    }

    public void Dispose() => _pipe.Dispose();
}
