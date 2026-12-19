using TypeD.Components;
using TypeD.Helpers;
using TypeDCore.Code.EntityData;

namespace TypeDCore.Components
{
    /// <summary>Template for entity data components, which have no child components.</summary>
    public class EntityDataComponentTemplate : ComponentTemplate<EntityDataCode>
    {
        /// <inheritdoc />
        public override bool CanHaveChildren => false;

        /// <inheritdoc />
        public override int MaxInstancesPerParent => 1;

        /// <inheritdoc />
        public override void ChildrenFilter(FilterHelper filter)
        {
            filter.ExcludeAll = true;
        }
    }
}
