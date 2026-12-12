namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// The event endpoint of a <see cref="TypeOObject"/>, used to subscribe to and send local and global events.
    /// </summary>
    /// <remarks>
    /// Local subscriptions receive events sent to this object through the hierarchy (<see cref="EventRoute"/>).
    /// Global subscriptions receive every global event of the subscribed type in the game. All subscriptions are
    /// removed automatically when the object is cleaned up or destroyed. Sending events and subscribing globally
    /// require the object to be initialized in a context, so do it from Initialize rather than the constructor.
    /// </remarks>
    public sealed class ObjectEvents
    {
        private readonly TypeOObject _owner;

        internal EventHandlerTable Local { get; } = new();

        internal ObjectEvents(TypeOObject owner)
        {
            _owner = owner;
        }

        /// <summary>Subscribes to local events of type <typeparamref name="T"/> (and derived types) routed to this object.</summary>
        /// <returns>A subscription that unsubscribes the handler when disposed.</returns>
        public IDisposable Subscribe<T>(Action<T> handler) where T : TypeOEvent
            => Local.Add(handler, this);

        /// <summary>Removes a handler added with <see cref="Subscribe{T}(Action{T})"/>.</summary>
        /// <returns><see langword="true"/> if the handler was found and removed.</returns>
        public bool Unsubscribe<T>(Action<T> handler) where T : TypeOEvent
            => Local.Remove(typeof(T), handler, this);

        /// <summary>Subscribes to global events of type <typeparamref name="T"/> (and derived types) sent anywhere in the game.</summary>
        /// <returns>A subscription that unsubscribes the handler when disposed.</returns>
        public IDisposable SubscribeGlobal<T>(Action<T> handler) where T : TypeOEvent
            => Manager.SubscribeGlobal(handler, this);

        /// <summary>Removes a handler added with <see cref="SubscribeGlobal{T}(Action{T})"/>.</summary>
        /// <returns><see langword="true"/> if the handler was found and removed.</returns>
        public bool UnsubscribeGlobal<T>(Action<T> handler) where T : TypeOEvent
            => _owner.EventManager?.UnsubscribeGlobal(typeof(T), handler, this) ?? false;

        /// <summary>Removes every local and global subscription owned by this object.</summary>
        public void UnsubscribeAll()
        {
            Local.Clear();
            _owner.EventManager?.RemoveGlobalSubscriptions(this);
        }

        /// <summary>Immediately sends a local event from this object along <paramref name="route"/>.</summary>
        /// <returns><see langword="true"/> if a handler marked the event as handled.</returns>
        public bool Emit(TypeOEvent evt, EventRoute route = EventRoute.Self)
            => Manager.EmitLocal(evt, _owner, route);

        /// <summary>Queues a local event from this object, sent along <paramref name="route"/> at the start of the next frame.</summary>
        /// <remarks>The event is dropped if this object is cleaned up or destroyed before it is sent.</remarks>
        public void Queue(TypeOEvent evt, EventRoute route = EventRoute.Self)
            => Manager.Queue(evt, _owner, route, false);

        /// <summary>Immediately sends a global event from this object.</summary>
        /// <returns><see langword="true"/> if a handler marked the event as handled.</returns>
        public bool EmitGlobal(TypeOEvent evt)
            => Manager.EmitGlobal(evt, _owner);

        /// <summary>Queues a global event from this object, sent at the start of the next frame.</summary>
        public void QueueGlobal(TypeOEvent evt)
            => Manager.Queue(evt, _owner, EventRoute.None, true);

        private EventManager Manager => _owner.EventManager
            ?? throw new InvalidOperationException($"'{_owner.GetType().FullName}' must be initialized in a context to send events or subscribe globally.");
    }
}
