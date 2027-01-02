#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:property UseAppHost=false
#:property Nullable=enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

// No Codex calls, WPF windows or configuration writes. Stop the top bar before testing the pipe.
var dll = Path.GetFullPath(args[0]);
var assembly = Assembly.LoadFrom(dll);
Type Model(string name) => assembly.GetType("WindowsTopBar." + name, true)!;
var signal = Model("CodexSignal");
var activity = Model("CodexActivity");
object monitor = Activator.CreateInstance(activity)!;
var ended = new System.Collections.Generic.List<long>();
activity.GetEvent("TurnEnded")!.AddEventHandler(monitor, new Action<long>(ended.Add));
void Receive(long now, string name, string session, string? turn) =>
    activity.GetMethod("Receive")!.Invoke(monitor, [Activator.CreateInstance(signal, name, session, turn), now]);
void Start(long now, string session, string turn) => Receive(now, "UserPromptSubmit", session, turn);
void Stop(long now, string session, string turn) => Receive(now, "Stop", session, turn);
void Check(long now, string? glyph = null, int count = 0, int? display = null)
{
    activity.GetMethod("Advance")!.Invoke(monitor, [now]);
    var status = activity.GetMethod("Status")!.Invoke(monitor, [1d]);
    object? Read(string property) => status?.GetType().GetProperty(property)!.GetValue(status);
    if (Read("Glyph")?.ToString() != glyph || (glyph != null &&
        ((int)Read("Remaining")! != count || (int)Read("DisplayCount")! != (display ?? count))))
        throw new Exception($"Unexpected state at {now} ms, expected {glyph} with {count} remaining.");
}
Check(0);
Start(0, "A", "1");
Start(1, "A", "1");
Start(2, "B", "2");
Start(3, "C", "3");
Check(4, "Working", 3);
Stop(10, "A", "1");
Stop(200, "A", "1");
Check(509, "Working", 3);
Check(510, "Done", 2, 3);
Check(2509, "Done", 2, 3);
Check(2510, "Working", 2);
Stop(2600, "B", "2");
Receive(2700, "Interrupt", "B", "2");
Stop(2800, "B", "2");
Start(2900, "B", "2");
Check(3899, "Stopped", 1);
Check(3900, "Working", 1);
Stop(4000, "C", "3");
Start(4100, "C", "4");
Stop(4200, "C", "3");
Check(4700, "Working", 1);
Receive(4800, "SessionEnd", "C", null);
Start(4850, "C", "late");
Stop(4900, "D", "5");
Start(5000, "D", "5");
Check(5500);
Start(6000, "E", "6");
Start(6100, "F", "7");
Stop(6200, "E", "6");
Stop(6300, "F", "7");
Check(6700, "Done", 1, 2);
Check(6800, "Done", 0, 2);
Check(8800);
Start(8810, "H", "9");
Stop(8820, "H", "9");
Receive(8830, "SessionEnd", "H", null);
Check(8840);
Start(9000, "G", "8");
Check(10000, "Working", 1);
Check(7_209_000);
Check(7_269_001);
if (activity.GetProperty("NextDeadline")!.GetValue(monitor) != null) throw new Exception("Idle timer not released.");
if (!ended.SequenceEqual(new long[] { 510, 2700, 6700, 6800 }))
    throw new Exception("Only paired stops and interrupts should trigger quota checks.");
Console.WriteLine("Activity checks passed.");

if (assembly.EntryPoint?.DeclaringType != Model("Program")) throw new Exception("Missing headless entry point.");
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
var token = timeout.Token;
using var listening = CancellationTokenSource.CreateLinkedTokenSource(token);
var channel = Channel.CreateUnbounded<object>();
Action<object> record = item => channel.Writer.TryWrite(item);
var listener = (Task)Model("CodexHook").GetMethod("ListenAsync")!.Invoke(null, [record, listening.Token])!;
if (listener.IsCompleted) throw new Exception("Could not start the test listener. Is the top bar running?");

async Task Send(string name, string session, string? turn, string? agent = null)
{
    var start = new ProcessStartInfo(Path.ChangeExtension(dll, ".exe"), "--codex-hook")
    {
        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
        RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false)
    };
    using var child = Process.Start(start)!;
    await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
    {
        hook_event_name = name, session_id = session, turn_id = turn, agent_id = agent,
        prompt = "synthetic prompt", last_assistant_message = "synthetic answer"
    }));
    child.StandardInput.Close();
    await child.WaitForExitAsync(token);
    if (child.ExitCode != 0 || child.StandardOutput.ReadToEnd().Trim() != "{}" || child.StandardError.ReadToEnd() != "")
        throw new Exception("Unexpected hook process result.");
}
try
{
    await Send("Stop", "A", null);
    await Send("SubagentStop", "A", "1");
    await Send("UserPromptSubmit", "A", "1", "child");
    await Task.WhenAll(Send("UserPromptSubmit", "A", "1"), Send("UserPromptSubmit", "B", "2"));
    await Send("Stop", "A", "1");
    await Send("Interrupt", "B", "2");
    await Send("SessionEnd", "B", null);
    var expected = new[] { "UserPromptSubmit:A:1", "UserPromptSubmit:B:2", "Stop:A:1", "Interrupt:B:2", "SessionEnd:B:" }.ToHashSet();
    while (expected.Count > 0)
    {
        var item = await channel.Reader.ReadAsync(token);
        var json = JsonSerializer.SerializeToElement(item);
        var key = $"{json.GetProperty("Event")}:{json.GetProperty("Session")}:{json.GetProperty("Turn")}";
        if (json.EnumerateObject().Count() != 3 || !expected.Remove(key))
            throw new Exception("Unexpected forwarded payload.");
    }
    if (channel.Reader.TryRead(out _)) throw new Exception("Unexpected signal count.");
}
finally
{
    listening.Cancel();
    await listener.WaitAsync(TimeSpan.FromSeconds(2));
}
await Send("Stop", "A", "1");
Console.WriteLine("Headless sender, pipe, concurrent delivery, filtering, shutdown and offline fallback passed.");
