using System.Text.Json;

namespace TypeDCore.Models.Data;

internal sealed class EntityDataTemplate
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Type { get; set; }
    public Dictionary<string, JsonElement> Values { get; set; } = new();
    public override string ToString() => Name;
}
