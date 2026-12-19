using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core;

namespace TypeDCore.Code;

public abstract partial class EventComponentCode
{
    private void SaveGraphMethods()
    {
        var states = Component.Children.Where(child => !child.Removed && child.IsBasedOn(typeof(LogicStateDefinition))).ToList();
        var conditions = Component.EventGraph.Nodes.Where(node => node.CustomConditionName != null).ToList();
        if (states.Count == 0 && conditions.Count == 0) return;
        if (states.Any(state => string.IsNullOrWhiteSpace(state.ID)) ||
            states.Select(state => state.ID).Distinct(StringComparer.Ordinal).Count() != states.Count)
            throw new InvalidOperationException("Logic states must have nonempty, unique identifiers.");
        var path = FilePath();
        var text = File.ReadAllText(path);
        var syntax = CSharpSyntaxTree.ParseText(text);
        if (syntax.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            throw new InvalidOperationException($"Cannot update graph methods in '{path}' until its C# syntax errors are fixed.");
        var declaration = syntax.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(node => node.Identifier.ValueText == Component.ClassName &&
                string.Join(".", node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(item => item.Name.ToString())) == Component.Namespace)
            ?? throw new InvalidOperationException($"Cannot find class '{Component.FullName}' in '{path}'.");
        var methods = declaration.Members.OfType<MethodDeclarationSyntax>()
            .Where(method => method.Body != null || method.ExpressionBody != null).ToList();
        var definitions = new List<(string Name, string LegacyName, string Marker, string Heading, string ReturnType, string Parameters)>();
        var stateNames = EventGraphMethodNames.States(Component);
        var conditionNames = EventGraphMethodNames.Conditions(Component);
        foreach (var state in states)
            foreach (var (suffix, parameters) in new[] { ("Enter", ""), ("Update", "double dt"), ("Exit", "") })
                definitions.Add((stateNames[state] + "_" + suffix,
                    "State_" + CSharpIdentifier.Sanitize(state.ID) + "_" + suffix,
                    EventGraphMethodNames.Marker("state", state.ID, suffix), "State: " + state.Name, "void", parameters));
        foreach (var condition in conditions)
            definitions.Add((conditionNames[condition], "Condition_" + CSharpIdentifier.Sanitize(condition.Key),
                EventGraphMethodNames.Marker("condition", condition.Key), "Condition: " + condition.CustomConditionName, "bool", ""));

        var matched = new Dictionary<MethodDeclarationSyntax, string>();
        var missing = new List<(string Name, string Marker, string Heading, string ReturnType, string Parameters)>();
        bool HasMarker(MethodDeclarationSyntax method) => method.GetLeadingTrivia()
            .Any(trivia => trivia.ToString().StartsWith("// TypeD method: ", StringComparison.Ordinal));
        foreach (var definition in definitions)
        {
            var method = methods.SingleOrDefault(item => item.GetLeadingTrivia().Any(trivia => trivia.ToString() == definition.Marker))
                ?? methods.SingleOrDefault(item => !HasMarker(item) && item.Identifier.ValueText == definition.LegacyName)
                ?? methods.SingleOrDefault(item => !HasMarker(item) && item.Identifier.ValueText == definition.Name);
            if (method == null)
                missing.Add((definition.Name, definition.Marker, definition.Heading, definition.ReturnType, definition.Parameters));
            else if (!matched.TryAdd(method, definition.Name))
                throw new InvalidOperationException($"Graph method '{method.Identifier.ValueText}' is associated with multiple definitions.");
        }
        foreach (var definition in definitions)
            if (methods.Any(method => method.Identifier.ValueText == definition.Name && !matched.ContainsKey(method)))
                throw new InvalidOperationException($"Graph method '{definition.Name}' conflicts with a retained or user-defined method. Rename the state or condition.");

        // Local method binding needs no module metadata; stream-loaded module assemblies have no file location.
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(reference => MetadataReference.CreateFromFile(reference));
        var model = CSharpCompilation.Create("GraphMethodRename", new[] { syntax }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).GetSemanticModel(syntax);
        var renamedSymbols = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default);
        foreach (var (method, name) in matched)
            if (method.Identifier.ValueText != name)
                renamedSymbols.Add(model.GetDeclaredSymbol(method), name);
        var tokens = new Dictionary<SyntaxToken, string>();
        foreach (var (method, name) in matched)
            tokens[method.Identifier] = name;
        foreach (var identifier in syntax.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            var symbol = model.GetSymbolInfo(identifier).Symbol
                ?? model.GetMemberGroup(identifier).SingleOrDefault(renamedSymbols.ContainsKey);
            if (symbol != null && renamedSymbols.TryGetValue(symbol, out var name))
                tokens[identifier.Identifier] = name;
        }
        var root = syntax.GetRoot().ReplaceTokens(tokens.Keys, (original, _) =>
            SyntaxFactory.Identifier(original.LeadingTrivia, tokens[original], original.TrailingTrivia));
        var updatedDeclaration = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == declaration.Identifier.ValueText &&
                string.Join(".", node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(item => item.Name.ToString())) == Component.Namespace);
        var updatedMethods = updatedDeclaration.Members.OfType<MethodDeclarationSyntax>().ToList();
        var markedMethods = new Dictionary<MethodDeclarationSyntax, string>();
        foreach (var definition in definitions)
        {
            var method = updatedMethods.SingleOrDefault(item => item.Identifier.ValueText == definition.Name);
            if (method != null && !method.GetLeadingTrivia().Any(trivia => trivia.ToString() == definition.Marker))
                markedMethods.Add(method, definition.Marker);
        }
        root = root.ReplaceNodes(markedMethods.Keys, (original, rewritten) => rewritten.WithLeadingTrivia(
            rewritten.GetLeadingTrivia().AddRange(SyntaxFactory.ParseLeadingTrivia("        " + markedMethods[original] + Environment.NewLine + "        "))));
        text = root.ToFullString();
        updatedDeclaration = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == declaration.Identifier.ValueText &&
                string.Join(".", node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(item => item.Name.ToString())) == Component.Namespace);
        var stubs = new System.Text.StringBuilder();
        foreach (var definition in missing)
        {
            stubs.AppendLine().Append("        // ").AppendLine(definition.Heading.Replace("\r", " ").Replace("\n", " "));
            stubs.Append("        ").AppendLine(definition.Marker);
            stubs.Append("        private ").Append(definition.ReturnType).Append(' ').Append(definition.Name)
                .Append('(').Append(definition.Parameters).AppendLine(")").AppendLine("        {");
            if (definition.ReturnType == "bool") stubs.AppendLine("            return false;");
            stubs.AppendLine("        }");
        }
        if (stubs.Length != 0)
            text = text.Insert(updatedDeclaration.CloseBraceToken.SpanStart, stubs + "    ");
        if (text != File.ReadAllText(path))
            File.WriteAllText(path, text);
    }
}
