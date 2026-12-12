using TypeD.Models.Data;

namespace TypeDCore.Models.Data.Hooks;

internal sealed class EventGraphChangedHook : Hook
{
    public Component Component { get; init; }
}
