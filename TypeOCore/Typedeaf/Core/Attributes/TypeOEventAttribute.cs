namespace TypeOEngine.Typedeaf.Core.Attributes
{
    /// <summary>Exposes a public EventSignal property and configures how its emissions are delivered.</summary>
    [AttributeUsage(AttributeTargets.Property, Inherited = true)]
    public sealed class TypeOEventAttribute : Attribute
    {
        /// <summary>Gets or sets whether the signal is shared globally by name and payload type.</summary>
        public bool Global { get; set; }
    }
}
