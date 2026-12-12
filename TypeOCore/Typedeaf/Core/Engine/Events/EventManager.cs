using System.Collections.Concurrent;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;

namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// Sends events between TypeO objects of a <see cref="Context"/>. Global events reach every global subscriber in the
    /// game, local events travel through the object hierarchy (see <see cref="EventRoute"/>).
    /// </summary>
    /// <remarks>
    /// Objects normally use their <see cref="TypeOObject.Events"/> instead of this class directly. Emitting invokes
    /// handlers immediately on the calling thread; queuing defers delivery to <see cref="DispatchQueued"/>, which the
    /// context calls on the update thread at the start of every frame.
    /// </remarks>
    public sealed class EventManager
    {
        private readonly record struct PendingEvent(TypeOEvent Event, TypeOObject Sender, EventRoute Route, bool Global);

        private readonly EventHandlerTable _global = new();
        private readonly ConcurrentQueue<PendingEvent> _queue = new();
        private readonly object _hierarchyLock = new();
        private readonly HashSet<TypeOObject> _attached = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<TypeOObject, TypeOObject> _parents = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<TypeOObject, List<TypeOObject>> _children = new(ReferenceEqualityComparer.Instance);

        internal EventManager()
        {
        }

        /// <summary>Gets the number of events waiting for <see cref="DispatchQueued"/>.</summary>
        public int QueuedCount => _queue.Count;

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
        public void QueueGlobal(TypeOEvent evt) => Queue(evt, null, EventRoute.None, true);

        /// <summary>
        /// Sends every event queued before this call. Events queued while dispatching are sent on the next call.
        /// Local events whose sender has been cleaned up or destroyed are dropped.
        /// </summary>
        public void DispatchQueued()
        {
            var count = _queue.Count;
            for (var i = 0; i < count && _queue.TryDequeue(out var pending); i++)
            {
                if (pending.Global)
                    EmitGlobal(pending.Event, pending.Sender);
                else if (IsAttached(pending.Sender))
                    EmitLocal(pending.Event, pending.Sender, pending.Route);
            }
        }

        internal EventSubscription SubscribeGlobal<T>(Action<T> handler, ObjectEvents owner) where T : TypeOEvent
            => _global.Add(handler, owner);

        internal bool UnsubscribeGlobal(Type eventType, Delegate handler, ObjectEvents owner)
            => _global.Remove(eventType, handler, owner);

        internal void RemoveGlobalSubscriptions(ObjectEvents owner) => _global.RemoveOwner(owner);

        internal bool EmitGlobal(TypeOEvent evt, TypeOObject sender)
        {
            Prepare(evt, sender, EventRoute.None, true);
            _global.Dispatch(evt);
            return evt.Handled;
        }

        internal bool EmitLocal(TypeOEvent evt, TypeOObject sender, EventRoute route)
        {
            Prepare(evt, sender, route, false);
            foreach (var target in ResolveTargets(sender, route))
            {
                if (evt.Handled)
                    break;
                target.EventsIfCreated?.Local.Dispatch(evt);
            }
            return evt.Handled;
        }

        internal void Queue(TypeOEvent evt, TypeOObject sender, EventRoute route, bool global)
        {
            ArgumentNullException.ThrowIfNull(evt);
            _queue.Enqueue(new PendingEvent(evt, sender, route, global));
        }

        internal void Attach(TypeOObject obj)
        {
            lock (_hierarchyLock)
            {
                if (!_attached.Add(obj))
                    return;
                var parent = (obj as IHasParent)?.Parent;
                if (parent != null)
                {
                    _parents[obj] = parent;
                    if (!_children.TryGetValue(parent, out var siblings))
                        _children.Add(parent, siblings = new List<TypeOObject>());
                    siblings.Add(obj);
                }
            }
            obj.EventManager = this;
        }

        internal void Detach(TypeOObject obj)
        {
            TypeOObject removedFrom = null;
            lock (_hierarchyLock)
            {
                if (_attached.Contains(obj) && _parents.TryGetValue(obj, out var parent) && _attached.Contains(parent))
                    removedFrom = parent;
            }
            if (removedFrom?.EventsIfCreated != null)
                EmitLocal(new ChildRemovedEvent(removedFrom, obj), obj, EventRoute.Parent);

            lock (_hierarchyLock)
            {
                _attached.Remove(obj);
                if (_parents.Remove(obj, out var parent) && _children.TryGetValue(parent, out var siblings))
                {
                    siblings.Remove(obj);
                    if (siblings.Count == 0)
                        _children.Remove(parent);
                }
            }
            if (obj.EventsIfCreated is { } events)
            {
                events.Local.Clear();
                _global.RemoveOwner(events);
            }
            if (ReferenceEquals(obj.EventManager, this))
                obj.EventManager = null;
        }

        internal void NotifyChildAdded(TypeOObject child)
        {
            TypeOObject parent;
            lock (_hierarchyLock)
            {
                if (!_attached.Contains(child) || !_parents.TryGetValue(child, out parent))
                    return;
            }
            if (parent.EventsIfCreated != null)
                EmitLocal(new ChildAddedEvent(parent, child), child, EventRoute.Parent);
        }

        internal bool IsAttached(TypeOObject obj)
        {
            lock (_hierarchyLock)
                return obj != null && _attached.Contains(obj);
        }

        private List<TypeOObject> ResolveTargets(TypeOObject sender, EventRoute route)
        {
            var targets = new List<TypeOObject>();
            lock (_hierarchyLock)
            {
                if (route.HasFlag(EventRoute.Self))
                    targets.Add(sender);

                var parent = (sender as IHasParent)?.Parent ?? _parents.GetValueOrDefault(sender);
                if (route.HasFlag(EventRoute.Parent) && parent != null)
                    targets.Add(parent);

                if (route.HasFlag(EventRoute.Siblings) && parent != null && _children.TryGetValue(parent, out var siblings))
                {
                    foreach (var sibling in siblings)
                        if (!ReferenceEquals(sibling, sender))
                            targets.Add(sibling);
                }

                if (route.HasFlag(EventRoute.Descendants))
                    AddDescendants(sender, targets, new HashSet<TypeOObject>(ReferenceEqualityComparer.Instance) { sender });
            }
            return targets;
        }

        private void AddDescendants(TypeOObject obj, List<TypeOObject> targets, HashSet<TypeOObject> visited)
        {
            if (!_children.TryGetValue(obj, out var children))
                return;
            foreach (var child in children)
            {
                if (!visited.Add(child))
                    continue;
                targets.Add(child);
                AddDescendants(child, targets, visited);
            }
        }

        private static void Prepare(TypeOEvent evt, TypeOObject sender, EventRoute route, bool global)
        {
            ArgumentNullException.ThrowIfNull(evt);
            evt.Sender = sender;
            evt.Route = route;
            evt.IsGlobal = global;
            evt.Handled = false;
        }
    }
}
