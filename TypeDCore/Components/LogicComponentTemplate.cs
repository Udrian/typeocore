using TypeD.Components;
using TypeD.Helpers;
using TypeDCore.Code.Logic;
using TypeD.Models.Data;

namespace TypeDCore.Components
{
    /// <summary>Template for logic components, which can reference services.</summary>
    public class LogicComponentTemplate : ComponentTemplate<LogicCode>
    {
        /// <inheritdoc/>
        public override bool CanAddChild(Component child) =>
            child.Template is IGameServiceTemplate && base.CanAddChild(child);

        /// <inheritdoc/>
        public override void ChildrenFilter(FilterHelper filter)
        {
            if (!GameComponentTemplate.AddServiceFilters(filter))
                filter.ExcludeAll = true;
        }
    }
}
