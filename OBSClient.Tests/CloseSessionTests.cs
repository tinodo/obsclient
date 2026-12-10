namespace OBSStudioClient.Tests
{
    using System.Net.WebSockets;
    using OBSStudioClient.Enums;
    using OBSStudioClient.Tests.TestSupport;
    using Xunit;

    /// <summary>
    /// The model can ask the client to end a connection for a reason of its own (it cannot keep up with the events that arrive on it): the connection is closed with the code that
    /// says why, which <see cref="ObsClient.ConnectionClosed"/> reports, and <see cref="ObsClient.AutoReconnect"/> is left as it is, so that a connection is made in its place.
    /// </summary>
    public class CloseSessionTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        [Fact]
        public async Task ASessionThatIsClosedOnTheReceiveLoop_EndsWithTheCode_AndTheCloseFrameSaysWhy_AndAutoReconnectStaysOn()
        {
            await using var server = new FakeObsWebSocketServer();
            server.Start();
            using var client = new ObsClient();
            var connect = client.ConnectAsync(autoReconnect: true, hostname: "127.0.0.1", port: server.Port);
            await server.HandshakeAsync().WithTimeoutAsync(Timeout);
            await connect.WithTimeoutAsync(Timeout);
            var closed = new EventAwaiter<ConnectionClosedEventArgs>();
            client.ConnectionClosed += closed.Handler;

            // The model asks from its tap, which the receive loop calls: the loop does not wait for a message then, and the close frame can be written.
            client.SetIngressTap(item =>
            {
                if (item.Kind == IngressKind.Event)
                {
                    Assert.True(client.CloseSession(item.SessionId, WebSocketCloseCode.PolicyViolation, "A reason of the model."));
                }
            });
            await server.SendEventAsync("CustomEvent", new { });

            var arguments = await closed.Task.WithTimeoutAsync(Timeout, "The connection was not ended.");
            Assert.Equal(WebSocketCloseCode.PolicyViolation, arguments.WebSocketCloseCode);
            Assert.Equal("A reason of the model.", arguments.WebSocketCloseDescription);
            var (status, description) = await server.ReceiveCloseAsync(Timeout);
            Assert.Equal(WebSocketCloseStatus.PolicyViolation, status);
            Assert.Equal("A reason of the model.", description);

            // Disconnect() switches AutoReconnect off, because nobody wants the connection: this connection is wanted, only the model cannot keep up with it.
            Assert.True(client.AutoReconnect);
            await server.HandshakeAsync(timeout: TimeSpan.FromSeconds(20)).WithTimeoutAsync(TimeSpan.FromSeconds(25), "The client did not connect again.");
            Assert.True(await AsyncTestHelpers.WaitUntilAsync(() => client.ConnectionState == ConnectionState.Connected, Timeout), "The state did not become Connected again.");
        }

        [Fact]
        public async Task ASessionThatIsClosedFromAnotherThread_IsDropped_WithTheCodeReported_AndTheClientConnectsAgain()
        {
            await using var server = new FakeObsWebSocketServer();
            server.Start();
            using var client = new ObsClient();
            var connect = client.ConnectAsync(autoReconnect: true, hostname: "127.0.0.1", port: server.Port);
            await server.HandshakeAsync().WithTimeoutAsync(Timeout);
            await connect.WithTimeoutAsync(Timeout);
            var closed = new EventAwaiter<ConnectionClosedEventArgs>();
            client.ConnectionClosed += closed.Handler;

            // The receive loop waits for a message, and ending that wait drops the connection (as Disconnect() does): no close frame, but the reason is reported all the same.
            Assert.True(client.CloseSession(client.SessionId, WebSocketCloseCode.PolicyViolation, "A reason of the model."));

            var arguments = await closed.Task.WithTimeoutAsync(Timeout, "The connection was not ended.");
            Assert.Equal(WebSocketCloseCode.PolicyViolation, arguments.WebSocketCloseCode);
            Assert.Equal("A reason of the model.", arguments.WebSocketCloseDescription);
            Assert.True(client.AutoReconnect);
            await server.HandshakeAsync(timeout: TimeSpan.FromSeconds(20)).WithTimeoutAsync(TimeSpan.FromSeconds(25), "The client did not connect again.");
            Assert.True(await AsyncTestHelpers.WaitUntilAsync(() => client.ConnectionState == ConnectionState.Connected, Timeout), "The state did not become Connected again.");
        }

        [Fact]
        public async Task ASessionThatIsNotTheCurrentOne_IsLeftAlone()
        {
            await using var server = new FakeObsWebSocketServer();
            server.Start();
            using var client = new ObsClient();
            Assert.False(client.CloseSession(1, WebSocketCloseCode.PolicyViolation, "Nobody is connected."));

            var connect = client.ConnectAsync(hostname: "127.0.0.1", port: server.Port);
            await server.HandshakeAsync().WithTimeoutAsync(Timeout);
            await connect.WithTimeoutAsync(Timeout);

            Assert.False(client.CloseSession(client.SessionId + 1000, WebSocketCloseCode.PolicyViolation, "Another connection."));
            await Task.Delay(300);
            Assert.Equal(ConnectionState.Connected, client.ConnectionState);
        }
    }
}
