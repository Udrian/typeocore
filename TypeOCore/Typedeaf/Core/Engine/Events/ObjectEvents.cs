namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// The event endpoint of a <see cref="TypeOObject"/>, used to subscribe to and send local and global events.
    /// </summary>
    /// <remarks>
    /// Local subscriptions receive only events emitted by this object or an explicitly subscribed source.
    /// Global subscriptions receive every global event of the subscribed type in the game. All subscriptions are
    /// removed automatically when the object is cleaned up or destroyed. Sending events and subscribing globally
    /// require the object to be initialized in a context, so do it from Initialize rather than the constructor.
    /// </remarks>
    public sealed class ObjectEvents
    {
        private readonly TypeOObject _owner;
        private readonly List<IDisposable> _externalSubscriptions = new();
        private readonly Dictionary<string, EventSignal> _signals = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Action<TypeOEvent>> _inputs = new(StringComparer.Ordinal);

        internal EventHandlerTable Local { get; } = new();
        internal TypeOObject Owner => _owner;
        /// <summary>Gets the current frame number of the owning object's context.</summary>
        public long FrameNumber => Manager.FrameNumber;

        internal void BindSignals()
        {
            foreach (var definition in EventSignal.GetDefinitions(_owner.GetType()))
            {
                var signal = (EventSignal)definition.Property.GetValue(_owner);
                if (signal == null)
                {
                    if (definition.Property.SetMethod == null)
                        throw new InvalidOperationException($"Event property '{_owner.GetType().FullName}.{definition.Name}' needs a setter or an initialized signal instance.");
                    signal = (EventSignal)Activator.CreateInstance(definition.Property.PropertyType);
                    definition.Property.SetValue(_owner, signal);
                }
                signal.Bind(this, definition);
                lock (_signals) _signals[definition.Name] = signal;
            }
            _inputs.Clear();
            foreach (var definition in EventInput.GetDefinitions(_owner.GetType()))
                _inputs.Add(definition.Name, definition.Bind(_owner));
        }

        /// <summary>Invokes a named, attributed event input with a compatible payload.</summary>
        public void HandleInput(string name, TypeOEvent evt)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(evt);
            _ = Manager;
            if (!_inputs.TryGetValue(name, out var input))
                throw new InvalidOperationException($"'{_owner.GetType().FullName}' has no initialized event input named '{name}'.");
            input(evt);
        }

        /// <summary>Gets an exposed signal by its property name and exact payload type.</summary>
        public EventSignal<T> GetSignal<T>(string name) where T : TypeOEvent
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            lock (_signals)
                if (_signals.TryGetValue(name, out var signal) && signal is EventSignal<T> typed)
                    return typed;
            throw new InvalidOperationException($"'{_owner.GetType().FullName}' has no initialized EventSignal<{typeof(T).FullName}> property named '{name}'.");
        }

        /// <summary>Gets or creates an instance-specific local signal with the given name and payload type.</summary>
        public EventSignal<T> GetOrCreateLocalSignal<T>(string name) where T : TypeOEvent
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            _ = Manager;
            lock (_signals)
            {
                if (_signals.TryGetValue(name, out var existing))
                {
                    if (existing is EventSignal<T> typed && !typed.Global) return typed;
                    throw new InvalidOperationException($"Signal '{name}' already exists with a different payload type or scope.");
                }
                var signal = new EventSignal<T>();
                signal.Bind(this, name, false);
                _signals.Add(name, signal);
                return signal;
            }
        }

        internal ObjectEvents(TypeOObject owner)
        {
            _owner = owner;
        }

        /// <summary>Subscribes to local events of type <typeparamref name="T"/> (and derived types) emitted by this object.</summary>
        /// <returns>A subscription that unsubscribes the handler when disposed.</returns>
        public IDisposable Subscribe<T>(Action<T> handler) where T : TypeOEvent
            => Local.Add(handler, this);

        /// <summary>Removes a handler added with <see cref="Subscribe{T}(Action{T})"/>.</summary>
        /// <returns><see langword="true"/> if the handler was found and removed.</returns>
        public bool Unsubscribe<T>(Action<T> handler) where T : TypeOEvent
            => Local.Remove(typeof(T), handler, this);

        /// <summary>Subscribes to another object's local endpoint, removing the subscription when either object is cleaned up.</summary>
        public IDisposable SubscribeTo<T>(TypeOObject source, Action<T> handler) where T : TypeOEvent
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(handler);
            if (!ReferenceEquals(Manager, source.EventManager))
                throw new InvalidOperationException("Event connections require objects in the same context.");
            var subscription = source.Events.Subscribe(handler);
            lock (_externalSubscriptions)
                _externalSubscriptions.Add(subscription);
            return subscription;
        }

        /// <summary>Observes another object's exposed signal, removing the subscription when either owner is cleaned up.</summary>
        public IDisposable SubscribeTo<T>(EventSignal<T> source, Action<T> handler) where T : TypeOEvent
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(handler);
            if (source.Owner == null || !ReferenceEquals(Manager, source.Owner.Manager))
                throw new InvalidOperationException("Event connections require initialized signals in the same context.");
            var subscription = source.Subscribe(handler);
            lock (_externalSubscriptions)
                _externalSubscriptions.Add(subscription);
            return subscription;
        }

        /// <summary>Subscribes to global events of type <typeparamref name="T"/> (and derived types) sent anywhere in the game.</summary>
        /// <returns>A subscription that unsubscribes the handler when disposed.</returns>
        public IDisposable SubscribeGlobal<T>(Action<T> handler) where T : TypeOEvent
            => Manager.SubscribeGlobal(handler, this);

        /// <summary>Subscribes to a global signal identified by property name and payload type.</summary>
        public IDisposable SubscribeGlobal<T>(string name, Action<T> handler) where T : TypeOEvent
            => Manager.SubscribeGlobalSignal(name, handler, this);

        /// <summary>Removes a named global signal subscription.</summary>
        public bool UnsubscribeGlobal<T>(string name, Action<T> handler) where T : TypeOEvent
            => _owner.EventManager?.UnsubscribeGlobalSignal(name, typeof(T), handler, this) ?? false;

        /// <summary>Removes a handler added with <see cref="SubscribeGlobal{T}(Action{T})"/>.</summary>
        /// <returns><see langword="true"/> if the handler was found and removed.</returns>
        public bool UnsubscribeGlobal<T>(Action<T> handler) where T : TypeOEvent
            => _owner.EventManager?.UnsubscribeGlobal(typeof(T), handler, this) ?? false;

        /// <summary>Removes every local and global subscription owned by this object.</summary>
        public void UnsubscribeAll()
        {
            Local.Clear();
            ClearSignals();
            _owner.EventManager?.RemoveGlobalSubscriptions(this);
            ClearExternalSubscriptions();
        }

        internal void ClearSignals()
        {
            lock (_signals)
                foreach (var signal in _signals.Values)
                    signal.Local.Clear();
        }

        internal void ClearExternalSubscriptions()
        {
            lock (_externalSubscriptions)
            {
                foreach (var subscription in _externalSubscriptions)
                    subscription.Dispose();
                _externalSubscriptions.Clear();
            }
        }

        /// <summary>Immediately sends a local event to this object's subscribers.</summary>
        /// <returns><see langword="true"/> if a handler marked the event as handled.</returns>
        public bool Emit(TypeOEvent evt)
            => Manager.EmitLocal(evt, _owner);

        /// <summary>Queues a local event for this object's subscribers at the start of the next frame.</summary>
        /// <remarks>The event is dropped if this object is cleaned up or destroyed before it is sent.</remarks>
        public void Queue(TypeOEvent evt)
            => Manager.Queue(evt, _owner, false);

        /// <summary>Immediately sends a global event from this object.</summary>
        /// <returns><see langword="true"/> if a handler marked the event as handled.</returns>
        public bool EmitGlobal(TypeOEvent evt)
            => Manager.EmitGlobal(evt, _owner);

        /// <summary>Queues a global event from this object, sent at the start of the next frame.</summary>
        public void QueueGlobal(TypeOEvent evt)
            => Manager.Queue(evt, _owner, true);

        internal EventManager Manager => _owner.EventManager
            ?? throw new InvalidOperationException($"'{_owner.GetType().FullName}' must be initialized in a context to send events or subscribe globally.");
    }
}
