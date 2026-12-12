using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Entities;

namespace TypeOCoreTest;

public class EventSystemTests : IDisposable
{
    public class EventGame : Game
    {
        public EventScene Scene { get; private set; }
        public List<TypeOEvent> Lifecycle { get; } = new();

        public EventGame() => RunSynchronously = false;

        protected override void Initialize()
        {
            base.Initialize();
            Events.SubscribeGlobal<GameStartedEvent>(Lifecycle.Add);
            Events.SubscribeGlobal<GameExitingEvent>(Lifecycle.Add);
            Scene = Scenes.SetScene<EventScene>();
        }

        protected override void Cleanup() { }
        public override void Update(double dt) { }
        public override void Draw() { }
    }

    public class EventScene : Scene
    {
        protected override void Initialize() => base.Initialize();
        protected override void Cleanup() { }
        public override void Update(double dt) { }
        public override void Draw() { }
        public override void OnExit(Scene to) { }
        public override void OnEnter(Scene from) { }
    }

    public class OtherScene : EventScene { }

    public class Node : Entity
    {
        public List<(TypeOEvent Event, Node Receiver)> Log { get; set; }

        public void Listen<T>(bool handle = false) where T : TypeOEvent
            => Events.Subscribe<T>(e => { Log.Add((e, this)); e.Handled = handle; });

        public void ListenGlobal<T>(bool handle = false) where T : TypeOEvent
            => Events.SubscribeGlobal<T>(e => { Log.Add((e, this)); e.Handled = handle; });

        protected override void Cleanup() => base.Cleanup();
    }

    public class Ping : TypeOEvent { }
    public class SpecialPing : Ping { }

    private readonly TypeO _typeO;
    private readonly EventGame _game;
    private readonly List<(TypeOEvent Event, Node Receiver)> _log = new();

    public EventSystemTests()
    {
        _typeO = Assert.IsType<TypeO>(TypeO.Create<EventGame>("event-system"));
        _typeO.Start();
        _game = (EventGame)_typeO.Context.Game;
    }

    public void Dispose() => _typeO.Context.Exit();

    private Node Create(Node parent = null)
    {
        var list = parent?.Entities ?? _game.Scene.Entities;
        var node = list.Create<Node>();
        node.Log = _log;
        return node;
    }

    private Node[] Receivers => _log.Select(entry => entry.Receiver).ToArray();

    [Fact]
    public void GlobalEventsReachSubscribersAnywhereIncludingBaseTypeSubscribers()
    {
        var sender = Create();
        var nested = Create(Create());
        nested.ListenGlobal<Ping>();
        var unrelated = Create();
        unrelated.Listen<Ping>();

        var evt = new SpecialPing();
        Assert.False(sender.Events.EmitGlobal(evt));

        var entry = Assert.Single(_log);
        Assert.Same(nested, entry.Receiver);
        Assert.Same(sender, evt.Sender);
        Assert.True(evt.IsGlobal);
    }

    [Fact]
    public void LocalRoutesDeliverToSelfParentSiblingsAndDescendantsInOrder()
    {
        var parent = Create();
        var sender = Create(parent);
        var sibling = Create(parent);
        var child = Create(sender);
        var grandchild = Create(child);
        var outsider = Create();
        foreach (var node in new[] { parent, sender, sibling, child, grandchild, outsider })
            node.Listen<Ping>();
        outsider.ListenGlobal<Ping>();

        sender.Events.Emit(new Ping(), EventRoute.Self | EventRoute.Parent | EventRoute.Siblings | EventRoute.Descendants);

        Assert.Equal(new[] { sender, parent, sibling, child, grandchild }, Receivers);

        _log.Clear();
        sender.Events.Emit(new Ping(), EventRoute.Parent);
        Assert.Equal(new[] { parent }, Receivers);
    }

