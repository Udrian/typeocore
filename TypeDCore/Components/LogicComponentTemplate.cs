using TypeD.Components;
using TypeD.Helpers;
using TypeDCore.Code.Logic;

namespace TypeDCore.Components
{
    /// <summary>Template for logic components, which do not accept children.</summary>
    public class LogicComponentTemplate : ComponentTemplate<LogicCode>
    {
        /// <inheritdoc/>
        public override bool CanHaveChildren => false;

        /// <inheritdoc/>
        public override void ChildrenFilter(FilterHelper filter)
        {
            filter.ExcludeAll = true;
        }
    }
}
