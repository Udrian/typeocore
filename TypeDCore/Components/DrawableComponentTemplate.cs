using TypeD.Components;
using TypeD.Code;
using TypeD.Helpers;

namespace TypeDCore.Components
{
    /// <summary>
    /// Base template for drawable components, which do not accept children.
    /// </summary>
    /// <typeparam name="T">The drawable component's code generator.</typeparam>
    public class DrawableComponentTemplate<T> : ComponentTemplate<T> where T : ComponentTypeCode
    {
        /// <summary>
        /// Applies a filter that prevents all child component types from being selected.
        /// </summary>
        /// <param name="filter">The <see cref="FilterHelper"/> instance used to apply the filter.</param>
        public override void ChildrenFilter(FilterHelper filter)
        {
            filter.ExcludeAll = true;
        }

        /// <summary>
        /// Gets whether drawable components can have child components.
        /// </summary>
        public override bool CanHaveChildren => false;
    }
}