    [Fact]
    public void HandledEventStopsFurtherDelivery()
    {
        var sender = Create();
        var child = Create(sender);
        var grandchild = Create(child);
        child.Listen<Ping>(handle: true);
        grandchild.Listen<Ping>();

        Assert.True(sender.Events.Emit(new Ping(), EventRoute.Descendants));
        Assert.Equal(new[] { child }, Receivers);

        _log.Clear();
        var first = Create();
        var second = Create();
        first.ListenGlobal<Ping>(handle: true);
        second.ListenGlobal<Ping>();
        Assert.True(_typeO.Context.Events.EmitGlobal(new Ping()));
        Assert.Equal(new[] { first }, Receivers);
    }

    [Fact]
    public void QueuedEventsAreSentOnTheNextFrameAndLocalOnesDroppedWhenSenderIsRemoved()
    {
        var parent = Create();
        var sender = Create(parent);
        var removed = Create(parent);
        parent.Listen<Ping>();
        parent.ListenGlobal<SpecialPing>();
        var requeued = false;
        parent.Events.SubscribeGlobal<SpecialPing>(_ =>
        {
            if (!requeued)
                parent.Events.QueueGlobal(new SpecialPing());
            requeued = true;
        });

        sender.Events.Queue(new Ping(), EventRoute.Parent);
        sender.Events.QueueGlobal(new SpecialPing());
        removed.Events.Queue(new Ping(), EventRoute.Parent);
        removed.Remove();
        parent.Entities.Update(0);
        Assert.Empty(_log);

        _typeO.Context.ProcessGame();

        Assert.Equal(2, _log.Count);
        Assert.Same(sender, _log[0].Event.Sender);
        Assert.IsType<Ping>(_log[0].Event);
        Assert.IsType<SpecialPing>(_log[1].Event);
        Assert.Equal(1, _typeO.Context.Events.QueuedCount);

        _typeO.Context.ProcessGame();
        Assert.Equal(3, _log.Count);
        Assert.Equal(0, _typeO.Context.Events.QueuedCount);
    }

    [Fact]
    public void SubscriptionsAreRemovedWhenTheObjectIsCleanedUpOrDisposed()
    {
        var sender = Create();
        var listener = Create();
        listener.ListenGlobal<Ping>();
        var subscription = sender.Events.SubscribeGlobal<Ping>(e => _log.Add((e, sender)));

        subscription.Dispose();
        listener.Remove();
        _game.Scene.Entities.Update(0);
        _typeO.Context.Events.EmitGlobal(new Ping());

        Assert.Empty(_log);
        Assert.Throws<InvalidOperationException>(() => listener.Events.EmitGlobal(new Ping()));
    }

    [Fact]
    public void ParentIsNotifiedWhenChildrenAreAddedAndRemoved()
    {
        var parent = Create();
        var events = new List<TypeOEvent>();
        parent.Events.Subscribe<ChildAddedEvent>(events.Add);
        parent.Events.Subscribe<ChildRemovedEvent>(events.Add);

        var child = Create(parent);
        child.Remove();
        parent.Entities.Update(0);

        Assert.Collection(events,
            e => Assert.Same(child, Assert.IsType<ChildAddedEvent>(e).Child),
            e =>
            {
                var removed = Assert.IsType<ChildRemovedEvent>(e);
                Assert.Same(child, removed.Child);
                Assert.Same(parent, removed.Parent);
                Assert.False(child.Initialized);
            });
    }

    [Fact]
    public void SceneAndGameLifecycleEventsAreSentGlobally()
    {
        SceneChangedEvent changed = null;
        using var subscription = _typeO.Context.Events.SubscribeGlobal<SceneChangedEvent>(e => changed = e);

        var other = _game.Scenes.SetScene<OtherScene>();

        Assert.Same(_game.Scene, changed.From);
        Assert.Same(other, changed.To);
        Assert.IsType<GameStartedEvent>(Assert.Single(_game.Lifecycle));

        _typeO.Context.Cleanup();
        Assert.IsType<GameExitingEvent>(_game.Lifecycle[1]);
    }
}
