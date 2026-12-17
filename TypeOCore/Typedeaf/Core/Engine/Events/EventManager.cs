using System.Collections.Concurrent;
using System.Threading;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;

namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// Sends events between TypeO objects of a <see cref="Context"/>. Global events reach every global subscriber in the
    /// game, local events reach only the emitting endpoint and its direct subscribers.
    /// </summary>
    /// <remarks>
    /// Objects normally use their <see cref="TypeOObject.Events"/> instead of this class directly. Emitting invokes
    /// handlers immediately on the calling thread; queuing defers delivery to <see cref="DispatchQueued"/>, which the
    /// context calls on the update thread at the start of every frame.
    /// </remarks>
    public sealed class EventManager
    {
        private readonly record struct PendingEvent(TypeOEvent Event, TypeOObject Sender, bool Global, EventSignal Signal = null);

        private readonly EventHandlerTable _global = new();
        private readonly ConcurrentDictionary<string, EventHandlerTable> _globalSignals = new(StringComparer.Ordinal);
        private readonly ConcurrentQueue<PendingEvent> _queue = new();
        private readonly object _attachmentLock = new();
        private readonly HashSet<TypeOObject> _attached = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<TypeOObject, TypeOObject> _parents = new(ReferenceEqualityComparer.Instance);
        private long _frameNumber;

        internal EventManager()
        {
        }

        /// <summary>Gets the number of events waiting for <see cref="DispatchQueued"/>.</summary>
        public int QueuedCount => _queue.Count;
        /// <summary>Gets the current frame number, advanced whenever queued events are dispatched.</summary>
        public long FrameNumber => Interlocked.Read(ref _frameNumber);

        /// <summary>Subscribes a handler, not owned by any object, to a global event type and its derived types.</summary>
        /// <returns>A subscription that unsubscribes the handler when disposed.</returns>
        public IDisposable SubscribeGlobal<T>(Action<T> handler) where T : TypeOEvent
            => _global.Add(handler, null);

        /// <summary>Removes a handler added with <see cref="SubscribeGlobal{T}(Action{T})"/>.</summary>
        /// <returns><see langword="true"/> if the handler was found and removed.</returns>
        public bool UnsubscribeGlobal<T>(Action<T> handler) where T : TypeOEvent
            => _global.Remove(typeof(T), handler, null);

        /// <summary>Immediately sends a global event without a sender.</summary>
        /// <returns><see langword="true"/> if a handler marked the event as handled.</returns>
        public bool EmitGlobal(TypeOEvent evt) => EmitGlobal(evt, null);

        /// <summary>Queues a global event without a sender, to be sent on the next <see cref="DispatchQueued"/>.</summary>
        public void QueueGlobal(TypeOEvent evt) => Queue(evt, null, true);

        /// <summary>
        /// Sends every event queued before this call. Events queued while dispatching are sent on the next call.
        /// Local events whose sender has been cleaned up or destroyed are dropped.
        /// </summary>
        public void DispatchQueued()
        {
            Interlocked.Increment(ref _frameNumber);
            var count = _queue.Count;
            for (var i = 0; i < count && _queue.TryDequeue(out var pending); i++)
            {
                if (pending.Signal != null)
                {
                    if (IsAttached(pending.Sender))
                        EmitSignal(pending.Signal, pending.Event);
                }
                else if (pending.Global)
                    EmitGlobal(pending.Event, pending.Sender);
                else if (IsAttached(pending.Sender))
                    EmitLocal(pending.Event, pending.Sender);
            }
        }

        internal EventSubscription SubscribeGlobal<T>(Action<T> handler, ObjectEvents owner) where T : TypeOEvent
            => _global.Add(handler, owner);

        internal bool UnsubscribeGlobal(Type eventType, Delegate handler, ObjectEvents owner)
            => _global.Remove(eventType, handler, owner);

        internal EventSubscription SubscribeGlobalSignal<T>(string name, Action<T> handler, ObjectEvents owner) where T : TypeOEvent
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return _globalSignals.GetOrAdd(name, _ => new EventHandlerTable()).Add(handler, owner);
        }

        internal bool UnsubscribeGlobalSignal(string name, Type eventType, Delegate handler, ObjectEvents owner)
            => _globalSignals.TryGetValue(name, out var table) && table.Remove(eventType, handler, owner);

        internal void RemoveGlobalSubscriptions(ObjectEvents owner)
        {
            _global.RemoveOwner(owner);
            foreach (var table in _globalSignals.Values)
                table.RemoveOwner(owner);
        }

        internal bool EmitSignal(EventSignal signal, TypeOEvent evt)
        {
            var sender = signal.Owner.Owner;
            Prepare(evt, sender, signal.Global);
            if (signal.Global)
            {
                if (_globalSignals.TryGetValue(signal.Name, out var global))
                    global.Dispatch(evt);
                _global.Dispatch(evt);
            }
            else
            {
                signal.Local.Dispatch(evt);
                sender.EventsIfCreated?.Local.Dispatch(evt);
            }
            return evt.Handled;
        }

        internal void QueueSignal(EventSignal signal, TypeOEvent evt)
        {
            ArgumentNullException.ThrowIfNull(evt);
            _queue.Enqueue(new PendingEvent(evt, signal.Owner.Owner, signal.Global, signal));
        }

        internal bool EmitGlobal(TypeOEvent evt, TypeOObject sender)
        {
            Prepare(evt, sender, true);
            _global.Dispatch(evt);
            return evt.Handled;
        }

        internal bool EmitLocal(TypeOEvent evt, TypeOObject sender)
        {
            Prepare(evt, sender, false);
            sender.EventsIfCreated?.Local.Dispatch(evt);
            return evt.Handled;
        }

        internal void Queue(TypeOEvent evt, TypeOObject sender, bool global)
        {
            ArgumentNullException.ThrowIfNull(evt);
            _queue.Enqueue(new PendingEvent(evt, sender, global));
        }

        internal void Attach(TypeOObject obj)
        {
            obj.Events.BindSignals();
            lock (_attachmentLock)
            {
                if (!_attached.Add(obj))
                    return;
                var parent = (obj as IHasParent)?.Parent;
                if (parent != null)
                    _parents[obj] = parent;
            }
            obj.EventManager = this;
        }

        internal void Detach(TypeOObject obj)
        {
            TypeOObject removedFrom = null;
            lock (_attachmentLock)
            {
                if (_attached.Contains(obj) && _parents.TryGetValue(obj, out var parent) && _attached.Contains(parent))
                    removedFrom = parent;
            }
            if (removedFrom is IHasEntities container)
                EmitSignal(container.ChildRemoved, new ChildRemovedEvent(removedFrom, obj));

            lock (_attachmentLock)
            {
                _attached.Remove(obj);
                _parents.Remove(obj);
            }
            if (obj.EventsIfCreated is { } events)
            {
                events.Local.Clear();
                events.ClearSignals();
                events.ClearExternalSubscriptions();
                RemoveGlobalSubscriptions(events);
            }
            if (ReferenceEquals(obj.EventManager, this))
                obj.EventManager = null;
        }

        internal void NotifyChildAdded(TypeOObject child)
        {
            TypeOObject parent;
            lock (_attachmentLock)
            {
                if (!_attached.Contains(child) || !_parents.TryGetValue(child, out parent) || !_attached.Contains(parent))
                    return;
            }
            if (parent is IHasEntities container)
                EmitSignal(container.ChildAdded, new ChildAddedEvent(parent, child));
        }

        internal bool IsAttached(TypeOObject obj)
        {
            lock (_attachmentLock)
                return obj != null && _attached.Contains(obj);
        }

        private static void Prepare(TypeOEvent evt, TypeOObject sender, bool global)
        {
            ArgumentNullException.ThrowIfNull(evt);
            evt.Sender = sender;
            evt.IsGlobal = global;
            evt.Handled = false;
        }
    }
}
