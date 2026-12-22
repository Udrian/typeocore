using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;

namespace TypeOEngine.Typedeaf.Core.Entities.Drawables;

/// <summary>Checks animation layer visibility through an object's owning hierarchy.</summary>
public static class AnimationVisibility
{
    /// <summary>Gets whether every animation ancestor permits this object to be drawn.</summary>
    public static bool IsVisible(TypeOObject child)
    {
        ArgumentNullException.ThrowIfNull(child);
        while (child is IHasParent { Parent: { } parent })
        {
            if (parent is IAnimationPlayer animation && !animation.IsChildVisible(child))
                return false;
            child = parent;
        }
        return true;
    }
}
