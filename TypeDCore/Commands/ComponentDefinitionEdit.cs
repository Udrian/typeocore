using System.Text.Json;
using System.Text.Json.Nodes;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeD.Models.DTO;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;
using TypeOEngine.Typedeaf.Core.Interfaces;

namespace TypeDCore.Commands
{
    internal static class ComponentDefinitionEdit
    {
        internal static string Update(string json, string name, string componentNamespace, Component parent,
            string icon, bool updatable, bool drawable, IEnumerable<CustomProperty> properties)
        {
            var document = JsonNode.Parse(json)?.AsObject()
                ?? throw new InvalidDataException("The component definition is empty.");
            var interfaces = document["Interfaces"]?.AsArray()
                ?? throw new InvalidDataException("The component definition has no interfaces list.");
            var capabilities = new[] { typeof(IUpdatable).FullName, typeof(IDrawable).FullName };
            var originalInterfaces = interfaces.Select(item => item?.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            for (var index = interfaces.Count - 1; index >= 0; index--)
                if (capabilities.Contains(interfaces[index]?.GetValue<string>()))
                    interfaces.RemoveAt(index);
            if (parent.IsBasedOn(typeof(Entity)))
            {
                if (updatable && (originalInterfaces.Contains(capabilities[0]) || !parent.HasInterface(typeof(IUpdatable))))
                    interfaces.Add(typeof(IUpdatable).FullName);
                if (drawable && (originalInterfaces.Contains(capabilities[1]) || !parent.HasInterface(typeof(IDrawable))))
                    interfaces.Add(typeof(IDrawable).FullName);
            }

            document["ClassName"] = name;
            document["Namespace"] = componentNamespace;
            document["BaseInheritedComponent"] = parent.FullName;
            document["TemplateClass"] = parent.Template.GetType().FullName;
            document["Icon"] = icon;
            document["CustomProperties"] = JsonSerializer.SerializeToNode(properties.Select(property => new CustomPropertyDTO
            {
                Name = property.Name,
                Description = property.Description,
                Type = property.TypeName,
                DefaultValue = property.DefaultValue,
                Group = property.Group,
                Access = property.Access.ToString()
            }).ToList(), JSON.CreateOptions());
            return document.ToJsonString(JSON.CreateOptions());
        }

        internal static void Write(string oldPath, string newPath, string expected, string replacement)
        {
            if (File.ReadAllText(oldPath) != expected)
                throw new InvalidOperationException("The component file changed since the edit was opened.");
            var samePath = string.Equals(oldPath, newPath, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            if (samePath)
            {
                File.WriteAllText(oldPath, replacement);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(newPath));
            using (var stream = new FileStream(newPath, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(stream))
                writer.Write(replacement);
            File.Delete(oldPath);
        }
    }
}
