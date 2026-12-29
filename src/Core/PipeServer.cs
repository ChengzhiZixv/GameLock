using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace GameLock.Core;

public static class PipeServer
{
    /// <summary>Waits for one client, answers one request line, and closes.</summary>
    public static void ServeOne(string name, Func<string, Reply> handle, CancellationToken stop)
    {
        var acl = new PipeSecurity();
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow)); // SYSTEM when run as the service
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        Serve(name, handle, acl, stop);
    }

    public static void Serve(string name, Func<string, Reply> handle, PipeSecurity acl, CancellationToken stop)
    {
        using var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, acl);
        pipe.WaitForConnectionAsync(stop).GetAwaiter().GetResult();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var buf = new byte[Wire.MaxRequestBytes];
            int n = 0;
            do
            {
                int got = pipe.ReadAsync(buf.AsMemory(n), limit.Token).AsTask().GetAwaiter().GetResult();
                if (got == 0) return;
                n += got;
            } while (n < buf.Length && buf[n - 1] != '\n');
            var reply = JsonSerializer.Serialize(handle(Encoding.UTF8.GetString(buf, 0, n)), Wire.Json);
            pipe.WriteAsync(Encoding.UTF8.GetBytes(reply + "\n"), limit.Token).AsTask().GetAwaiter().GetResult();
            // Hold the pipe open until the client has read the answer and closed, but never longer than the limit.
            _ = pipe.ReadAsync(new byte[1], limit.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is IOException || (e is OperationCanceledException && !stop.IsCancellationRequested)) { } // client went away or stalled
    }
}
