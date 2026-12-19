using TypeD.Components;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeDCore.Code.Logic;
using TypeOEngine.Typedeaf.Core;

namespace TypeDCore.Components;

/// <summary>Template for a state authored as a child of a logic component.</summary>
public class LogicStateComponentTemplate : ComponentTemplate<LogicStateCode>
{
    /// <inheritdoc/>
    public override bool CanHaveChildren => false;

    /// <inheritdoc/>
    public override bool CanOverrideInInstance => false;

    /// <inheritdoc/>
    public override bool CanAddToParent(Component parent) =>
        parent?.IsBasedOn(typeof(Logic)) == true &&
        (parent.ParentComponent == null || parent.Children.Contains(Component));

    /// <inheritdoc/>
    public override void ChildrenFilter(FilterHelper filter) => filter.ExcludeAll = true;
}
