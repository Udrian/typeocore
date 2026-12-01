using TypeD.Components;
using TypeD.Helpers;
using TypeDCore.Code.Window;

namespace TypeDCore.Components
{
    /// <summary>
    /// Template of the window component. A window is a leaf node that can only live under a game.
    /// </summary>
    public class WindowComponentTemplate : ComponentTemplate<WindowCode>
    {
        /// <summary>
        /// A window does not accept any children.
        /// </summary>
        /// <param name="filter">The filter to apply the rules to.</param>
        public override void ChildrenFilter(FilterHelper filter)
        {
            filter.ExcludeAll = true;
        }

        /// <summary>
        /// Gets whether window components can have child components.
        /// </summary>
        public override bool CanHaveChildren => false;
    }
}
