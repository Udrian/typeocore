namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// Local event emitted by a parent when a child is cleaned up or
    /// destroyed. The child's own cleanup has already run.
    /// </summary>
    public class ChildRemovedEvent : TypeOEvent
    {
        /// <summary>Gets the parent the child was removed from.</summary>
        public TypeOObject Parent { get; }

        /// <summary>Gets the removed child.</summary>
        public TypeOObject Child { get; }

        /// <summary>Initializes a new instance of the <see cref="ChildRemovedEvent"/> class.</summary>
        public ChildRemovedEvent(TypeOObject parent, TypeOObject child)
        {
            Parent = parent;
            Child = child;
        }
    }
}
