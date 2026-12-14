namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    internal sealed class EventSubscription : IDisposable
    {
        internal Type EventType { get; init; }
        internal Delegate Handler { get; init; }
        internal Action<TypeOEvent> Invoke { get; init; }
        internal ObjectEvents Owner { get; init; }
        internal EventHandlerTable Table { get; init; }
        internal volatile bool Active = true;

        public void Dispose() => Table.Remove(this);
    }

    /// <summary>Thread-safe handler storage keyed by event type. Dispatch also reaches handlers of base event types.</summary>
    internal sealed class EventHandlerTable
    {
        private readonly object _lock = new();
        private readonly Dictionary<Type, List<EventSubscription>> _handlers = new();

        internal EventSubscription Add<T>(Action<T> handler, ObjectEvents owner) where T : TypeOEvent
        {
            ArgumentNullException.ThrowIfNull(handler);
            var subscription = new EventSubscription
            {
                EventType = typeof(T),
                Handler = handler,
                Invoke = e => handler((T)e),
                Owner = owner,
                Table = this
            };
            lock (_lock)
            {
                if (!_handlers.TryGetValue(typeof(T), out var list))
                    _handlers.Add(typeof(T), list = new List<EventSubscription>());
                list.Add(subscription);
            }
            return subscription;
        }

        internal bool Remove(Type eventType, Delegate handler, ObjectEvents owner)
        {
            lock (_lock)
            {
                if (!_handlers.TryGetValue(eventType, out var list))
                    return false;
                var index = list.FindIndex(s => ReferenceEquals(s.Owner, owner) && Equals(s.Handler, handler));
                if (index < 0)
                    return false;
                list[index].Active = false;
                list.RemoveAt(index);
                return true;
            }
        }

        internal void Remove(EventSubscription subscription)
        {
            lock (_lock)
            {
                subscription.Active = false;
                if (_handlers.TryGetValue(subscription.EventType, out var list))
                    list.Remove(subscription);
            }
        }

        internal void RemoveOwner(ObjectEvents owner)
        {
            lock (_lock)
            {
                foreach (var list in _handlers.Values)
                {
                    list.RemoveAll(s =>
                    {
                        if (!ReferenceEquals(s.Owner, owner))
                            return false;
                        s.Active = false;
                        return true;
                    });
                }
            }
        }

        internal void Clear()
        {
            lock (_lock)
            {
                foreach (var list in _handlers.Values)
                    foreach (var subscription in list)
                        subscription.Active = false;
                _handlers.Clear();
            }
        }

        /// <summary>Invokes handlers, most derived event type first, until the event is handled.</summary>
        internal void Dispatch(TypeOEvent evt)
        {
            List<EventSubscription> snapshot = null;
            lock (_lock)
            {
                if (_handlers.Count == 0)
                    return;
                for (var type = evt.GetType(); type != null && typeof(TypeOEvent).IsAssignableFrom(type); type = type.BaseType)
                {
                    if (_handlers.TryGetValue(type, out var list) && list.Count > 0)
                        (snapshot ??= new List<EventSubscription>()).AddRange(list);
                }
            }
            if (snapshot == null)
                return;

            foreach (var subscription in snapshot)
            {
                if (evt.Handled)
                    return;
                // Skip handlers unsubscribed by an earlier handler during this dispatch
                if (subscription.Active)
                    subscription.Invoke(evt);
            }
        }
    }
}
