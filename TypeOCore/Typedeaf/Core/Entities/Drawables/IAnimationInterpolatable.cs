namespace TypeOEngine.Typedeaf.Core.Entities.Drawables;

/// <summary>Allows module-defined pose values to interpolate without adding module dependencies to the animation engine.</summary>
public interface IAnimationInterpolatable
{
    /// <summary>Creates a value between this value and a compatible target, with an amount from zero to one.</summary>
    object InterpolateTo(object target, double amount);
}
