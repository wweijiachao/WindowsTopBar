using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace WindowsTopBar;

internal static class CodexRateLimitClient
{
    public static async Task<CodexRateLimits?> ReadAsync(CancellationToken cancellation)
    {
        try
        {
            var exe = CodexCli.Find();
            if (exe == null || cancellation.IsCancellationRequested) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var token = timeout.Token;
            using var server = Process.Start(new ProcessStartInfo(exe, "app-server --stdio")
            {
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
            });
            if (server == null) return null;
            try
            {
                var drain = server.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
                var input = server.StandardInput;
                input.AutoFlush = true;
                await input.WriteLineAsync("""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"windows_top_bar","version":"1.0"}}}""");
                using var initialized = await ReplyAsync(server.StandardOutput, 1, token);
                if (initialized == null) return null;
                await input.WriteLineAsync("""{"method":"initialized"}""");
                await input.WriteLineAsync("""{"id":2,"method":"account/rateLimits/read","params":{"excludeResetCreditDetails":true}}""");
                using var reply = await ReplyAsync(server.StandardOutput, 2, token);
                if (reply == null) return null;
                var limits = CodexRateLimits.Parse(reply.RootElement.GetProperty("result"),
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                input.Close();
                await Task.WhenAll(server.WaitForExitAsync(token), drain);
                return limits;
            }
            finally
            {
                if (!server.HasExited) server.Kill(entireProcessTree: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception
            or InvalidOperationException or OperationCanceledException or JsonException)
        {
            // Do not persist responses, account details or CLI diagnostics.
            return null;
        }
    }

    private static async Task<JsonDocument?> ReplyAsync(StreamReader reader, int id, CancellationToken token)
    {
        while (await reader.ReadLineAsync(token) is { } line)
        {
            var message = JsonDocument.Parse(line);
            var root = message.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out var value) &&
                value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var received) && received == id)
            {
                if (root.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object)
                    return message;
                message.Dispose();
                return null;
            }
            message.Dispose();
        }
        return null;
    }
}
