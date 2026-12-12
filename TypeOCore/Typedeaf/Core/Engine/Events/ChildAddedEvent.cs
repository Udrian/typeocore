namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// Local event sent from a newly initialized object to its parent (<see cref="EventRoute.Parent"/>). Children are
    /// any objects whose <see cref="Interfaces.IHasParent.Parent"/> is the receiver, such as entities, drawables,
    /// logics, entity data and internal managers.
    /// </summary>
    /// <remarks>Entities are added to their entity list's queries on the next entity list update.</remarks>
    public class ChildAddedEvent : TypeOEvent
    {
        /// <summary>Gets the parent the child was added to.</summary>
        public TypeOObject Parent { get; }

        /// <summary>Gets the added child.</summary>
        public TypeOObject Child { get; }

        /// <summary>Initializes a new instance of the <see cref="ChildAddedEvent"/> class.</summary>
        public ChildAddedEvent(TypeOObject parent, TypeOObject child)
        {
            Parent = parent;
            Child = child;
        }
    }
}
