namespace OBSStudioClient.Tests
{
    using System.Net.WebSockets;
    using System.Text;
    using OBSStudioClient.Enums;
    using OBSStudioClient.Exceptions;
    using OBSStudioClient.Tests.TestSupport;
    using Xunit;

    /// <summary>
    /// A message is read into memory completely before it is handled, so what a server may send is bounded: a message that is larger than
    /// <see cref="ObsClient.MaxMessageSize"/> ends the connection with the close code 1009 (message too big), and nothing of it is kept.
    /// </summary>
    public class MessageSizeTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        // The smallest limit that the client takes (a smaller value is raised to it): the size of what it reads from the socket at a time.
        private const int Limit = 4096;

        // An event whose text is exactly this many bytes long (the text is ASCII).
        private static string EventOf(int bytes)
        {
            const string Prefix = "{\"op\":5,\"d\":{\"eventType\":\"CustomEvent\",\"eventIntent\":1,\"eventData\":{\"padding\":\"";
            const string Suffix = "\"}}}";
            var padding = bytes - Prefix.Length - Suffix.Length;
            Assert.True(padding >= 0, "The text cannot be that short.");
            var text = Prefix + new string('x', padding) + Suffix;
            Assert.Equal(bytes, Encoding.UTF8.GetByteCount(text));
            return text;
        }

        private static async Task<ObsClient> ConnectAsync(FakeObsWebSocketServer server, int maxMessageSize = Limit)
        {
            server.Start();
            var client = new ObsClient();
            client.RequestTimeout = 60000;
            client.MaxMessageSize = maxMessageSize;
            var connect = client.ConnectAsync(hostname: "127.0.0.1", port: server.Port);
            await server.HandshakeAsync().WithTimeoutAsync(Timeout);
            await connect.WithTimeoutAsync(Timeout);
            return client;
        }

        private static async Task AssertStillUsableAsync(ObsClient client, FakeObsWebSocketServer server)
        {
            var call = client.GetSceneList();
            var (requestType, requestId, _) = await server.ReceiveRequestAsync(Timeout);
            await server.SendRequestSuccessAsync(requestType, requestId, new { scenes = Array.Empty<object>() });

            var response = await call.WithTimeoutAsync(Timeout, "The connection stopped working.");

            Assert.Empty(response.Scenes);
            Assert.Equal(ConnectionState.Connected, client.ConnectionState);
        }

        [Fact]
        public void TheLimit_IsAboutTheLargestScreenshotByDefault_IsRaisedToTheMinimum_AndIsReported()
        {
            using var client = new ObsClient();
            var changed = new List<string?>();
            client.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            Assert.Equal(128 * 1024 * 1024, ObsClient.DefaultMaxMessageSize);
            Assert.Equal(ObsClient.DefaultMaxMessageSize, client.MaxMessageSize);

            client.MaxMessageSize = 1_000_000;
            client.MaxMessageSize = 1_000_000;

            Assert.Equal(1_000_000, client.MaxMessageSize);
            Assert.Equal(["MaxMessageSize"], changed);

            // A value that is too small, or that is not a size at all, is raised to the least that the client can work with.
            client.MaxMessageSize = 10;
            Assert.Equal(4096, client.MaxMessageSize);
            client.MaxMessageSize = -1;
            Assert.Equal(4096, client.MaxMessageSize);
            Assert.Equal(["MaxMessageSize", "MaxMessageSize"], changed);
        }

        [Fact]
        public async Task AMessageOfExactlyTheLimit_IsHandled()
        {
            await using var server = new FakeObsWebSocketServer();
            using var client = await ConnectAsync(server);

            await server.SendRawAsync(EventOf(Limit));

            await AssertStillUsableAsync(client, server);
        }

        [Fact]
        public async Task AMessageOfTheLimitInSeveralFrames_IsHandled()
        {
            await using var server = new FakeObsWebSocketServer();
            using var client = await ConnectAsync(server);

            await server.SendFragmentedAsync(EventOf(Limit), 5);

            await AssertStillUsableAsync(client, server);
        }

