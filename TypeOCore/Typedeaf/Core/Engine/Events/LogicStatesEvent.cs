using TypeOEngine.Typedeaf.Core.Attributes;

namespace TypeOEngine.Typedeaf.Core.Engine.Events;

/// <summary>Selects logic states by their stable child identifiers.</summary>
public sealed class LogicStatesEvent : TypeOEvent
{
    /// <summary>Gets or sets the state identifiers to control. Empty leaves all states unchanged.</summary>
    [TypeOProperty("Logic states to control. Empty leaves all states unchanged.", Group = "States")]
    public List<string> States { get; set; } = new();
}
