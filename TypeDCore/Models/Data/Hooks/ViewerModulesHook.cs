using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core.Engine;
using Module = TypeOEngine.Typedeaf.Core.Engine.Module;

namespace TypeDCore.Models.Data.Hooks;

/// <summary>Allows editor modules to provide runtime modules for a new viewer.</summary>
public class ViewerModulesHook : Hook
{
    /// <summary>Gets the viewer's runtime modules in initialization order.</summary>
    public List<Tuple<Module, ModuleOption>> Modules { get; } = new();
}