        [Theory]
        [InlineData(Limit + 1, 1)]
        [InlineData(Limit + 1, 2)]
        public async Task AMessageThatIsLargerThanTheLimit_EndsTheConnection_WithMessageTooBig(int size, int frames)
        {
            await using var server = new FakeObsWebSocketServer();
            using var client = await ConnectAsync(server);
            var closed = new EventAwaiter<ConnectionClosedEventArgs>();
            client.ConnectionClosed += closed.Handler;

            // A request is waiting for its answer: it fails at once with the connection, and not when its timeout (a minute here) is over.
            var call = client.GetSceneList();
            await server.ReceiveRequestAsync(Timeout);
            await server.SendFragmentedAsync(EventOf(size), frames);

            var arguments = await closed.Task.WithTimeoutAsync(Timeout, "The connection was not ended.");
            Assert.Equal(WebSocketCloseCode.MessageTooBig, arguments.WebSocketCloseCode);

            // The whole message was read, so the close frame reaches the server (a client that closes with data that it did not read resets the connection instead).
            var (status, description) = await server.ReceiveCloseAsync(Timeout);
            Assert.Equal(WebSocketCloseStatus.MessageTooBig, status);
            Assert.Contains("MaxMessageSize", description, StringComparison.Ordinal);
            await Assert.ThrowsAsync<ObsClientException>(() => call.WithTimeoutAsync(Timeout, "The request was still waiting for its answer."));
            Assert.True(await AsyncTestHelpers.WaitUntilAsync(() => client.ConnectionState == ConnectionState.Disconnected, Timeout), "The state did not become Disconnected.");
        }

        [Theory]
        [InlineData(20_000, 3)]
        [InlineData(200_000, 40)]
        public async Task AMessageThatIsMuchLargerThanTheLimit_EndsTheConnection_BeforeItIsRead(int size, int frames)
        {
            await using var server = new FakeObsWebSocketServer();
            using var client = await ConnectAsync(server);
            var closed = new EventAwaiter<ConnectionClosedEventArgs>();
            client.ConnectionClosed += closed.Handler;
            var call = client.GetSceneList();
            await server.ReceiveRequestAsync(Timeout);

            // The client ends the connection while the server is still writing: what the server sees of that is a connection that is reset, which is not what this is about.
            await Record.ExceptionAsync(() => server.SendFragmentedAsync(EventOf(size), frames));

            var arguments = await closed.Task.WithTimeoutAsync(Timeout, "The connection was not ended.");
            Assert.Equal(WebSocketCloseCode.MessageTooBig, arguments.WebSocketCloseCode);
            await Assert.ThrowsAsync<ObsClientException>(() => call.WithTimeoutAsync(Timeout, "The request was still waiting for its answer."));
            Assert.True(await AsyncTestHelpers.WaitUntilAsync(() => client.ConnectionState == ConnectionState.Disconnected, Timeout), "The state did not become Disconnected.");
        }

        [Fact]
        public async Task AMessageThatNeverEnds_EndsTheConnection_AsSoonAsItIsLargerThanTheLimit()
        {
            await using var server = new FakeObsWebSocketServer();
            using var client = await ConnectAsync(server);
            var closed = new EventAwaiter<ConnectionClosedEventArgs>();
            client.ConnectionClosed += closed.Handler;

            // Frames that never make a whole message: the size is counted as they arrive, and not when the message is complete.
            var frame = new string('x', 2000);
            for (var i = 0; i < 3; i++)
            {
                await server.SendFrameAsync(frame, endOfMessage: false);
            }

            var arguments = await closed.Task.WithTimeoutAsync(Timeout, "The connection was not ended by a message that never ends.");
            Assert.Equal(WebSocketCloseCode.MessageTooBig, arguments.WebSocketCloseCode);
        }

        [Fact]
        public async Task TheLimit_IsLookedAtForEveryMessage_SoItCanBeLoweredOnAConnectedClient()
        {
            await using var server = new FakeObsWebSocketServer();
            using var client = await ConnectAsync(server, maxMessageSize: 1_000_000);
            var closed = new EventAwaiter<ConnectionClosedEventArgs>();
            client.ConnectionClosed += closed.Handler;
            await server.SendRawAsync(EventOf(50_000));
            await AssertStillUsableAsync(client, server);

            client.MaxMessageSize = Limit;
            await server.SendRawAsync(EventOf(50_000));

            var arguments = await closed.Task.WithTimeoutAsync(Timeout, "The connection was not ended by a message that is larger than the new limit.");
            Assert.Equal(WebSocketCloseCode.MessageTooBig, arguments.WebSocketCloseCode);
        }

        [Fact]
        public async Task ALargeMessage_ThatTheLimitAllows_IsHandled()
        {
            // The default is made for the largest answer of OBS Studio (a screenshot); 3 MiB stands for a large list of inputs or a screenshot of a source that is small.
            await using var server = new FakeObsWebSocketServer();
            using var client = await ConnectAsync(server, ObsClient.DefaultMaxMessageSize);

            await server.SendFragmentedAsync(EventOf(3 * 1024 * 1024), 7);

            await AssertStillUsableAsync(client, server);
        }
    }
}
