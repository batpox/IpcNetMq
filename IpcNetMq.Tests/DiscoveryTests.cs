#if METALTOOLS_DISCOVERY
using System.Net;
using metalTools.ServiceDiscovery.Mdns;

namespace IpcNetMq.Tests;

public sealed class DiscoveryTests
{
    [Fact]
    public async Task DiscoversAndVerifiesServerBeforeDispatchingApplicationRequest()
    {
        var backend = new TestMdnsBackend();
        var discovery = MdnsDiscovery.OnLocalNetwork(backend);
        using var client = IpcClientNetMq.Discover("test-client", "Caster", discovery);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.CallIpcMethodAsync(new IpcPacket { Action = "echo" }));

        int handled = 0;
        using var server = IpcServerNetMq.Discoverable("Caster", discovery, "127.0.0.1");
        using var stop = new CancellationTokenSource();
        var serverLoop = server.RunIpcServerLoopOnBackgroundThreadAsync(request =>
        {
            Interlocked.Increment(ref handled);
            return new IpcPacket { Action = request.Action, ReplyString = "ready" };
        }, stop.Token);

        try
        {
            await backend.Advertised.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var reply = await client.CallIpcMethodAsync(new IpcPacket { Action = "echo" });
            Assert.Equal("ready", reply.ReplyString);
            Assert.Equal(1, Volatile.Read(ref handled));
        }
        finally
        {
            stop.Cancel();
            await serverLoop.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.True(backend.Withdrawn);
    }

    private sealed class TestMdnsBackend : IMdnsBackend, IAsyncDisposable
    {
        private MdnsEndpoint? endpoint;
        internal TaskCompletionSource Advertised { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Withdrawn { get; private set; }

        public Task<IReadOnlyList<MdnsEndpoint>> BrowseAsync(string serviceType, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var current = Volatile.Read(ref endpoint);
            return Task.FromResult<IReadOnlyList<MdnsEndpoint>>(current is null ? [] : [current]);
        }

        public Task<IReadOnlyList<string>> BrowseTypesAsync(TimeSpan timeout, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IAsyncDisposable> AdvertiseAsync(string instance, string serviceType, int port,
            TimeSpan timeout, CancellationToken cancellationToken)
        {
            Volatile.Write(ref endpoint, new MdnsEndpoint(instance, serviceType, "localhost", IPAddress.Loopback, port));
            Advertised.TrySetResult();
            return Task.FromResult<IAsyncDisposable>(this);
        }

        public ValueTask DisposeAsync()
        {
            Volatile.Write(ref endpoint, null);
            Withdrawn = true;
            return ValueTask.CompletedTask;
        }
    }
}
#endif
