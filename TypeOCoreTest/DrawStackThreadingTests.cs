using System.Collections.Concurrent;
using System.Threading;
using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Graphics;
using TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;

namespace TypeOCoreTest
{
    public class DrawStackThreadingTests
    {
        private sealed class DispatchGame : Game
        {
            [TypeOInject]
            private Context Context { get; set; }

            public int StartupThreadId { get; private set; }
            public int UpdateThreadId { get; private set; }
            public int DispatchedThreadId { get; private set; }
            public int CleanupThreadId { get; private set; }
            public bool NestedActionRan { get; private set; }
            public bool FollowupActionRan { get; private set; }
            public string ErrorMessage { get; private set; }

            protected override void Initialize()
            {
                base.Initialize();
                Context.InvokeOnMainThread(() => StartupThreadId = Environment.CurrentManagedThreadId);
            }

            public override void Update(double dt)
            {
                UpdateThreadId = Environment.CurrentManagedThreadId;
                Context.InvokeOnMainThread(() =>
                {
                    DispatchedThreadId = Environment.CurrentManagedThreadId;
                    Context.InvokeOnMainThread(() => NestedActionRan = true);
                });
                ErrorMessage = Assert.Throws<InvalidOperationException>(() =>
                    Context.InvokeOnMainThread(() => throw new InvalidOperationException("dispatch failure"))).Message;
                Context.InvokeOnMainThread(() => FollowupActionRan = true);
                Exit();
            }

            public override void Draw() { }

            protected override void Cleanup()
            {
                Context.InvokeOnMainThread(() => CleanupThreadId = Environment.CurrentManagedThreadId);
                base.Cleanup();
            }
        }

        private sealed class DispatchDrawGame : Game
        {
            public DispatchDrawScene Scene { get; private set; }
            private int UpdateCount { get; set; }

            protected override void Initialize()
            {
                base.Initialize();
                Scene = Scenes.SetScene<DispatchDrawScene>();
            }

            public override void Update(double dt)
            {
                if (++UpdateCount == 2)
                    Exit();
            }

            public override void Draw() => Scene.DrawStack.Draw(null);
        }

        private sealed class DispatchDrawScene : Scene
        {
            [TypeOInject]
            private Context Context { get; set; }

            public string ErrorMessage { get; private set; }

            protected override void Initialize()
            {
                base.Initialize();
                DrawStack.Push(new DispatchDrawable(this));
            }

            private sealed class DispatchDrawable(DispatchDrawScene scene) : IDrawable
            {
                public bool Hidden { get; set; }
                public int DrawOrder { get; set; }
                public int CompareTo(IDrawable other) => DrawOrder.CompareTo(other?.DrawOrder ?? 0);

                public void Draw(ICanvas canvas)
                {
                    scene.ErrorMessage = Assert.Throws<InvalidOperationException>(() =>
                        scene.Context.InvokeOnMainThread(() => { })).Message;
                }
            }

            public override void Update(double dt) { }
            public override void Draw() { }
            public override void OnExit(Scene to) { }
            public override void OnEnter(Scene from) { }
            protected override void Cleanup() { }
        }

        private sealed class ThreadedDrawGame : Game
        {
            public ThreadedDrawScene Scene { get; private set; }
            public int UpdateCount { get; private set; }
            public ConcurrentBag<int> UpdateThreadIds { get; } = new();
            public ConcurrentBag<int> RenderThreadIds { get; } = new();
            public int CompletedDrawFrames { get; private set; }

            public ThreadedDrawGame()
            {
            }

            protected override void Initialize()
            {
                base.Initialize();
                Scene = Scenes.SetScene<ThreadedDrawScene>();
            }

            protected override void Cleanup()
            {
                base.Cleanup();
            }

            public override void Update(double dt)
            {
                UpdateCount++;
                UpdateThreadIds.Add(Thread.CurrentThread.ManagedThreadId);
                Assert.Equal(UpdateCount - 1, CompletedDrawFrames);
                if (UpdateCount == 2)
                    Exit();
            }

            public override void Draw()
            {
                Scene.DrawStack.Draw(null);
                CompletedDrawFrames++;
                RenderThreadIds.Add(Thread.CurrentThread.ManagedThreadId);
            }
        }

        private sealed class ThreadedDrawScene : Scene
        {
            public Barrier DrawBarrier { get; private set; }
            public ConcurrentBag<int> DrawWorkerThreadIds { get; } = new();
            public ConcurrentQueue<int> RenderedOrder { get; } = new();
            public ConcurrentQueue<int> BatchedOrder { get; } = new();
            public object BatchKey { get; } = new();
            public Action<object, IReadOnlyList<int>> BatchFlush { get; }
            public int BatchFlushCount;

