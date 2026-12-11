using TypeOEngine.Typedeaf.Core.Engine;

namespace TypeOEngine.Typedeaf.Core
{
    namespace Entities
    {
        /// <summary>Base class for data associated with an entity.</summary>
        public abstract class EntityData : TypeOObject
        {
            /// <summary>Cleans up resources used by the data.</summary>
            protected override void Cleanup() { }
        }
    }
}