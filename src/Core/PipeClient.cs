using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace GameLock.Core;

public static class PipeClient
{
    /// <summary>Null when the service cannot be reached.</summary>
    public static async Task<Reply?> SendAsync(Request r, int timeoutMs = 3000, string pipe = Wire.PipeName)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs + 5000);
            await using var p = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await p.ConnectAsync(timeoutMs, cts.Token).ConfigureAwait(false);
            await p.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(r, Wire.Json) + "\n"), cts.Token).ConfigureAwait(false);
            using var reader = new StreamReader(p, Encoding.UTF8);
            return await reader.ReadLineAsync(cts.Token).ConfigureAwait(false) is { } line ? JsonSerializer.Deserialize<Reply>(line, Wire.Json) : null;
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
