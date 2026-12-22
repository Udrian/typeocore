using TypeD.Models.Data;

namespace TypeDCore.Models.Data.Hooks;

/// <summary>Lets modules customize a graph input payload's property editor for its target node.</summary>
public sealed class EventGraphPayloadPropertyHook : Hook
{
    /// <summary>Gets or sets the current project.</summary>
    public Project Project { get; set; }
    /// <summary>Gets or sets the component receiving the event.</summary>
    public Component Target { get; set; }
    /// <summary>Gets or sets the input payload type.</summary>
    public Type EventType { get; set; }
    /// <summary>Gets or sets the draft property being edited.</summary>
    public Property Property { get; set; }
}
