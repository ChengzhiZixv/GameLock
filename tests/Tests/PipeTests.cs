using System.IO.Pipes; using System.Security.AccessControl; using System.Security.Principal;
using GameLock.Core;
namespace GameLock.Tests;

public class PipeTests
{
    // Grants only what an ordinary window gets from the real service: interactive users, read and write. This test's own account has no other right.
    [Fact] public async Task An_ordinary_window_can_talk_to_the_service()
    {
        var name = "GameLock.Test." + Guid.NewGuid().ToString("N"); using var stop = new CancellationTokenSource(); var seen = new List<string>();
        var acl = new PipeSecurity(); acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny)); acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        var t = Task.Run(() => PipeServer.Serve(name, j => { seen.Add(j); return new(true, "已加锁"); }, acl, stop.Token));
        var r = await PipeClient.SendAsync(new("addLock", Start: DateTime.Parse("2027-01-05 00:00"), End: DateTime.Parse("2027-01-06 00:00")), pipe: name);
        Assert.Equal("已加锁", r?.Message); Assert.Contains("addLock", Assert.Single(seen)); await t.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact] public async Task Many_requests_in_a_row_and_a_stalled_client()
    {
        var name = "GameLock.Test." + Guid.NewGuid().ToString("N"); using var stop = new CancellationTokenSource(); int n = 0;
        var servers = Enumerable.Range(0, 4).Select(_ => new Thread(() => { while (!stop.IsCancellationRequested) try { PipeServer.ServeOne(name, j => new(true, Interlocked.Increment(ref n).ToString()), stop.Token); } catch (OperationCanceledException) { } }) { IsBackground = true }).ToList(); servers.ForEach(s => s.Start());
        await using var silent = new NamedPipeClientStream(".", name, PipeDirection.InOut); await silent.ConnectAsync(3000); // connects and says nothing
        for (int i = 0; i < 100; i++) Assert.True((await PipeClient.SendAsync(new("status"), pipe: name))?.Ok, $"request {i}");
        Assert.Equal(100, n); stop.Cancel();
    }
}
