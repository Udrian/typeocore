using TypeD.Models.Data;

namespace TypeDCore.Models.Data.Hooks;

/// <summary>Requests frame evaluation on the viewer's render thread; a null frame releases editor time control.</summary>
public sealed class AnimationPreviewHook : Hook
{
    /// <summary>Gets or sets the project to preview.</summary>
    public Project Project { get; set; }
    /// <summary>Gets or sets the animation component.</summary>
    public Component Component { get; set; }
    /// <summary>Gets or sets the preview frame, or null to release preview.</summary>
    public int? Frame { get; set; }
    /// <summary>Gets or sets the corresponding display preview request identifier.</summary>
    public Guid RequestId { get; set; }
    /// <summary>Gets or sets events crossed during playback, never during scrubbing.</summary>
    public IReadOnlyList<string> Events { get; set; }
}
