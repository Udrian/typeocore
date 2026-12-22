using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces;
using TypeOEngine.Typedeaf.Core.Interfaces;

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
        public int DrawCalls { get; private set; }
        public int UpdateCalls { get; private set; }
        protected override void Initialize() => base.Initialize();
        protected override void Cleanup() { }
        public override void Update(double dt) => UpdateCalls++;
        public override void Draw() => DrawCalls++;
        public override void OnExit(Scene to) { }
        public override void OnEnter(Scene from) { }
    }

    public class OtherScene : EventScene { }

    public class LeafData : EntityData
    {
        protected override void Initialize() { }
    }

    public class Node : Entity
    {
        [TypeOEvent]
        public EventSignal<Ping> Pulse { get; private set; }

        [TypeOEvent]
        public EventSignal<Ping> OtherPulse { get; } = new();

        [TypeOEvent(Global = true)]
        public EventSignal<Ping> GlobalPulse { get; private set; }

        [TypeOEvent(Global = true)]
        public EventSignal<Ping> OtherGlobalPulse { get; private set; }

        public EventSignal<Ping> Unexposed { get; } = new();

        [TypeOEvent]
        protected EventSignal<Ping> PrivatePulse { get; } = new();

        public bool SignalsReady { get; private set; }

        protected override void Initialize()
        {
            SignalsReady = Pulse != null && ChildAdded != null && GlobalPulse != null;
            base.Initialize();
        }

        public List<(TypeOEvent Event, Node Receiver)> Log { get; set; }

        public void Listen<T>(bool handle = false) where T : TypeOEvent
            => Events.Subscribe<T>(e => { Log.Add((e, this)); e.Handled = handle; });

        public void ListenGlobal<T>(bool handle = false) where T : TypeOEvent
            => Events.SubscribeGlobal<T>(e => { Log.Add((e, this)); e.Handled = handle; });

        protected override void Cleanup() => base.Cleanup();
    }

    public class Ping : TypeOEvent { }
    public class SpecialPing : Ping { }

    public class InputNode : Entity, IUpdatable
    {
        public bool Pause { get; set; }
        public int PauseCalls { get; private set; }
        public int UpdateCalls { get; private set; }
        public Ping Received { get; private set; }
        public void Update(double dt) => UpdateCalls++;

        [TypeOEventHandler("Pause")]
        public void PauseUpdates() { PauseCalls++; Pause = true; }

        [TypeOEventHandler]
        public void Receive(Ping evt) => Received = evt;

        [TypeOEventHandler]
        public void Fail() => throw new ApplicationException("Input failed.");

        [TypeOEventHandler]
        protected void PrivateInput() { }
    }

    public class InputDrawable : Drawable
    {
        public int DrawCalls { get; private set; }
        protected override void Initialize() { }
        protected override void Cleanup() { }
        public override void Draw(ICanvas canvas) => DrawCalls++;
    }
    public interface IInputContract
    {
        [TypeOEventHandler("Contract")]
        void Trigger();
        [TypeOEventHandler("ContractPayload")]
        void Receive(Ping evt);
    }

    public class DerivedInputNode : InputNode, IInputContract
    {
        public int ContractCalls { get; private set; }
        public Ping ContractReceived { get; private set; }
        void IInputContract.Trigger() => ContractCalls++;
        void IInputContract.Receive(Ping evt) => ContractReceived = evt;
    }

    private class InvalidInputNode : Entity
    {
        [TypeOEventHandler]
        public int Invalid() => 0;
    }

    private class AmbiguousInputNode : Entity
    {
        [TypeOEventHandler("Same")]
        public void First() { }
        [TypeOEventHandler("Same")]
        public void Second() { }
    }

    private class InvalidSignalNode : Entity
    {
        [TypeOEvent]
        public string InvalidSignal { get; set; }
    }

    private class HiddenSignalNode : Entity
    {
        public new EventSignal<ChildAddedEvent> ChildAdded { get; private set; }
    }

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
    public void LogicStateInputs_OperateOnSelectionsOnceAndValidateBeforeChangingStates()
    {
        var logic = Create().Logics.Create<SelectableStatesLogic>();
        LogicStatesEvent Select(params string[] states) => new() { States = states.ToList() };
        logic.Events.HandleInput("ActivateStates", Select("first", "second"));
        Assert.True(logic.IsStateActive("first"));
        Assert.True(logic.IsStateActive("second"));
        Assert.False(logic.IsStateActive("other"));
        Assert.Equal(2, logic.EnterCalls);
        logic.Events.HandleInput("ToggleStates", Select("first", "first"));
        Assert.False(logic.IsStateActive("first"));
        Assert.True(logic.IsStateActive("second"));
        Assert.Equal(1, logic.ExitCalls);
        logic.Events.HandleInput("DeactivateStates", Select("second", "second"));
        Assert.False(logic.IsStateActive("second"));
        Assert.Equal(2, logic.ExitCalls);
        foreach (var input in new[] { "ActivateStates", "DeactivateStates", "ToggleStates" })
        {
            logic.Events.HandleInput(input, Select());
            Assert.Throws<InvalidOperationException>(() => logic.Events.HandleInput(input, Select("first", "missing")));
            Assert.False(logic.IsStateActive("first"));
        }
        Assert.Equal(2, logic.EnterCalls);
        Assert.Equal(2, logic.ExitCalls);
        Assert.Throws<ArgumentNullException>(() => logic.ActivateStates(new LogicStatesEvent { States = null }));
        Assert.Throws<ArgumentException>(() => logic.ToggleStates(Select("")));
        logic.Events.HandleInput("ActivateStates", Select("first"));
        logic.LogicManager.Destroy(logic);
        Assert.False(logic.IsStateActive("first"));
        Assert.Throws<InvalidOperationException>(() => logic.ActivateStates(Select("first")));
    }

    public sealed class SelectableStatesLogic : Logic
    {
        public int EnterCalls, ExitCalls;
        protected override void Initialize()
        {
            foreach (var id in new[] { "first", "second", "other" })
                DefineState(id, false, () => EnterCalls++, _ => { }, () => ExitCalls++);
        }
        protected override void Cleanup() { }
        public override void Update(double dt) { }
    }

    [Fact]
    public void LogicChildren_AreInitializedUpdatedAndDestroyedWithTheirOwner()
    {
        var parent = _game.Scene.Logics.Create<ParentLogicWithChild>(id: "parent");
        var child = parent.Child;
        var manager = parent.Logics;
        Assert.Same(parent, child.Parent);
        Assert.Same(manager, child.LogicManager);
        Assert.Same(_game.ContentLoader, child.ContentLoader);
        Assert.Same(child, manager.GetLogicByID<ChildLogic>($"{_game.Scene.ID}/parent/child"));

        _game.Scene.UpdateLoop.Update(0);
        _game.Scene.UpdateLoop.Update(0);
        Assert.True(child.UpdateCount > 0);
        _game.Scene.Logics.Destroy(parent);
        Assert.False(child.Initialized);
        Assert.True(child.CleanedUp);
        Assert.False(manager.Initialized);
        Assert.Null(_typeO.Context.GetTypeOObjectByID<ChildLogic>($"{_game.Scene.ID}/parent/child"));
        Assert.Throws<InvalidOperationException>(() => parent.Logics);
    }

    public class ParentLogicWithChild : Logic
    {
        public ChildLogic Child { get; private set; }
        protected override void Initialize() => Child = Logics.Create<ChildLogic>(id: "child");
        protected override void Cleanup() { }
        public override void Update(double dt) { }
    }

    public class ChildLogic : Logic
    {
        public int UpdateCount { get; private set; }
        public bool CleanedUp { get; private set; }
        protected override void Initialize() { }
        protected override void Cleanup() => CleanedUp = true;
        public override void Update(double dt) => UpdateCount++;
    }

    [Fact]
    public void LogicChildren_AreCleanedUpWhenParentInitializationFails()
    {
        var before = _typeO.Context.ListAllTypeOObjects().Count;
        Assert.Throws<InvalidOperationException>(() => _game.Scene.Logics.Create<FailingParentLogic>(id: "failure"));
        Assert.Equal(before, _typeO.Context.ListAllTypeOObjects().Count);
        Assert.Null(_typeO.Context.GetTypeOObjectByID<ChildLogic>($"{_game.Scene.ID}/failure/child"));
    }

    public class FailingParentLogic : Logic
    {
        protected override void Initialize()
        {
            Logics.Create<ChildLogic>(id: "child");
            throw new InvalidOperationException("Initialization failed.");
        }
        protected override void Cleanup() { }
        public override void Update(double dt) { }
    }

    [Fact]
    public void LogicChildren_ResolveDataFromAncestorEntity()
    {
        var entity = _game.Scene.Entities.Create<Node>("entity");
        var data = entity.CreateData<LeafData>();
        var parent = entity.Logics.Create<ChildLogic>(id: "parent");
        var child = parent.Logics.Create<InjectingChildLogic>(id: "child");
        Assert.Same(data, child.Data);
        entity.Logics.Destroy(parent);
        Assert.True(data.Initialized);
    }

    public class InjectingChildLogic : Logic
    {
        [TypeOInject] public LeafData Data { get; private set; }
        protected override void Initialize() { }
        protected override void Cleanup() { }
        public override void Update(double dt) { }
    }

    [Fact]
    public void ClearingScenes_CleansUpNestedLogic()
    {
        var parent = _game.Scene.Logics.Create<ParentLogicWithChild>(id: "parent");
        var child = parent.Child;
        var entity = _game.Scene.Entities.Create<Node>("entity");
        var entityLogic = entity.Logics.Create<ChildLogic>(id: "entity-logic");
        _game.Scenes.ClearScenes();
        Assert.False(parent.Initialized);
        Assert.False(child.Initialized);
        Assert.True(child.CleanedUp);
        Assert.False(entityLogic.Initialized);
        Assert.True(entityLogic.CleanedUp);
    }

    [Fact]
    public void DefaultInputsFollowDrawableAndUpdatableContractsAndAcceptAnySignal()
    {
        var sender = Create();
        var scene = _game.Scene;
        var drawable = scene.Drawables.Create<InputDrawable>();
        var updatable = scene.Entities.Create<InputNode>();
        Assert.Equal(new[] { "Hide", "Show" }, EventInput.GetDefinitions(drawable.GetType()).Select(input => input.Name));
        Assert.Empty(EventInput.GetDefinitions(typeof(LeafData)));
        scene.Events.SubscribeTo(sender.Pulse, evt =>
        {
            drawable.Events.HandleInput("Hide", evt);
        });
        scene.Events.SubscribeTo(sender.OtherPulse, evt =>
        {
            drawable.Events.HandleInput("Show", evt);
        });
        scene.Events.SubscribeTo(sender.GlobalPulse, evt =>
        {
            updatable.Events.HandleInput("Pause", evt);
        });
        scene.Events.SubscribeTo(sender.OtherGlobalPulse, evt =>
        {
            updatable.Events.HandleInput("Unpause", evt);
        });
        sender.Pulse.Emit(new Ping());
        Assert.True(drawable.Hidden);
        scene.DrawStack.Draw(null);
        Assert.Contains(drawable, scene.DrawStack.GetDrawablesInInsertionOrder());
        scene.DrawStack.Draw(null);
        Assert.Equal(0, drawable.DrawCalls);
        sender.OtherPulse.Emit(new SpecialPing());
        Assert.False(drawable.Hidden);
        scene.DrawStack.Draw(null);
        Assert.Equal(1, drawable.DrawCalls);
        sender.GlobalPulse.Emit(new Ping());
        Assert.True(updatable.Pause);
        Assert.Equal(1, updatable.PauseCalls);
        scene.UpdateLoop.Update(0.1);
        scene.UpdateLoop.Update(0.1);
        Assert.Equal(0, updatable.UpdateCalls);
        sender.OtherGlobalPulse.Queue(new Ping());
        _typeO.Context.Events.DispatchQueued();
        Assert.False(updatable.Pause);
        scene.UpdateLoop.Update(0.1);
        Assert.Equal(1, updatable.UpdateCalls);
    }

    [Fact]
    public void AttributedInputsValidatePayloadsAndPropagateHandlerErrors()
    {
        var receiver = _game.Scene.Entities.Create<DerivedInputNode>();
        Assert.DoesNotContain(EventInput.GetDefinitions(receiver.GetType()), input => input.Name == "PrivateInput");
        var evt = new SpecialPing();
        receiver.Events.HandleInput("Receive", evt);
        Assert.Same(evt, receiver.Received);
        receiver.Events.HandleInput("Contract", evt);
        Assert.Equal(1, receiver.ContractCalls);
        receiver.Events.HandleInput("ContractPayload", evt);
        Assert.Same(evt, receiver.ContractReceived);
        Assert.Throws<InvalidOperationException>(() => receiver.Events.HandleInput("Receive", new GameStartedEvent()));
        Assert.Throws<InvalidOperationException>(() => receiver.Events.HandleInput("Missing", evt));
        Assert.Throws<ApplicationException>(() => receiver.Events.HandleInput("Fail", evt));
        Assert.Throws<InvalidOperationException>(() => EventInput.GetDefinitions(typeof(InvalidInputNode)));
        Assert.Throws<InvalidOperationException>(() => EventInput.GetDefinitions(typeof(AmbiguousInputNode)));
        _typeO.Context.DestroyObject(receiver);
        Assert.Throws<InvalidOperationException>(() => receiver.Events.HandleInput("Receive", evt));
    }

    [Fact]
    public void AttributedSignalsBindBeforeInitializeAndKeepSamePayloadPropertiesIndependent()
    {
        var parent = Create();
        var sender = Create(parent);
        var sibling = Create(parent);
        var child = Create(sender);
        var unrelated = Create();
        var receivers = new List<Node>();
        var other = 0;
        foreach (var node in new[] { sender, parent, sibling, child, unrelated })
        {
            node.Pulse.Subscribe(_ => receivers.Add(node));
            node.OtherPulse.Subscribe(_ => other++);
        }
        Assert.True(sender.SignalsReady);
        var evt = new SpecialPing();
        sender.Pulse.Emit(evt);
        Assert.Equal(new[] { sender }, receivers);
        Assert.Equal(0, other);
        Assert.Same(sender, evt.Sender);
        Assert.False(evt.IsGlobal);
        sender.OtherPulse.Emit(new Ping());
        Assert.Equal(1, other);
        receivers.Clear();
        sender.Pulse.Queue(new Ping());
        Assert.Empty(receivers);
        _typeO.Context.Events.DispatchQueued();
        Assert.Equal(new[] { sender }, receivers);
    }

    [Fact]
    public void NamedGlobalSignalsAndQueuedSignalsRespectIdentityAndCleanup()
    {
        var sender = Create();
        var listener = Create();
        var calls = 0;
        var rawCalls = 0;
        var localCalls = 0;
        var otherGlobalCalls = 0;
        listener.GlobalPulse.Subscribe(_ => calls++);
        listener.OtherGlobalPulse.Subscribe(_ => otherGlobalCalls++);
        listener.OtherPulse.Subscribe(_ => localCalls++);
        listener.Events.SubscribeGlobal<Ping>(_ => rawCalls++);
        var evt = new Ping();
        sender.GlobalPulse.Queue(evt);
        Assert.Equal(0, calls);
        _typeO.Context.Events.DispatchQueued();
        Assert.Equal(1, calls);
        Assert.Equal(1, rawCalls);
        Assert.Equal(0, localCalls);
        Assert.Equal(0, otherGlobalCalls);
        Assert.True(evt.IsGlobal);
        sender.GlobalPulse.Queue(new Ping());
        _typeO.Context.DestroyObject(sender);
        _typeO.Context.Events.DispatchQueued();
        Assert.Equal(1, calls);
        Assert.Throws<InvalidOperationException>(() => sender.GlobalPulse.Emit(new Ping()));
        _typeO.Context.DestroyObject(listener);
        var other = Create();
        other.GlobalPulse.Emit(new Ping());
        Assert.Equal(1, calls);
        Assert.Equal(1, rawCalls);
    }

    [Fact]
    public void SignalSubscriptionsAreOwnedAndCanBeDisposedOrRemoved()
    {
        var source = Create();
        var owner = Create();
        var calls = 0;
        Action<Ping> handler = _ => calls++;
        using (source.Pulse.Subscribe(handler))
            source.Pulse.Emit(new Ping());
        source.Pulse.Emit(new Ping());
        Assert.Equal(1, calls);
        source.Pulse.Subscribe(handler);
        Assert.True(source.Pulse.Unsubscribe(handler));
        owner.Events.SubscribeTo(source.Pulse, handler);
        source.Pulse.Emit(new Ping());
        Assert.Equal(2, calls);
        _typeO.Context.DestroyObject(owner);
        source.Pulse.Emit(new Ping());
        Assert.Equal(2, calls);
        source.Pulse.Subscribe(handler);
        source.Events.UnsubscribeAll();
        source.Pulse.Emit(new Ping());
        Assert.Equal(2, calls);
    }

    [Fact]
    public void PublicSignalDiscoveryExcludesUnmarkedAndNonPublicProperties()
    {
        var names = EventSignal.GetDefinitions(typeof(Node)).Select(signal => signal.Name).ToList();
        Assert.Contains(nameof(Node.Pulse), names);
        Assert.Contains(nameof(Node.ChildAdded), names);
        Assert.DoesNotContain(nameof(Node.Unexposed), names);
        Assert.DoesNotContain("PrivatePulse", names);
        Assert.Throws<InvalidOperationException>(() => EventSignal.GetDefinitions(typeof(InvalidSignalNode)));
        Assert.Throws<InvalidOperationException>(() => EventSignal.GetDefinitions(typeof(HiddenSignalNode)));
        Assert.Throws<InvalidOperationException>(() => new Node().Events.GetSignal<Ping>("Pulse"));
    }

    [Fact]
    public void DefaultChildAndSceneSignalsAreEmittedByTheSystem()
    {
        var parent = Create();
        var added = new List<ChildAddedEvent>();
        var removed = new List<ChildRemovedEvent>();
        parent.ChildAdded.Subscribe(added.Add);
        parent.ChildRemoved.Subscribe(removed.Add);
        var child = Create(parent);
        _typeO.Context.DestroyObject(child);
        Assert.Same(child, Assert.Single(added).Child);
        Assert.Same(child, Assert.Single(removed).Child);
        SceneChangedEvent changed = null;
        _game.Scene.SceneChanged.Subscribe(e => changed = e);
        var next = _game.Scenes.SetScene<OtherScene>();
        Assert.Same(next, changed.To);
    }

    [Theory]
    [InlineData(typeof(TypeOObject))]
    [InlineData(typeof(EntityData))]
    [InlineData(typeof(TypeOEngine.Typedeaf.Core.Entities.Drawables.Drawable))]
    [InlineData(typeof(Logic))]
    [InlineData(typeof(Game))]
    [InlineData(typeof(EntityList))]
    [InlineData(typeof(LogicManager))]
    public void LeafObjectsDoNotExposeChildSignals(Type type)
    {
        Assert.DoesNotContain(EventSignal.GetDefinitions(type),
            signal => signal.Name is "ChildAdded" or "ChildRemoved");
    }

    [Fact]
    public void SceneAndEntityChildSignalsNotifyForOwnedChildren()
    {
        var sceneAdded = new List<ChildAddedEvent>();
        var sceneRemoved = new List<ChildRemovedEvent>();
        _game.Scene.ChildAdded.Subscribe(sceneAdded.Add);
        _game.Scene.ChildRemoved.Subscribe(sceneRemoved.Add);
        var parent = Create();
        Assert.Same(parent, Assert.Single(sceneAdded).Child);
        var dataAdded = new List<ChildAddedEvent>();
        var dataRemoved = new List<ChildRemovedEvent>();
        parent.ChildAdded.Subscribe(dataAdded.Add);
        parent.ChildRemoved.Subscribe(dataRemoved.Add);
        var data = parent.CreateData<LeafData>();
        parent.DestroyData(data);
        Assert.Same(data, Assert.Single(dataAdded).Child);
        Assert.Same(data, Assert.Single(dataRemoved).Child);
        _typeO.Context.DestroyObject(parent);
        Assert.Same(parent, Assert.Single(sceneRemoved).Child);
    }

    [Fact]
    public void GraphSubscriptionsAreRemovedWhenTheOwnerOrSourceIsDestroyed()
    {
        var source = Create();
        var owner = Create();
        var calls = 0;
        using var subscription = owner.Events.SubscribeTo<Ping>(source, _ => calls++);
        source.Events.Emit(new Ping());
        Assert.Equal(1, calls);
        _typeO.Context.DestroyObject(owner);
        source.Events.Emit(new Ping());
        Assert.Equal(1, calls);

        var other = Create();
        other.Events.SubscribeTo<Ping>(source, _ => calls++);
        _typeO.Context.DestroyObject(source);
        source.Events.UnsubscribeAll();
        Assert.Throws<InvalidOperationException>(() => other.Events.SubscribeTo<Ping>(source, _ => { }));
    }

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
    public void LocalEventsReachOnlyTheirEndpointAndExplicitConnections()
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

        using var connection = outsider.Events.SubscribeTo<Ping>(sender,
            evt => _log.Add((evt, outsider)));
        sender.Events.Emit(new Ping());

        Assert.Equal(new[] { sender, outsider }, Receivers);

        _log.Clear();
        connection.Dispose();
        sender.Events.Emit(new Ping());
        Assert.Equal(new[] { sender }, Receivers);
        _log.Clear();
        sender.Events.Queue(new Ping());
        _typeO.Context.Events.DispatchQueued();
        Assert.Equal(new[] { sender }, Receivers);
    }

    [Fact]
    public void HandledEventStopsFurtherDelivery()
    {
        var sender = Create();
        var child = Create(sender);
        var grandchild = Create(child);
        child.Events.SubscribeTo<Ping>(sender, evt => { _log.Add((evt, child)); evt.Handled = true; });
        grandchild.Events.SubscribeTo<Ping>(sender, evt => _log.Add((evt, grandchild)));

        Assert.True(sender.Events.Emit(new Ping()));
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
        sender.Listen<Ping>();
        removed.Listen<Ping>();
        parent.ListenGlobal<SpecialPing>();
        var requeued = false;
        parent.Events.SubscribeGlobal<SpecialPing>(_ =>
        {
            if (!requeued)
                parent.Events.QueueGlobal(new SpecialPing());
            requeued = true;
        });

        sender.Events.Queue(new Ping());
        sender.Events.QueueGlobal(new SpecialPing());
        removed.Events.Queue(new Ping());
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
            e =>
            {
                Assert.Same(child, Assert.IsType<ChildAddedEvent>(e).Child);
                Assert.Same(parent, e.Sender);
                Assert.False(e.IsGlobal);
            },
            e =>
            {
                var removed = Assert.IsType<ChildRemovedEvent>(e);
                Assert.Same(child, removed.Child);
                Assert.Same(parent, removed.Parent);
                Assert.Same(parent, e.Sender);
                Assert.False(e.IsGlobal);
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
