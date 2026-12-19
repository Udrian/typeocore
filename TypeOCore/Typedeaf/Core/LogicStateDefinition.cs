using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine;

namespace TypeOEngine.Typedeaf.Core;

/// <summary>Defines an authored state of a logic component.</summary>
public class LogicStateDefinition : TypeOObject
{
    /// <summary>Gets or sets whether the state is active when its logic starts.</summary>
    [TypeOProperty]
    public bool InitiallyActive { get; set; }

    /// <inheritdoc/>
    protected override void Initialize() { }

    /// <inheritdoc/>
    protected override void Cleanup() { }
}
