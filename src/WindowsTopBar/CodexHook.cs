using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;

namespace WindowsTopBar;

internal sealed record CodexSignal(string Event, string Session, string? Turn)
{
    internal bool Valid => Session is { Length: > 0 and <= 128 } && !string.IsNullOrWhiteSpace(Session) &&
        (Event == "SessionEnd" ? Turn == null :
            Event is "UserPromptSubmit" or "Stop" or "Interrupt" &&
            Turn is { Length: > 0 and <= 128 } && !string.IsNullOrWhiteSpace(Turn));

    public static CodexSignal? Extract(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            (root.TryGetProperty("agent_id", out var agent) && agent.ValueKind != JsonValueKind.Null)) return null;
        string? Field(string name) => root.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var name = Field("hook_event_name");
        var session = Field("session_id");
        if (name == null || session == null) return null;
        var signal = new CodexSignal(name, session, name == "SessionEnd" ? null : Field("turn_id"));
        return signal.Valid ? signal : null;
    }
}

internal static class CodexHook
{
    private const string PipeName = "WindowsTopBar.Codex.v1";

    public static void Forward()
    {
        try
        {
            using var input = JsonDocument.Parse(Console.OpenStandardInput());
            if (CodexSignal.Extract(input.RootElement) is { } signal)
            {
                using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                pipe.Connect(150);
                pipe.Write(JsonSerializer.SerializeToUtf8Bytes(signal));
            }
        }
        catch (Exception error) when (error is JsonException or IOException or TimeoutException or UnauthorizedAccessException)
        {
            // Monitoring is optional. Never echo the input or ask Codex to change a turn.
        }
        try { Console.OpenStandardOutput().Write("{}"u8); }
        catch (IOException) { }
    }

    public static async Task ListenAsync(Action<CodexSignal> receive, CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellation).ConfigureAwait(false);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                deadline.CancelAfter(1000);
                try
                {
                    var buffer = new byte[4096];
                    int size = 0, count;
                    while (size < buffer.Length &&
                        (count = await pipe.ReadAsync(buffer.AsMemory(size), deadline.Token).ConfigureAwait(false)) > 0)
                        size += count;
                    if (size < buffer.Length &&
                        JsonSerializer.Deserialize<CodexSignal>(buffer.AsSpan(0, size)) is { Valid: true } signal)
                        receive(signal);
                }
                catch (Exception error) when (error is JsonException or IOException or OperationCanceledException)
                {
                    // A stalled or broken sender must not prevent the next connection.
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Codex hook listener unavailable.");
        }
    }
}
