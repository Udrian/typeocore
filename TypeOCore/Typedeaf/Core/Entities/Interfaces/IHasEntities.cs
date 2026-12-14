using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Engine.Events;

namespace TypeOEngine.Typedeaf.Core
{
    namespace Entities.Interfaces
    {

        /// <summary>
        /// Default IHasEntities interface for Drawables. This interface provides a collection of child entities and a drawable manager for the child drawables.
        /// </summary>
        public interface IHasEntities : IHasEntities<Drawable> { }

        /// <summary>Provides a collection of child entities.</summary>
        public interface IHasEntities<D> where D : Drawable
        {
            /// <summary>Gets the signal emitted when a child is initialized.</summary>
            public EventSignal<ChildAddedEvent> ChildAdded { get; }
            /// <summary>Gets the signal emitted when a child is cleaned up or destroyed.</summary>
            public EventSignal<ChildRemovedEvent> ChildRemoved { get; }

            /// <summary>Gets the child entity collection.</summary>
            public EntityList Entities { get; internal set; }
            /// <summary>
            /// Gets the drawable manager for the child drawables.
            /// </summary>
            public DrawableManager<D> Drawables { get; internal set; }
        }
    }
}
