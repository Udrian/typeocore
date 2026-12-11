namespace TypeOEngine.Typedeaf.Core.Attributes
{
    /// <summary>Injects a runtime dependency into a property before initialization.</summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class TypeOInjectAttribute : Attribute
    {
        /// <summary>Gets the identifier used when resolving a service.</summary>
        public string Id { get; }

        /// <summary>Gets or sets whether an unavailable dependency may be null.</summary>
        public bool Optional { get; set; }

        /// <summary>Marks a dependency, optionally selecting a named service.</summary>
        public TypeOInjectAttribute(string id = "")
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
        }
    }
}
