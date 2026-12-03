using BatteryDisplay.App.DeckPipe;

namespace BatteryDisplay.App.Tests.DeckPipe;

public class DeckBroadcasterTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "condition not met in time");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task ANewClient_GetsTheLatestMessageFirst()
    {
        using var broadcaster = new DeckBroadcaster();
        broadcaster.Publish("one");
        broadcaster.Publish("two");
        var client = new FakeClientStream();

        _ = broadcaster.ServeAsync(client);

        Assert.Equal("two", await client.NextLineAsync());
    }

    [Fact]
    public async Task Publish_ReachesEveryClient()
    {
        using var broadcaster = new DeckBroadcaster();
        var a = new FakeClientStream();
        var b = new FakeClientStream();
        _ = broadcaster.ServeAsync(a);
        _ = broadcaster.ServeAsync(b);
        await Until(() => broadcaster.ClientCount == 2);

        broadcaster.Publish("hello all");

        Assert.Equal("hello all", await a.NextLineAsync());
        Assert.Equal("hello all", await b.NextLineAsync());
    }

    [Fact]
    public async Task TheSameMessageTwice_IsSentOnce()
    {
        using var broadcaster = new DeckBroadcaster();
        var client = new FakeClientStream();
        _ = broadcaster.ServeAsync(client);
        await Until(() => broadcaster.ClientCount == 1);

        broadcaster.Publish("same");
        Assert.Equal("same", await client.NextLineAsync());
        broadcaster.Publish("same");
        broadcaster.Publish("next");

        Assert.Equal("next", await client.NextLineAsync());
    }

    [Fact]
    public async Task AFailedWrite_ClosesThatClientOnly()
    {
        using var broadcaster = new DeckBroadcaster();
        var broken = new FakeClientStream { FailWrites = true };
        var healthy = new FakeClientStream();
        var brokenServed = broadcaster.ServeAsync(broken);
        _ = broadcaster.ServeAsync(healthy);
        await Until(() => broadcaster.ClientCount == 2);

        broadcaster.Publish("first");
        await brokenServed.WaitAsync(Wait);
        Assert.Equal("first", await healthy.NextLineAsync());
        broadcaster.Publish("second");

        await broken.Disposed.WaitAsync(Wait);
        Assert.Equal("second", await healthy.NextLineAsync());
        Assert.Equal(1, broadcaster.ClientCount);
    }

    [Fact]
    public async Task AClientThatNeverReads_DoesNotBlockTheOthers_AndIsClosedAfterTheTimeout()
    {
        using var broadcaster = new DeckBroadcaster(writeTimeout: TimeSpan.FromMilliseconds(300));
        var stuck = new FakeClientStream { HangWrites = true };
        var healthy = new FakeClientStream();
        var stuckServed = broadcaster.ServeAsync(stuck);
        _ = broadcaster.ServeAsync(healthy);
        await Until(() => broadcaster.ClientCount == 2);

        broadcaster.Publish("a");
        Assert.Equal("a", await healthy.NextLineAsync());
        broadcaster.Publish("b");
        Assert.Equal("b", await healthy.NextLineAsync());
        await stuckServed.WaitAsync(Wait);
        await stuck.Disposed.WaitAsync(Wait);
        Assert.Equal(1, broadcaster.ClientCount);
    }

    [Fact]
    public async Task ASlowClient_GetsTheLatestMessage_NotABacklog()
    {
        using var broadcaster = new DeckBroadcaster();
        var slow = new FakeClientStream { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        _ = broadcaster.ServeAsync(slow);
        await Until(() => broadcaster.ClientCount == 1);

        broadcaster.Publish("m1");
        await Until(() => slow.WritesStarted == 1);
        broadcaster.Publish("m2");
        broadcaster.Publish("m3");
        broadcaster.Publish("m4");
        slow.Gate.SetResult();

        Assert.Equal("m1", await slow.NextLineAsync());
        Assert.Equal("m4", await slow.NextLineAsync());
        await Task.Delay(100);
        Assert.False(slow.TryNextLine(out _));
    }

    [Fact]
    public void Publish_NeverWaitsOnAClient()
    {
        using var broadcaster = new DeckBroadcaster(writeTimeout: Timeout.InfiniteTimeSpan);
        _ = broadcaster.ServeAsync(new FakeClientStream { HangWrites = true });

        var started = DateTime.UtcNow;
        for (var i = 0; i < 1000; i++)
            broadcaster.Publish($"message {i}");

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task AClientThatDisconnects_IsRemovedAndDisposed()
    {
        using var broadcaster = new DeckBroadcaster();
        var client = new FakeClientStream();
        var served = broadcaster.ServeAsync(client);
        await Until(() => broadcaster.ClientCount == 1);

        client.Disconnect();

        await served.WaitAsync(Wait);
        await client.Disposed.WaitAsync(Wait);
        Assert.Equal(0, broadcaster.ClientCount);
    }

    [Fact]
    public async Task WhatTheClientSends_IsIgnored_AndItKeepsReceiving()
    {
        using var broadcaster = new DeckBroadcaster();
        var client = new FakeClientStream();
        _ = broadcaster.ServeAsync(client);
        await Until(() => broadcaster.ClientCount == 1);

        client.Send("""{"type":"hello","client":"LunaticDeck","version":1}""" + "\n");
        client.Send("not json at all\n{\"type\":\"whatever\"}\n");
        client.Send(new string('x', 100_000));
        broadcaster.Publish("still here");

        Assert.Equal("still here", await client.NextLineAsync());
        Assert.Equal(1, broadcaster.ClientCount);
    }

    [Fact]
    public async Task Dispose_ClosesEveryClient()
    {
        var broadcaster = new DeckBroadcaster();
        var a = new FakeClientStream();
        var b = new FakeClientStream();
        var servedA = broadcaster.ServeAsync(a);
        var servedB = broadcaster.ServeAsync(b);
        await Until(() => broadcaster.ClientCount == 2);

        broadcaster.Dispose();

        await Task.WhenAll(servedA, servedB).WaitAsync(Wait);
        await a.Disposed.WaitAsync(Wait);
        await b.Disposed.WaitAsync(Wait);
    }

    [Fact]
    public async Task AClientArrivingAfterDispose_IsClosedAtOnce()
    {
        var broadcaster = new DeckBroadcaster();
        broadcaster.Dispose();
        var client = new FakeClientStream();

        await broadcaster.ServeAsync(client).WaitAsync(Wait);

        await client.Disposed.WaitAsync(Wait);
        Assert.False(client.TryNextLine(out _));
    }
}
