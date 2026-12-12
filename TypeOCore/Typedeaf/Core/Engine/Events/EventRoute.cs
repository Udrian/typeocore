namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// Directions a local event travels through the object hierarchy. Flags can be combined; delivery order is
    /// <see cref="Self"/>, <see cref="Parent"/>, <see cref="Siblings"/> then <see cref="Descendants"/>.
    /// </summary>
    [Flags]
    public enum EventRoute
    {
        /// <summary>No local delivery.</summary>
        None = 0,
        /// <summary>Delivered to the sending object itself.</summary>
        Self = 1 << 0,
        /// <summary>Delivered to the direct parent of the sending object.</summary>
        Parent = 1 << 1,
        /// <summary>Delivered to the other children of the sending object's parent.</summary>
        Siblings = 1 << 2,
        /// <summary>Delivered to every descendant of the sending object, depth first.</summary>
        Descendants = 1 << 3,
    }
}
