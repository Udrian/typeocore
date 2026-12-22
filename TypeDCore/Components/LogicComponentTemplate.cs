using TypeD.Components;
using TypeD.Helpers;
using TypeDCore.Code.Logic;
using TypeD.Models.Data;

namespace TypeDCore.Components
{
    /// <summary>Template for logic components, which can own logic children and reference services.</summary>
    public class LogicComponentTemplate : ComponentTemplate<LogicCode>
    {
        /// <inheritdoc/>
        public override bool CanAddChild(Component child)
        {
            if (Component == null)
                return (child.Template is IGameServiceTemplate ||
                    child.IsBasedOn(typeof(TypeOEngine.Typedeaf.Core.LogicStateDefinition)) ||
                    child.IsBasedOn(typeof(TypeOEngine.Typedeaf.Core.Logic))) && base.CanAddChild(child);
            return Component.AllowsChildType(child) && base.CanAddChild(child);
        }

        /// <inheritdoc/>
        public override void ChildrenFilter(FilterHelper filter)
        {
            filter.Filters += $"{typeof(TypeOEngine.Typedeaf.Core.LogicStateDefinition).FullName};";
            filter.Filters += $"{typeof(TypeOEngine.Typedeaf.Core.Logic).FullName};";
            GameComponentTemplate.AddServiceFilters(filter);
        }
    }
}