            public ThreadedDrawScene()
            {
                BatchFlush = (_, values) =>
                {
                    Interlocked.Increment(ref BatchFlushCount);
                    foreach (var value in values)
                        BatchedOrder.Enqueue(value);
                };
            }

            protected override void Initialize()
            {
                base.Initialize();
                DrawBarrier = new Barrier(2);
                DrawStack.Push(new ThreadedDrawable(0, this));
                DrawStack.Push(new ThreadedDrawable(1, this));
                DrawStack.Draw(null);
            }

            protected override void Cleanup()
            {
                DrawBarrier.Dispose();
            }

            public override void Update(double dt)
            {
            }

            public override void Draw()
            {
            }

            public override void OnExit(Scene to)
            {
            }

            public override void OnEnter(Scene from)
            {
            }
        }

        private sealed class ThreadedDrawable : IDrawable
        {
            private readonly int _drawOrder;
            private readonly ThreadedDrawScene _scene;

            public ThreadedDrawable(int drawOrder, ThreadedDrawScene scene)
            {
                _drawOrder = drawOrder;
                _scene = scene;
            }

            public bool Hidden { get; set; }
            public int DrawOrder { get => _drawOrder; set { } }

            public void Draw(ICanvas canvas)
            {
                _scene.DrawWorkerThreadIds.Add(Thread.CurrentThread.ManagedThreadId);
                if (!_scene.DrawBarrier.SignalAndWait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("Drawable calls did not run concurrently.");

                if (!CanvasDrawCommandQueue.TryEnqueue(() =>
                    {
                        _scene.RenderedOrder.Enqueue(_drawOrder);
                        if (!CanvasDrawCommandQueue.TryEnqueueBatch(_scene.BatchKey, _drawOrder, _scene.BatchFlush))
                            throw new InvalidOperationException("The command batch was not enabled during graphics replay.");
                    }))
                    throw new InvalidOperationException("The draw call was not recording canvas commands.");
            }

            public int CompareTo(IDrawable other)
            {
                return DrawOrder.CompareTo(other?.DrawOrder ?? int.MinValue);
            }
        }

        [Fact]
        public void DrawStack_RunsDrawablesOnWorkers_AndReplaysCanvasCommandsInOrderBeforeNextUpdate()
        {
            var mainThreadId = Thread.CurrentThread.ManagedThreadId;
            var typeO = TypeO.Create<ThreadedDrawGame>("threaded draw") as TypeO;
            typeO.DrawThreadCount = 2;

            typeO.Start();

            var game = Assert.IsType<ThreadedDrawGame>(typeO.Context.Game);
            Assert.Equal(2, game.UpdateCount);
            Assert.Single(game.UpdateThreadIds.Distinct());
            Assert.DoesNotContain(mainThreadId, game.UpdateThreadIds);
            Assert.Equal(2, game.CompletedDrawFrames);
            Assert.Equal(new[] { 0, 1, 0, 1 }, game.Scene.RenderedOrder.ToArray());
            Assert.Equal(2, game.Scene.BatchFlushCount);
            Assert.Equal(new[] { 0, 1, 0, 1 }, game.Scene.BatchedOrder.ToArray());
            Assert.All(game.RenderThreadIds, threadId => Assert.Equal(mainThreadId, threadId));
            Assert.DoesNotContain(mainThreadId, game.Scene.DrawWorkerThreadIds);
        }

        [Fact]
        public void InvokeOnMainThread_DispatchesUpdateAndPropagatesErrors()
        {
            var mainThreadId = Environment.CurrentManagedThreadId;
            var typeO = (TypeO)TypeO.Create<DispatchGame>("dispatch");

            typeO.Start();

            var game = (DispatchGame)typeO.Context.Game;
            Assert.Equal(mainThreadId, game.StartupThreadId);
            Assert.NotEqual(mainThreadId, game.UpdateThreadId);
            Assert.Equal(mainThreadId, game.DispatchedThreadId);
            Assert.Equal(mainThreadId, game.CleanupThreadId);
            Assert.True(game.NestedActionRan);
            Assert.True(game.FollowupActionRan);
            Assert.Equal("dispatch failure", game.ErrorMessage);
        }

        [Fact]
        public void InvokeOnMainThread_RejectsDrawWorkers()
        {
            var typeO = (TypeO)TypeO.Create<DispatchDrawGame>("draw dispatch");
            typeO.Start();

            var game = (DispatchDrawGame)typeO.Context.Game;
            Assert.Contains("Draw workers", game.Scene.ErrorMessage);
        }
    }
}
