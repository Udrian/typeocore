namespace TypeOEngine.Typedeaf.Core.Attributes
{
    /// <summary>Exposes a public method as an event input in the editor.</summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = true)]
    public sealed class TypeOEventHandlerAttribute : Attribute
    {
        /// <summary>Gets the input name, or null to use the method name.</summary>
        public string Name { get; }

        /// <summary>Exposes a parameterless method or a method taking one TypeOEvent payload.</summary>
        public TypeOEventHandlerAttribute(string name = null) => Name = name;
    }
}
