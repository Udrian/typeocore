using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core.Engine;

namespace TypeDCore.Models.Data.Hooks;

/// <summary>Lets a module create a live viewer object for its component type.</summary>
public sealed class ViewerObjectCreateHook : Hook
{
    /// <summary>Gets or sets the viewer context.</summary>
    public Context Context { get; set; }
    /// <summary>Gets or sets the editor component being created.</summary>
    public Component Component { get; set; }
    /// <summary>Gets or sets the runtime type to instantiate.</summary>
    public Type RuntimeType { get; set; }
    /// <summary>Gets or sets the live parent.</summary>
    public TypeOObject Parent { get; set; }
    /// <summary>Gets or sets the object created by the module.</summary>
    public TypeOObject Result { get; set; }
}
