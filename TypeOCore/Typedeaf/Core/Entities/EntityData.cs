using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;

namespace TypeOEngine.Typedeaf.Core
{
    namespace Entities
    {
        /// <summary>Base class for data associated with an entity.</summary>
        public abstract class EntityData : TypeOObject, IHasParent
        {
            /// <summary>Gets the entity that owns this data child, if it was created as a child.</summary>
            public TypeOObject Parent { get; internal set; }

            /// <summary>Cleans up resources used by the data.</summary>
            protected override void Cleanup() { }
        }
    }
}