using TypeOEngine.Typedeaf.Core.Attributes;

namespace TypeOEngine.Typedeaf.Core
{
    namespace Engine.Hardwares
    {
        /// <summary>
        /// Represents an abstract base class for hardware components, providing a common foundation for hardware-related objects.
        /// </summary>
        /// <remarks>The runtime injects a <see cref="Context"/> into the hardware instance.
        /// Derived classes should extend this
        /// type to define specific hardware behaviors and properties.</remarks>
        public abstract class Hardware : TypeOObject
        {
            /// <summary>Gets or sets the context associated with this hardware instance.</summary>
            [TypeOInject]
            protected Context Context { get; set; }

            /// <summary>
            /// Initializes a new instance of the <see cref="Hardware"/> class.
            /// </summary>
            /// <remarks>This constructor is protected and is intended to be used by derived
            /// classes.</remarks>
            protected Hardware() { }
        }
    }
}
