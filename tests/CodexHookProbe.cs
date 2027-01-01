#:property TargetFramework=net10.0-windows
#:property PublishAot=false
#:property UseAppHost=true
#:property Nullable=enable

// Standalone validation only. No Codex calls, settings writes or message logging.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

const string PipeName = "WindowsTopBar.CodexHookProbe";
string[] events = ["UserPromptSubmit", "Stop", "Interrupt", "SessionEnd"];
string executable = Environment.ProcessPath!;
if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Publish the probe first and run CodexHookProbe.exe.");
    return 1;
}

if (args is ["--config"])
{
    var command = SenderCommand(executable);
    var hooks = events.ToDictionary(name => name, name => new[] { new
    {
        hooks = new[] { new
        {
            type = "command", command,
            timeout = 2, @async = name != "SessionEnd"
        } }
    } });
    Console.WriteLine(JsonSerializer.Serialize(new { hooks }, new JsonSerializerOptions { WriteIndented = true }));
}
else if (args is ["--send"] or ["--send", _])
{
    // Stay silent even if the listener has exited. Never send the original JSON.
    try
    {
        using var input = JsonDocument.Parse(Console.OpenStandardInput());
        var signal = Extract(input.RootElement);
        if (signal != null)
        {
            using var pipe = new NamedPipeClientStream(".", args.Length == 2 ? args[1] : PipeName,
                PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(150);
            pipe.Write(JsonSerializer.SerializeToUtf8Bytes(signal));
        }
    }
    catch (Exception ex) when (ex is JsonException or IOException or TimeoutException or UnauthorizedAccessException)
    {
        if (args.Length == 2)
        {
            Console.Error.WriteLine($"Test sender: {ex.GetType().Name} ({ex.HResult:X})");
            return 1;
        }
    }
    Console.WriteLine("{}");
}
else if (args is ["--listen"])
{
    try { await Listen(); }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine("Cannot open the local pipe. Check permissions and other probe listeners.");
        return 1;
    }
}
else if (args is ["--self-test"])
{
    try { await Check(); }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}
else
{
    Console.Error.WriteLine("Use the published executable with --self-test, --listen or --config.");
    return 1;
}
return 0;

static string SenderCommand(string path)
{
    // A quoted executable alone is a string expression in PowerShell. Use a
    // shared cmd/PowerShell command for simple paths and PowerShell syntax otherwise.
    if (path.All(c => char.IsAsciiLetterOrDigit(c) || @":\._-".Contains(c)))
        return $"{path} --send";
    return $"& '{path.Replace("'", "''")}' --send";
}

async Task Listen()
{
    using var server = CreateServer(PipeName);
    var sessions = new Dictionary<string, int>();
    var turns = new Dictionary<(string, string), int>();
    Console.WriteLine("Waiting for local hooks. Ctrl+C to stop.");
    while (true)
    {
        var signal = await Receive(server, CancellationToken.None);
        if (signal == null) continue;
        sessions.TryAdd(signal.Session, sessions.Count + 1);
        string turn = "-";
        if (signal.Turn != null)
        {
            var key = (signal.Session, signal.Turn);
            turns.TryAdd(key, turns.Count + 1);
            turn = $"T{turns[key]}";
        }
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} S{sessions[signal.Session]} {turn} {signal.Event}");
    }
}

Signal? Extract(JsonElement root)
{
    string? Field(string key) => root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String &&
        field.GetString() is { Length: > 0 and <= 128 } value ? value : null;
    var name = Field("hook_event_name");
    var session = Field("session_id");
    var turn = Field("turn_id");
    if (session == null || name == null || !events.Contains(name) ||
        (turn == null && name != "SessionEnd")) return null;
    return new Signal(name, session, turn);
}

static NamedPipeServerStream CreateServer(string name) => new(name, PipeDirection.In, 1,
    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

async Task<Signal?> Receive(NamedPipeServerStream server, CancellationToken cancellation)
{
    await server.WaitForConnectionAsync(cancellation);
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
    deadline.CancelAfter(1000);
    try
    {
        var buffer = new byte[4096];
        int size = 0, count;
        while (size < buffer.Length &&
            (count = await server.ReadAsync(buffer.AsMemory(size), deadline.Token)) > 0) size += count;
        if (size == buffer.Length) return null;
        var signal = JsonSerializer.Deserialize<Signal>(buffer.AsSpan(0, size));
        return signal != null && events.Contains(signal.Event) && !string.IsNullOrEmpty(signal.Session)
            ? signal : null;
    }
    catch (Exception ex) when (ex is JsonException or IOException or OperationCanceledException) { return null; }
    finally { server.Disconnect(); }
}

async Task Check()
{
    if (SenderCommand(@"D:\test-probe\probe.exe") != @"D:\test-probe\probe.exe --send" ||
        SenderCommand(@"D:\test user's\probe.exe") != @"& 'D:\test user''s\probe.exe' --send")
        throw new Exception("Unexpected Windows hook command.");

    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    var token = deadline.Token;
    var name = $"{PipeName}.{Guid.NewGuid():N}";
    using var server = CreateServer(name);
    foreach (var invalid in new[] { "{}", """{"hook_event_name":"Stop","session_id":"A"}""",
        """{"hook_event_name":"SubagentStop","session_id":"A","turn_id":"1"}""" })
    {
        using var input = JsonDocument.Parse(invalid);
        if (Extract(input.RootElement) != null) throw new Exception("Unexpected signal.");
    }

    async Task Send(Signal signal)
    {
        var start = new ProcessStartInfo(executable, $"--send {name}")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        using var child = Process.Start(start)!;
        await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
        {
            hook_event_name = signal.Event, session_id = signal.Session, turn_id = signal.Turn,
            prompt = "synthetic", last_assistant_message = "synthetic"
        }));
        child.StandardInput.Close();
        await child.WaitForExitAsync(token);
        if (child.ExitCode != 0 || child.StandardOutput.ReadToEnd().Trim() != "{}")
            throw new Exception("Unexpected hook output.");
    }

    Signal[] samples = [new("UserPromptSubmit", "A", "1"), new("UserPromptSubmit", "B", "2"),
        new("Stop", "A", "1"), new("UserPromptSubmit", "A", "3"), new("Interrupt", "B", "2"),
        new("Stop", "A", "3"), new("SessionEnd", "B", null)];
    var elapsed = new List<double>();
    foreach (var sample in samples.Concat(samples))
    {
        var receive = Receive(server, token);
        var timer = Stopwatch.StartNew();
        await Send(sample);
        if (await receive != sample) throw new Exception("Event identity mismatch.");
        elapsed.Add(timer.Elapsed.TotalMilliseconds);
    }
    var pair = Task.WhenAll(Send(samples[0]), Send(samples[1]));
    var received = new[] { await Receive(server, token), await Receive(server, token) };
    await pair;
    if (!received.Contains(samples[0]) || !received.Contains(samples[1])) throw new Exception("Concurrent event lost.");
    var median = elapsed.Order().Skip(elapsed.Count / 2 - 1).Take(2).Average();
    Console.WriteLine($"Passed: {elapsed.Count} sequential, 2 concurrent, 3 ignored. " +
        $"First {elapsed[0]:F1} ms, median {median:F1} ms, max {elapsed.Max():F1} ms.");
}

record Signal(string Event, string Session, string? Turn);
