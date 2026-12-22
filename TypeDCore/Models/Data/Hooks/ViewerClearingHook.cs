using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core.Engine;

namespace TypeDCore.Models.Data.Hooks;

/// <summary>Lets modules clear their live objects before the viewer is reset.</summary>
public sealed class ViewerClearingHook : Hook
{
    /// <summary>Gets or sets the viewer context.</summary>
    public Context Context { get; set; }
}
