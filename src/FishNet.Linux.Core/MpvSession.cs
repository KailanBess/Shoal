using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace FishNet.Linux.Core;

public sealed record PlaybackSnapshot(double? Position, double? Duration, bool? Paused, bool? Ended, bool? Idle, string? Error);
public sealed record AudioDevice(string Name, string Description);

// mpv's IPC is local and powerful. The socket is in a new private directory,
// no network listener is opened, and only fixed typed commands leave this adapter.
public sealed class MpvSession : IAsyncDisposable
{
    private Process? process;
    private Socket? socket;
    private NetworkStream? stream;
    private string? directory;
    private readonly SemaphoreSlim commands = new(1, 1);
    private readonly SemaphoreSlim startup = new(1, 1);
    private long request;
    private string? playbackError;
    private readonly bool nullOutputs;
    private bool disposed;
    private readonly byte[] readBuffer = new byte[8192];
    private int readOffset, readCount;
    private sealed class CommandError(string message) : IOException(message);
    public MpvSession(bool nullOutputs = false) => this.nullOutputs = nullOutputs;
    public bool Started => process != null && !process.HasExited && socket?.Connected == true;

    public static ProcessStartInfo StartInfo(string socketPath, bool nullOutputs = false)
    {
        if (!Path.IsPathFullyQualified(socketPath) || Encoding.UTF8.GetByteCount(socketPath) >= 100) throw new IOException("The local player socket path is invalid or too long.");
        var start = new ProcessStartInfo("/usr/bin/mpv") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (string arg in new[] { "--no-config", "--load-scripts=no", "--ytdl=no", "--access-references=no", "--autoload-files=no", "--idle=yes", "--keep-open=yes", "--force-window=immediate", "--no-terminal", "--title=FishNet Player", "--input-ipc-server=" + socketPath }) start.ArgumentList.Add(arg);
        if (nullOutputs) { start.ArgumentList.Add("--ao=null"); start.ArgumentList.Add("--vo=null"); }
        return start;
    }
    private static async Task Drain(StreamReader reader)
    {
        var buffer = new char[1024];
        try { while (await reader.ReadAsync(buffer) != 0) { } } catch (IOException) { } catch (ObjectDisposedException) { }
    }
    public async Task Start(CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await startup.WaitAsync(token);
        try
        {
            if (Started) return;
            await CloseProcess();
            if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("The native FishNet player adapter requires Linux.");
            directory = Path.Combine("/tmp", "fn-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(directory) || File.Exists(directory)) throw new IOException("Player runtime path already exists.");
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            string path = Path.Combine(directory, "player.sock");
            try
            {
                process = Process.Start(StartInfo(path, nullOutputs)) ?? throw new IOException("The mpv player could not start.");
                _ = Drain(process.StandardError); _ = Drain(process.StandardOutput);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(10));
                while (true)
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    if (process.HasExited) throw new IOException("The native player exited during startup. Check that the mpv package and display/audio session are available.");
                    socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    try { await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), timeout.Token); break; }
                    catch (SocketException) { socket.Dispose(); socket = null; await Task.Delay(50, timeout.Token); }
                }
                stream = new NetworkStream(socket, false); playbackError = null;
            }
            catch { await CloseProcess(); throw; }
        }
        finally { startup.Release(); }
    }
    private async Task<JsonElement> Command(object[] arguments, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await commands.WaitAsync(timeout.Token);
        try
        {
            if (!Started || stream == null) throw new IOException("The native player is not connected. Open media to start it again.");
            long id = Interlocked.Increment(ref request);
            byte[] message = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { command = arguments, request_id = id }) + "\n");
            await stream.WriteAsync(message, timeout.Token);
            int events = 0;
            while (++events <= 1000)
            {
                byte[] line = await Line(stream, timeout.Token);
                using var response = JsonDocument.Parse(line);
                if (response.RootElement.TryGetProperty("event", out var kind))
                {
                    if (kind.GetString() == "start-file") playbackError = null;
                    if (kind.GetString() == "end-file" && response.RootElement.TryGetProperty("reason", out var reason) && reason.GetString() == "error")
                        playbackError = response.RootElement.TryGetProperty("file_error", out var detail) ? detail.GetString() : response.RootElement.TryGetProperty("error", out detail) ? detail.GetString() : "Decoder failed; error detail unavailable.";
                }
                if (!response.RootElement.TryGetProperty("request_id", out var observed) || !observed.TryGetInt64(out long got) || got != id) continue;
                if (!response.RootElement.TryGetProperty("error", out var result) || result.GetString() != "success")
                    throw new CommandError("Native player command failed: " + (result.ValueKind == JsonValueKind.String ? result.GetString() : "unknown response"));
                return response.RootElement.TryGetProperty("data", out var data) ? data.Clone() : JsonSerializer.SerializeToElement<object?>(null);
            }
            throw new IOException("Native player event limit exceeded.");
        }
        catch (Exception e) when (e is not CommandError && (e is IOException or SocketException or JsonException or OperationCanceledException))
        { socket?.Dispose(); socket = null; throw new IOException("The native player connection stopped or timed out. Reopen media to reconnect.", e); }
        finally { commands.Release(); }
    }
    private async Task<byte[]> Line(Stream input, CancellationToken token)
    {
        // Bounded messages; no unbounded ReadLine allocation from the local peer.
        using var line = new MemoryStream();
        while (line.Length < 1024 * 1024)
        {
            if (readOffset >= readCount)
            { readCount = await input.ReadAsync(readBuffer, token); readOffset = 0; if (readCount == 0) throw new IOException("The native player closed its connection."); }
            int newline = Array.IndexOf(readBuffer, (byte)10, readOffset, readCount - readOffset);
            int count = (newline >= 0 ? newline : readCount) - readOffset;
            if (line.Length + count > 1024 * 1024) throw new IOException("Native player response exceeds its size limit.");
            line.Write(readBuffer, readOffset, count); readOffset += count;
            if (newline >= 0) { readOffset++; return line.ToArray(); }
        }
        throw new IOException("Native player response exceeds its size limit.");
    }
    public async Task PlayLocal(string path, double position, CancellationToken token = default)
    {
        path = Shoal.Utilities.Core.Paths.Regular(path);
        if (MediaFiles.Kind(path) is not ("Music" or "Videos") || !double.IsFinite(position) || position is < 0 or > 864000) throw new InvalidDataException("Choose supported local audio/video media and a valid resume position.");
        await Start(token); playbackError = null;
        await Command(["set_property", "force-window", "immediate"], token);
        await Command(["loadfile", path, "replace"], token);
        await Command(["set_property", "pause", false], token);
        // Media loading is asynchronous. A saved resume offset is applied only after duration is observed.
        if (position > 0)
        {
            for (int i = 0; i < 50; i++)
            {
                token.ThrowIfCancellationRequested();
                if (await Number("duration", token) is double duration && duration > 0) { await Seek(Math.Min(position, Math.Max(0, duration - 0.1)), token); return; }
                await Task.Delay(100, token);
            }
            throw new IOException("Playback was requested, but resume could not be confirmed because duration remained unavailable.");
        }
    }
    public async Task PlayRadio(string address, CancellationToken token = default)
    { string url = MediaFiles.Https(address).AbsoluteUri; await Start(token); playbackError = null; await Command(["set_property", "force-window", "immediate"], token); await Command(["loadfile", url, "replace"], token); await Command(["set_property", "pause", false], token); }
    public async Task Pause(bool value, CancellationToken token = default) => _ = await Command(["set_property", "pause", value], token);
    public async Task Stop(CancellationToken token = default) { if (Started) { _ = await Command(["stop"], token); _ = await Command(["set_property", "force-window", "no"], token); } }
    public async Task Volume(double value, CancellationToken token = default)
    { if (!double.IsFinite(value) || value is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(value)); _ = await Command(["set_property", "volume", value], token); }
    public async Task Speed(double value, CancellationToken token = default)
    { if (!double.IsFinite(value) || value is < 0.25 or > 3) throw new ArgumentOutOfRangeException(nameof(value)); _ = await Command(["set_property", "speed", value], token); }
    public async Task Seek(double value, CancellationToken token = default)
    { if (!double.IsFinite(value) || value is < 0 or > 864000) throw new ArgumentOutOfRangeException(nameof(value)); _ = await Command(["seek", value, "absolute+exact"], token); }
    public async Task Subtitle(string path, CancellationToken token = default)
    {
        path = Shoal.Utilities.Core.Paths.Regular(path);
        if (Path.GetExtension(path).ToLowerInvariant() is not (".srt" or ".vtt") || new FileInfo(path).Length > 8 * 1024 * 1024) throw new IOException("Choose an SRT/VTT file up to 8 MiB.");
        _ = await Command(["sub-add", path, "select"], token);
    }
    private async Task<double?> Number(string property, CancellationToken token)
    { try { var value = await Command(["get_property", property], token); return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number) ? number : null; } catch (CommandError) { return null; } }
    private async Task<bool?> Boolean(string property, CancellationToken token)
    { try { var value = await Command(["get_property", property], token); return value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null; } catch (CommandError) { return null; } }
    public async Task<PlaybackSnapshot> Snapshot(CancellationToken token = default) => new(await Number("time-pos", token), await Number("duration", token), await Boolean("pause", token), await Boolean("eof-reached", token), await Boolean("idle-active", token), playbackError);
    public async Task<AudioDevice[]> Devices(CancellationToken token = default)
    {
        await Start(token); var response = await Command(["get_property", "audio-device-list"], token);
        if (response.ValueKind != JsonValueKind.Array || response.GetArrayLength() > 200) throw new IOException("Audio output list is unavailable or exceeds its limit.");
        return response.EnumerateArray().Select(e => new AudioDevice(e.GetProperty("name").GetString() ?? "", e.GetProperty("description").GetString() ?? "")).Where(d => d.Name.Length is > 0 and <= 1024 && d.Description.Length <= 2048).ToArray();
    }
    public async Task Output(string name, CancellationToken token = default)
    { if (!(await Devices(token)).Any(d => d.Name == name)) throw new IOException("The selected audio output is no longer available. Refresh outputs or select the system default."); _ = await Command(["set_property", "audio-device", name], token); }
    private async Task CloseProcess()
    {
        stream?.Dispose(); stream = null; socket?.Dispose(); socket = null; readOffset = readCount = 0;
        if (process != null)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(false); // only the adapter-owned decoder process, never unrelated applications
                    using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5)); await process.WaitForExitAsync(wait.Token);
                }
            }
            finally { process.Dispose(); process = null; }
        }
        if (directory != null)
        {
            string socketPath = Path.Combine(directory, "player.sock"); if (File.Exists(socketPath)) File.Delete(socketPath);
            Directory.Delete(directory); directory = null;
        }
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        await startup.WaitAsync();
        try
        {
            if (Started)
            {
                // quit replies may be absent because mpv exits immediately; graceful request first.
                try { await Command(["quit"], CancellationToken.None); } catch (IOException) { }
                if (process is { HasExited: false }) { using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(2)); try { await process.WaitForExitAsync(wait.Token); } catch (OperationCanceledException) { } }
            }
            disposed = true; await CloseProcess();
        }
        finally { startup.Release(); }
    }
}
