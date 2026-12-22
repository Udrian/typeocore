using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core.Engine;

namespace TypeDCore.Models.Data.Hooks;

/// <summary>Lets a module remove a live viewer object it owns.</summary>
public sealed class ViewerObjectRemoveHook : Hook
{
    /// <summary>Gets or sets the viewer context.</summary>
    public Context Context { get; set; }
    /// <summary>Gets or sets the live object to remove.</summary>
    public TypeOObject Object { get; set; }
    /// <summary>Gets or sets whether the object was removed.</summary>
    public bool Handled { get; set; }
}
