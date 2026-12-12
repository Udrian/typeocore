namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// Base class for all events sent through the TypeO event system. Derive from it to define an event and its payload.
    /// </summary>
    /// <remarks>Handlers subscribed to a base event type also receive derived events.</remarks>
    public abstract class TypeOEvent
    {
        /// <summary>Gets the object that emitted the event, or <see langword="null"/> when emitted directly through the <see cref="EventManager"/>.</summary>
        public TypeOObject Sender { get; internal set; }

        /// <summary>Gets a value indicating whether the event was sent globally instead of locally through the object hierarchy.</summary>
        public bool IsGlobal { get; internal set; }

        /// <summary>Gets the local routes the event was sent with. <see cref="EventRoute.None"/> for global events.</summary>
        public EventRoute Route { get; internal set; }

        /// <summary>
        /// Gets or sets a value indicating whether the event has been handled. Setting it stops the event from being
        /// delivered to any further handlers.
        /// </summary>
        public bool Handled { get; set; }
    }
}
