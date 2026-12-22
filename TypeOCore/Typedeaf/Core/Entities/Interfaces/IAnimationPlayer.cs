using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Engine;

namespace TypeOEngine.Typedeaf.Core.Entities.Interfaces;

/// <summary>Connects animation entities to Timeline preview without depending on a particular rendering module.</summary>
public interface IAnimationPlayer
{
    /// <summary>Gets or sets the saved drawable layers and frame poses.</summary>
    AnimationClip Clip { get; set; }
    /// <summary>Prepares poses and content after the entity's drawable children are initialized.</summary>
    void PrepareAnimation();
    /// <summary>Sets the preview frame, or releases editor time control when null.</summary>
    void SetPreviewFrame(int? frame);
    /// <summary>Emits named events during explicit editor preview playback.</summary>
    void EmitPreviewEvents(IReadOnlyList<string> names) { }
    /// <summary>Updates a child's designer base value while the editor controls preview.</summary>
    void SetPreviewBaseValue(TypeOObject child, string propertyName, object value) { }
    /// <summary>Gets whether a direct child belongs to an enabled animation layer.</summary>
    bool IsChildVisible(TypeOObject child) => true;
}
