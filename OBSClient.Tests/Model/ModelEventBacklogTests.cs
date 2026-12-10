namespace OBSStudioClient.Tests.Model
{
    using System.Net.WebSockets;
    using OBSStudioClient.Enums;
    using OBSStudioClient.Model;
    using OBSStudioClient.Tests.TestSupport;

    /// <summary>
    /// What the model does when more events of OBS Studio wait for it than may (<see cref="ObsModelOptions.MaxPendingEvents"/>): it ends the connection, as if it was lost, and reads everything again on
    /// the one that replaces it. The loop of the model is held to bring that about.
    /// </summary>
    public class ModelEventBacklogTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private const int InputEvents = 8;

        private const int OutputEvents = 64;

        private const int GeneralEvents = 1;

        private const int ConfigEvents = 2;

        [Fact]
        public async Task WhenMoreEventsWaitThanMayBeKept_TheConnectionIsEnded_AndTheModelReadsEverythingOnTheOneThatReplacesIt()
        {
            await using var test = await Fixture.StartAsync(capacity: 20);
            var inputBefore = test.Input;
            await test.HoldTheLoopAsync();

            // 100 changes of the volume and then the mute: the client reads them, the inbox takes 20, and the one that does not fit ends the connection. OBS Studio holds what they ended with.
            await test.FloodAsync(100);
            test.SetWorld(muted: true, volumeMul: 0.5);
            await ModelRig.EventuallyAsync(() => test.Closes.Length == 1, "the connection to be ended");

            // The inbox holds no more than it may, the loop has applied none of it, the connection ended with the code that says why, and AutoReconnect was not switched off.
            var closed = test.Closes[0];
            Assert.Equal(WebSocketCloseCode.PolicyViolation, closed.WebSocketCloseCode);
            Assert.Contains("could not keep up", closed.WebSocketCloseDescription, StringComparison.Ordinal);
            Assert.Equal(20, test.Host.WaitingEvents);
            Assert.True(test.Host.DroppedEvents >= 1);
            Assert.Equal(1f, test.Input.VolumeMul);
            Assert.True(test.Rig.Model.Client.AutoReconnect);

            test.Release();
            await test.SynchronizedAgainAsync(handshakes: 2, resynchronized: 1);

            // The model was read on the connection that replaced the first: what the events that were never applied said is in it, in the objects that the application holds.
            Assert.Equal(0.5f, test.Input.VolumeMul);
            Assert.True(test.Input.IsMuted);
            Assert.Same(inputBefore, test.Input);
            Assert.Equal(0, test.Host.WaitingEvents);
        }

        [Fact]
        public async Task AnOutputThatStopped_WhileTheEventsWereDropped_IsStoppedOnTheConnectionThatReplacesIt()
        {
            await using var test = await Fixture.StartAsync(capacity: 20);
            test.SetStream(ObsOutputStatus.Started);
            await test.Rig.Responder.SendEventAsync("StreamStateChanged", new { outputActive = true, outputState = "OBS_WEBSOCKET_OUTPUT_STARTED" }, OutputEvents);
            await ModelRig.EventuallyAsync(() => test.Rig.Model.Outputs.Stream.Status == ObsOutputStatus.Started, "the stream to show as started");

            // The event that says that the stream stopped comes after those that do not fit: the model never applies it on the connection that it was sent on.
            await test.HoldTheLoopAsync();
            await test.FloodAsync(100);
            test.SetStream(ObsOutputStatus.Stopped);
            await test.StreamStoppedAsync();
            await ModelRig.EventuallyAsync(() => test.Closes.Length == 1, "the connection to be ended");
            Assert.Equal(ObsOutputStatus.Started, test.Rig.Model.Outputs.Stream.Status);

            test.Release();
            await test.SynchronizedAgainAsync(handshakes: 2, resynchronized: 1);

            // What an event of the connection before said does not outweigh what OBS Studio says on this one.
            Assert.Equal(ObsOutputStatus.Stopped, test.Rig.Model.Outputs.Stream.Status);
            Assert.False(test.Rig.Model.Outputs.Stream.IsActive);
        }

        [Fact]
        public async Task TheEventThatSaysThatOBSStudioExits_IsKept_WhenItIsTheOneThatDoesNotFit()
        {
            await using var test = await Fixture.StartAsync(capacity: 20);
            var exits = 0;
            test.Rig.Model.ExitStarted += (_, _) => Interlocked.Increment(ref exits);
            await test.HoldTheLoopAsync();

            // 19 changes of the volume and the mute fill the inbox, and the event that OBS Studio sends when it exits is the first that does not fit: the connection is ended all the same, and a
            // connection that cannot be made again afterwards (OBS Studio is gone) must not be taken for a lost one.
            await test.FloodAsync(19);
            await test.SendAsync("ExitStarted", new { }, GeneralEvents);
            await ModelRig.EventuallyAsync(() => test.Closes.Length == 1, "the connection to be ended");
            Assert.Equal(21, test.Host.WaitingEvents);
            Assert.Equal(0, test.Host.DroppedEvents);

            test.Release();
            await ModelRig.EventuallyAsync(() => Volatile.Read(ref exits) == 1, "the model to tell that OBS Studio exits");
        }

        [Fact]
        public async Task TheEventThatBeginsAChangeOfTheSceneCollection_IsKept_WhenItIsTheOneThatDoesNotFit()
        {
            await using var test = await Fixture.StartAsync(capacity: 20);
            var inputBefore = test.Input;
            await test.HoldTheLoopAsync();

            await test.FloodAsync(19);
            await test.SendAsync("CurrentSceneCollectionChanging", new { sceneCollectionName = "Other" }, ConfigEvents);
            await ModelRig.EventuallyAsync(() => test.Closes.Length == 1, "the connection to be ended");

            // The gate that holds the writes back counts the event as it is read, and the loop gets it in order: no change is written with what was learned from the collection that OBS Studio leaves.
            Assert.Equal(1, test.Host.CollectionEventsRead);
            Assert.Equal(21, test.Host.WaitingEvents);
            Assert.Equal(0, test.Host.DroppedEvents);

            test.Release();
            await test.SynchronizedAgainAsync(handshakes: 2, resynchronized: 1);

            // The connection ended while OBS Studio changed its collection: the model takes it for a change, and what it held of the collection that was left is gone.
            Assert.Equal(ObsObjectState.Gone, inputBefore.State);
            Assert.NotSame(inputBefore, test.Input);
        }

        [Fact]
        public async Task WhenNoMoreEventsWaitThanMayBeKept_NoneIsDropped_AndTheConnectionIsNotEnded()
        {
            await using var test = await Fixture.StartAsync(capacity: 100);
            await test.HoldTheLoopAsync();
            var batches = test.Rig.Responder.Batches;

            // The held event, and 50 that wait: they fit. OBS Studio is said to hold another volume than the events end with, to show that the model is not read again.
            for (var i = 1; i <= 50; i++)
            {
                await test.VolumeAsync(i / 200.0);
            }

            await ModelRig.EventuallyAsync(() => test.Host.WaitingEvents == 50, "the events to wait in the inbox");
            test.Release();
            await ModelRig.EventuallyAsync(() => test.Host.WaitingEvents == 0 && test.Input.VolumeMul == 0.25f, "the model to apply the events");

            Assert.Equal(0, test.Host.DroppedEvents);
            Assert.Empty(test.Closes);
            Assert.Equal(0, test.Resynchronized);
            Assert.Equal(1, test.Rig.Responder.Handshakes);
            Assert.Equal(batches, test.Rig.Responder.Batches);
            Assert.Equal(ObsModelState.Synchronized, test.Rig.Model.State);
        }

        [Fact]
        public async Task TheConnectionThatReplacesTheOneThatWasEnded_IsEndedToo_WhenTheEventsPileUpOnIt()
        {
            await using var test = await Fixture.StartAsync(capacity: 10);

            await test.HoldTheLoopAsync();
            await test.FloodAsync(40);
            test.SetWorld(muted: true, volumeMul: 0.4);
            await ModelRig.EventuallyAsync(() => test.Closes.Length == 1, "the first connection to be ended");
            test.Release();
            await test.SynchronizedAgainAsync(handshakes: 2, resynchronized: 1);
            Assert.Equal(0.4f, test.Input.VolumeMul);
            Assert.Equal(0, test.Host.WaitingEvents);

            // Nothing is left over from the first episode: the count of what waits is right, and the second connection is ended in the same way.
            await test.HoldTheLoopAsync();
            await test.FloodAsync(40);
            test.SetWorld(muted: false, volumeMul: 0.2);
            await ModelRig.EventuallyAsync(() => test.Closes.Length == 2, "the second connection to be ended");
            Assert.Equal(10, test.Host.WaitingEvents);
            test.Release();
            await test.SynchronizedAgainAsync(handshakes: 3, resynchronized: 2);

            Assert.Equal(0.2f, test.Input.VolumeMul);
            Assert.False(test.Input.IsMuted);
            Assert.Equal(0, test.Host.WaitingEvents);
        }

        [Fact]
        public async Task TheConnectionIsNotMadeAgain_WhileTheEventsOfTheOneThatWasEndedStillWait()
        {
            await using var test = await Fixture.StartAsync(capacity: 10);
            await test.HoldTheLoopAsync();
            await test.FloodAsync(40);
            await ModelRig.EventuallyAsync(() => test.Closes.Length == 1, "the connection to be ended");

            // The loop is held up still. The reconnect of AutoReconnect is due every 3 seconds, and waits while events wait: a connection that was made again and again would put an event over
            // the number each time (one that cannot be dropped is kept, see TheEventThatSaysThatOBSStudioExits...), and the inbox would grow with the number of connections.
            await Task.Delay(TimeSpan.FromSeconds(7));
            Assert.Equal(1, test.Rig.Responder.Handshakes);
            Assert.Equal(10, test.Host.WaitingEvents);
            Assert.True(test.Rig.Model.Client.AutoReconnect);

            test.Release();
            await test.SynchronizedAgainAsync(handshakes: 2, resynchronized: 1);
        }

        [Fact]
        public async Task WhenAutoReconnectIsOff_TheModelIsDisconnected_WhenTheConnectionWasEnded()
        {
            await using var test = await Fixture.StartAsync(capacity: 10, autoReconnect: false);
            await test.HoldTheLoopAsync();
            await test.FloodAsync(40);
            await ModelRig.EventuallyAsync(() => test.Closes.Length == 1, "the connection to be ended");

            test.Release();
            await ModelRig.EventuallyAsync(() => test.Rig.Model.State == ObsModelState.Disconnected, "the model to be disconnected", TimeSpan.FromSeconds(30));

            // Nothing connects again: it was asked for.
            await Task.Delay(TimeSpan.FromSeconds(4));
            Assert.Equal(ObsModelState.Disconnected, test.Rig.Model.State);
            Assert.Equal(1, test.Rig.Responder.Handshakes);
        }

        [Fact]
        public void TheNumberOfEventsThatMayWait_IsAtLeastOne()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ObsModel(new ObsModelOptions { MaxPendingEvents = 0 }));
            Assert.Equal(100_000, new ObsModelOptions().MaxPendingEvents);
        }

        // A model of OBS Studio with one input, whose loop can be held at the first event that reaches it: the events that come after pile up behind it.
        private sealed class Fixture : IAsyncDisposable
        {
            private readonly object _lock = new();
            private readonly List<ConnectionClosedEventArgs> _closes = [];
            private ManualResetEventSlim? _held;
            private int _resynchronized;

            private Fixture(ModelRig rig, Guid mic)
            {
                this.Rig = rig;
                this.Mic = mic;
            }

            public ModelRig Rig { get; }

            public Guid Mic { get; }

            public ModelHost Host => this.Rig.Model.Host;

            public ObsInput Input => this.Rig.Model.Inputs["Mic"];

            // How many times the model said that it was read again, after the connection was made.
            public int Resynchronized => Volatile.Read(ref this._resynchronized);

            // The ends of connections that the client reported.
            public ConnectionClosedEventArgs[] Closes
            {
                get
                {
                    lock (this._lock)
                    {
                        return this._closes.ToArray();
                    }
                }
            }

            public static async Task<Fixture> StartAsync(int capacity, bool autoReconnect = true)
            {
                Guid mic = Guid.Empty;
                var rig = await ModelRig.ConnectedAsync(
                    world => mic = world.AddInput("Mic", "wasapi_input_capture", 2),
                    new ObsModelOptions { MaxPendingEvents = capacity, AutoReconnect = autoReconnect });
                var fixture = new Fixture(rig, mic);
                rig.Model.Resynchronized += (_, _) => Interlocked.Increment(ref fixture._resynchronized);
                rig.Model.Client.ConnectionClosed += (_, e) =>
                {
                    lock (fixture._lock)
                    {
                        fixture._closes.Add(e);
                    }
                };
                return fixture;
            }

            // Holds the loop at the first event that reaches it, and returns when it is there. That event does not count as waiting: the loop has taken it.
            public async Task HoldTheLoopAsync()
            {
                var held = new ManualResetEventSlim();
                this._held = held;
                var atTheFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                this.Host.BeforeIngress = ingress =>
                {
                    if (ingress.Kind == IngressKind.Event && !held.IsSet)
                    {
                        atTheFirst.TrySetResult();
                        held.Wait(Timeout);
                    }
                };

                await this.VolumeAsync(0.001);
                await atTheFirst.Task.WithTimeoutAsync(Timeout);
            }

            public void Release()
            {
                this._held?.Set();
            }

            public Task VolumeAsync(double volumeMul)
            {
                return this.Rig.Responder.SendEventAsync("InputVolumeChanged", new { inputName = "Mic", inputUuid = this.Mic, inputVolumeMul = volumeMul, inputVolumeDb = -6.0 }, InputEvents);
            }

            // Sends changes of the volume and then the mute, as OBS Studio does, until the connection is ended or all are sent: a client that ends the connection does not read the rest.
            public async Task FloodAsync(int volumeEvents)
            {
                try
                {
                    for (var i = 1; i <= volumeEvents; i++)
                    {
                        await this.VolumeAsync(i / 200.0);
                    }

                    await this.Rig.Responder.SendEventAsync("InputMuteStateChanged", new { inputName = "Mic", inputUuid = this.Mic, inputMuted = true }, InputEvents);
                }
                catch (Exception exception) when (exception is IOException or WebSocketException or ObjectDisposedException or InvalidOperationException)
                {
                    // The model ended the connection.
                }
            }

            // What OBS Studio holds, which is what the model reads when it reads everything again.
            public void SetWorld(bool muted, double volumeMul)
            {
                this.Rig.Responder.Change(world =>
                {
                    var index = world.Inputs.FindIndex(input => input.Uuid == this.Mic);
                    var mic = world.Inputs[index];
                    world.Inputs[index] = (mic.Uuid, mic.Name, mic.Kind, mic.Caps, muted, volumeMul);
                });
            }

            public void SetStream(ObsOutputStatus status)
            {
                this.Rig.Responder.Change(world => world.Outputs[ObsOutputKind.Stream] = status);
            }

            // What OBS Studio sends when the stream stopped: a client that has ended the connection does not read it, and the send can fail.
            public Task StreamStoppedAsync()
            {
                return this.SendAsync("StreamStateChanged", new { outputActive = false, outputState = "OBS_WEBSOCKET_OUTPUT_STOPPED" }, OutputEvents);
            }

            // Sends an event, unless the client has ended the connection already.
            public async Task SendAsync(string type, object data, int intent)
            {
                try
                {
                    await this.Rig.Responder.SendEventAsync(type, data, intent);
                }
                catch (Exception exception) when (exception is IOException or WebSocketException or ObjectDisposedException or InvalidOperationException)
                {
                    // The model ended the connection.
                }
            }

            // The client has connected again (this many connections in all), and the model has read everything on it (this many times since the first), and says so.
            public async Task SynchronizedAgainAsync(int handshakes, int resynchronized)
            {
                await ModelRig.EventuallyAsync(
                    () => this.Rig.Responder.Handshakes == handshakes && this.Resynchronized >= resynchronized && this.Rig.Model.State == ObsModelState.Synchronized,
                    "the model to read everything on the connection that replaced the one that was ended",
                    TimeSpan.FromSeconds(30));
                Assert.Equal(resynchronized, this.Resynchronized);
            }

            public async ValueTask DisposeAsync()
            {
                this._held?.Set();
                await this.Rig.DisposeAsync();
            }
        }
    }
}
