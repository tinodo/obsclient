namespace OBSStudioClient.Tests.Model
{
    using OBSStudioClient.Model;
    using OBSStudioClient.Tests.TestSupport;

    /// <summary>
    /// What the model does when more events of OBS Studio wait for it than may (<see cref="ObsModelOptions.MaxPendingEvents"/>): the new ones are dropped, so that the memory does not grow
    /// without a limit, and when the loop has caught up the model reads everything again. The loop of the model is held to bring that about.
    /// </summary>
    public class ModelEventBacklogTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private const int GeneralEvents = 1;

        private const int ConfigEvents = 2;

        private const int InputEvents = 8;

        [Fact]
        public async Task WhenMoreEventsWaitThanMayBeKept_TheNewOnesAreDropped_AndTheModelReadsEverythingAgain()
        {
            await using var test = await Fixture.StartAsync(capacity: 20);
            var inputBefore = test.Input;
            await test.HoldTheLoopAsync();

            // 100 changes of the volume and then the mute: 101 events, of which 20 fit in the inbox. OBS Studio holds the volume and the mute that they ended with.
            for (var i = 1; i <= 100; i++)
            {
                await test.VolumeAsync(i / 200.0);
            }

            await test.Rig.Responder.SendEventAsync("InputMuteStateChanged", new { inputName = "Mic", inputUuid = test.Mic, inputMuted = true }, InputEvents);
            test.SetWorld(muted: true, volumeMul: 0.5);
            await ModelRig.EventuallyAsync(() => test.Host.DroppedEvents == 81, "the client to read all the events");

            // The inbox holds no more than it may, and the loop has not applied any of it.
            Assert.Equal(20, test.Host.WaitingEvents);
            Assert.Equal(1f, test.Input.VolumeMul);

            test.Release();
            await test.SynchronizedAgainAsync(1);

            // What the events that were dropped said is in the model, because it was read again: the events that were not dropped only got it to 0.1.
            Assert.Equal(0.5f, test.Input.VolumeMul);
            Assert.True(test.Input.IsMuted);
            Assert.Same(inputBefore, test.Input);
            Assert.Equal(0, test.Host.WaitingEvents);
            Assert.Equal(81, test.Host.DroppedEvents);
        }

        [Fact]
        public async Task WhenNoMoreEventsWaitThanMayBeKept_NoneIsDropped_AndTheModelIsNotReadAgain()
        {
            await using var test = await Fixture.StartAsync(capacity: 100);
            await test.HoldTheLoopAsync();
            var batches = test.Rig.Responder.Batches;

            // The held event, and 50 that wait: they fit. OBS Studio is said to hold another volume than the events end with, to show that the model is not read.
            for (var i = 1; i <= 50; i++)
            {
                await test.VolumeAsync(i / 200.0);
            }

            await ModelRig.EventuallyAsync(() => test.Host.WaitingEvents == 50, "the events to wait in the inbox");
            test.Release();
            await ModelRig.EventuallyAsync(() => test.Host.WaitingEvents == 0 && test.Input.VolumeMul == 0.25f, "the model to apply the events");

            Assert.Equal(0, test.Host.DroppedEvents);
            Assert.Equal(0, test.Resynchronized);
            Assert.Equal(batches, test.Rig.Responder.Batches);
            Assert.Equal(ObsModelState.Synchronized, test.Rig.Model.State);
        }

        [Fact]
        public async Task AnotherEpisode_AfterTheFirstOne_IsHandledTheSame()
        {
            await using var test = await Fixture.StartAsync(capacity: 10);
            var inputBefore = test.Input;

            await test.HoldTheLoopAsync();
            for (var i = 1; i <= 40; i++)
            {
                await test.VolumeAsync(i / 100.0);
            }

            test.SetWorld(muted: true, volumeMul: 0.4);
            await ModelRig.EventuallyAsync(() => test.Host.DroppedEvents == 30, "the client to read the events of the first episode");
            test.Release();
            await test.SynchronizedAgainAsync(1);
            Assert.Equal(0.4f, test.Input.VolumeMul);
            Assert.True(test.Input.IsMuted);

            // Events are taken in again after the model has read everything: the second time is the same as the first.
            await test.HoldTheLoopAsync();
            for (var i = 1; i <= 40; i++)
            {
                await test.VolumeAsync(i / 200.0);
            }

            test.SetWorld(muted: false, volumeMul: 0.2);
            await ModelRig.EventuallyAsync(() => test.Host.DroppedEvents == 60, "the client to read the events of the second episode");
            Assert.Equal(10, test.Host.WaitingEvents);
            test.Release();
            await test.SynchronizedAgainAsync(2);

            Assert.Equal(0.2f, test.Input.VolumeMul);
            Assert.False(test.Input.IsMuted);
            Assert.Same(inputBefore, test.Input);
            Assert.Equal(0, test.Host.WaitingEvents);
        }

        [Fact]
        public async Task TheEventsOfASceneCollectionChange_AndTheExitOfObsStudio_AreNeverDropped()
        {
            await using var test = await Fixture.StartAsync(capacity: 5);
            var before = test.Input;
            await test.HoldTheLoopAsync();
            for (var i = 1; i <= 30; i++)
            {
                await test.VolumeAsync(i / 200.0);
            }

            await ModelRig.EventuallyAsync(() => test.Host.DroppedEvents == 25, "the client to read the events");
            Assert.Equal(5, test.Host.WaitingEvents);

            // They wait, beyond the number that may, and none of them counts as dropped.
            await test.Rig.Responder.SendEventAsync("CurrentSceneCollectionChanging", new { sceneCollectionName = "Untitled" }, ConfigEvents);
            await test.Rig.Responder.SendEventAsync("CurrentSceneCollectionChanged", new { sceneCollectionName = "Untitled" }, ConfigEvents);
            await test.Rig.Responder.SendEventAsync("ExitStarted", new { }, GeneralEvents);
            await ModelRig.EventuallyAsync(() => test.Host.WaitingEvents == 8, "the three events to wait in the inbox");
            Assert.Equal(25, test.Host.DroppedEvents);

            test.Release();

            // The switch of the collection was applied: what the application held belongs to the collection that was left. And OBS Studio is exiting.
            await ModelRig.EventuallyAsync(() => before.State == ObsObjectState.Gone && test.Rig.Model.State == ObsModelState.Synchronized && test.Rig.Model.Inputs.Contains("Mic"), "the model to be of the new collection", TimeSpan.FromSeconds(30));
            Assert.NotSame(before, test.Rig.Model.Inputs["Mic"]);
            Assert.True(test.Rig.Model.IsExiting);
            Assert.Equal(25, test.Host.DroppedEvents);
            Assert.Equal(0, test.Host.WaitingEvents);
        }

        [Fact]
        public async Task WhenTheConnectionIsLostWhileEventsWereDropped_TheModelIsComplete_AfterTheConnectionIsRestored()
        {
            await using var test = await Fixture.StartAsync(capacity: 10);
            await test.HoldTheLoopAsync();
            for (var i = 1; i <= 40; i++)
            {
                await test.VolumeAsync(i / 100.0);
            }

            await ModelRig.EventuallyAsync(() => test.Host.DroppedEvents == 30, "the client to read the events");
            test.Rig.Responder.AbortConnection();
            test.SetWorld(muted: true, volumeMul: 0.4);

            // The connection ends behind the item that tells the loop that events were dropped, and the client connects again by itself.
            test.Release();
            await ModelRig.EventuallyAsync(() => test.Rig.Responder.Handshakes == 2 && test.Rig.Model.State == ObsModelState.Synchronized && test.Input.IsMuted, "the model to be read on the connection that replaced the first", TimeSpan.FromSeconds(30));

            Assert.Equal(0.4f, test.Input.VolumeMul);
            Assert.Equal(0, test.Host.WaitingEvents);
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

            public static async Task<Fixture> StartAsync(int capacity)
            {
                Guid mic = Guid.Empty;
                var rig = await ModelRig.ConnectedAsync(world => mic = world.AddInput("Mic", "wasapi_input_capture", 2), new ObsModelOptions { MaxPendingEvents = capacity });
                var fixture = new Fixture(rig, mic);
                rig.Model.Resynchronized += (_, _) => Interlocked.Increment(ref fixture._resynchronized);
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

            // The model has read everything again (this many times), and says so.
            public async Task SynchronizedAgainAsync(int times)
            {
                await ModelRig.EventuallyAsync(() => this.Resynchronized >= times && this.Rig.Model.State == ObsModelState.Synchronized, "the model to read everything again", TimeSpan.FromSeconds(30));
                Assert.Equal(times, this.Resynchronized);
            }

            public async ValueTask DisposeAsync()
            {
                this._held?.Set();
                await this.Rig.DisposeAsync();
            }
        }
    }
}
