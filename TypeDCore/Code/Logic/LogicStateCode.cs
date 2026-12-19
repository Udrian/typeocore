using TypeD.Code;
using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core;

namespace TypeDCore.Code.Logic;

/// <summary>Code generator for a logic-state component type.</summary>
public class LogicStateCode : ComponentTypeCode
{
    /// <inheritdoc/>
    public override Type TypeOBaseType => typeof(LogicStateDefinition);

    /// <summary>Creates a logic-state code generator.</summary>
    public LogicStateCode(Component component) : base(component) { }

    /// <inheritdoc/>
    protected override void InitClass() { }

    /// <inheritdoc/>
    protected override void InitTypeDClass() { }
}
