using TypeD.Helpers;
using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace TypeDCore.Code;

internal static class EventGraphMethodNames
{
    public static Dictionary<Component, string> States(Component root)
    {
        var states = root.Children.Where(child => !child.Removed && child.IsBasedOn(typeof(LogicStateDefinition))).ToList();
        return Allocate(states, state => "State_" + CSharpIdentifier.Sanitize(state.Name),
            RetainedNames(root, "state", states.Select(state => state.ID)));
    }

    public static Dictionary<EventGraphNode, string> Conditions(Component root)
    {
        var conditions = root.EventGraph.Nodes.Where(node => node.CustomConditionName != null).ToList();
        return Allocate(conditions, node => "Condition_" + CSharpIdentifier.Sanitize(node.CustomConditionName),
            RetainedNames(root, "condition", conditions.Select(node => node.Key)));
    }

    private static Dictionary<T, string> Allocate<T>(IEnumerable<T> items, Func<T, string> getName, IEnumerable<string> reserved) where T : notnull
    {
        var names = new Dictionary<T, string>();
        var used = new HashSet<string>(reserved, StringComparer.Ordinal);
        foreach (var item in items)
        {
            var name = getName(item);
            var candidate = name;
            for (var suffix = 2; !used.Add(candidate); suffix++)
                candidate = name + suffix;
            names.Add(item, candidate);
        }
        return names;
    }

    private static IEnumerable<string> RetainedNames(Component root, string kind, IEnumerable<string> activeIds)
    {
        var code = root.Template?.Code;
        if (code?.Project == null || !File.Exists(code.FilePath())) yield break;
        var active = activeIds.ToHashSet(StringComparer.Ordinal);
        var syntax = CSharpSyntaxTree.ParseText(File.ReadAllText(code.FilePath()));
        foreach (var method in syntax.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(method => method.Parent is ClassDeclarationSyntax declaration && declaration.Identifier.ValueText == root.ClassName))
            foreach (var trivia in method.GetLeadingTrivia())
            {
                const string prefix = "// TypeD method: ";
                var comment = trivia.ToString();
                if (!comment.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var identity = System.Text.Json.JsonSerializer.Deserialize<string[]>(comment.Substring(prefix.Length));
                if (identity == null || identity.Length != 3)
                    throw new InvalidOperationException("Invalid TypeD method tracking comment.");
                if (identity[0] != kind || active.Contains(identity[1])) continue;
                var name = method.Identifier.ValueText;
                if (kind == "state" && !name.EndsWith("_" + identity[2], StringComparison.Ordinal))
                    throw new InvalidOperationException($"Invalid state method tracking comment on '{name}'.");
                yield return kind == "state" ? name.Substring(0, name.Length - identity[2].Length - 1) : name;
            }
    }

    public static string Marker(string kind, string id, string suffix = "") =>
        "// TypeD method: " + System.Text.Json.JsonSerializer.Serialize(new[] { kind, id, suffix });
}
