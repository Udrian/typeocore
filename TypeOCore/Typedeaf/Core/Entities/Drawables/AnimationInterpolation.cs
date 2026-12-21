using TypeOEngine.Typedeaf.Core.Common;

namespace TypeOEngine.Typedeaf.Core.Entities.Drawables;

/// <summary>Interpolates supported animation pose values independently of their owning entity.</summary>
public static class AnimationInterpolation
{
    /// <summary>Blends supported values; discrete values switch to the later layer at half weight.</summary>
    public static object BlendValue(object earlier, object later, double weight)
    {
        if (!double.IsFinite(weight) || weight < 0 || weight > 1) throw new ArgumentOutOfRangeException(nameof(weight));
        if (weight == 0) return earlier;
        if (weight == 1) return later;
        if (earlier is System.Collections.IList first && later is System.Collections.IList last
            && earlier.GetType() == later.GetType() && first.Count == last.Count
            && earlier.GetType().IsGenericType && earlier.GetType().GetGenericTypeDefinition() == typeof(List<>))
        {
            var result = (System.Collections.IList)Activator.CreateInstance(earlier.GetType());
            for (var index = 0; index < first.Count; index++)
                result.Add(BlendValue(first[index], last[index], weight));
            return result;
        }
        return (earlier, later) switch
        {
            (double, double) or (float, float) or (int, int) or (Vec2, Vec2) or (Vec2i, Vec2i) or (Color, Color)
                => InterpolateValue(earlier, later, weight),
            (IAnimationInterpolatable, object) when earlier.GetType() == later.GetType()
                => InterpolateValue(earlier, later, weight),
            _ => weight < 0.5 ? earlier : later
        };
    }

    /// <summary>Interpolates numeric, vector, color, list and module-defined values; discrete values hold their pose.</summary>
    public static object InterpolateValue(object start, object end, double t)
    {
        if (!double.IsFinite(t) || t < 0 || t > 1) throw new ArgumentOutOfRangeException(nameof(t));
        double Lerp(double a, double b) => a + (b - a) * t;
        byte Channel(byte a, byte b) => (byte)Math.Clamp(Math.Round(Lerp(a, b)), 0, 255);
        if (start is System.Collections.IList first && end is System.Collections.IList last
            && start.GetType() == end.GetType() && first.Count == last.Count
            && start.GetType().IsGenericType && start.GetType().GetGenericTypeDefinition() == typeof(List<>))
        {
            var result = (System.Collections.IList)Activator.CreateInstance(start.GetType());
            for (var index = 0; index < first.Count; index++)
                result.Add(InterpolateValue(first[index], last[index], t));
            return result;
        }
        return (start, end) switch
        {
            (double a, double b) => Lerp(a, b),
            (float a, float b) => (float)Lerp(a, b),
            (int a, int b) => (int)Math.Round(Lerp(a, b)),
            (Vec2 a, Vec2 b) => new Vec2(Lerp(a.X, b.X), Lerp(a.Y, b.Y)),
            (Vec2i a, Vec2i b) => new Vec2i((int)Math.Round(Lerp(a.X, b.X)), (int)Math.Round(Lerp(a.Y, b.Y))),
            (Color a, Color b) => new Color(Channel(a.A, b.A), Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B)),
            (IAnimationInterpolatable a, object b) when start.GetType() == end.GetType() => a.InterpolateTo(b, t),
            _ => start
        };
    }
}
