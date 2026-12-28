// Offline, read-only source inventory. Never load or run the inspected assembly.
using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var files = JsonSerializer.Deserialize<Dictionary<string, string>>(Console.OpenStandardInput());
// Match the Release build of the shared netstandard2.1 core.
var options = new CSharpParseOptions(LanguageVersion.CSharp8, preprocessorSymbols:
    new[] { "TRACE", "RELEASE", "NETSTANDARD", "NETSTANDARD2_1", "NETSTANDARD2_1_OR_GREATER",
        "NETSTANDARD2_0_OR_GREATER", "NETSTANDARD1_6_OR_GREATER", "NETSTANDARD1_5_OR_GREATER",
        "NETSTANDARD1_4_OR_GREATER", "NETSTANDARD1_3_OR_GREATER", "NETSTANDARD1_2_OR_GREATER",
        "NETSTANDARD1_1_OR_GREATER", "NETSTANDARD1_0_OR_GREATER" });
var trees = files.Select(p => CSharpSyntaxTree.ParseText(p.Value, options, p.Key)).ToArray();
var packs = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
    .Single(p => p.Key == "Packs").Value;
var refs = Path.Combine(packs, "NETStandard.Library.Ref", "2.1.0", "ref", "netstandard2.1");
var code = CSharpCompilation.Create("MingMo.Core", trees,
    Directory.EnumerateFiles(refs, "*.dll").Select(p => MetadataReference.CreateFromFile(p)),
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var errors = code.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Take(5).ToArray();
if (errors.Length != 0)
{
    foreach (var e in errors) Console.Error.WriteLine(e);
    return 1;
}

var silver = code.GetTypeByMetadataName("MingMo.Core.Account")?.GetMembers("Silver").SingleOrDefault();
if (silver is not IFieldSymbol { Type.SpecialType: SpecialType.System_Int64, IsStatic: false })
{
    Console.Error.WriteLine("Missing expected field MingMo.Core.Account.Silver");
    return 1;
}

// Track proposal and grant construction independently of the eventual debit.
var records = new HashSet<string> {
    "MingMo.Core.FlowProposal", "MingMo.Core.Policy", "MingMo.Core.ProvisionOrder",
    "MingMo.Core.World.Claim", "MingMo.Core.World.WageReservation", "MingMo.Core.RentAccount",
    "MingMo.Core.CreditAccount", "MingMo.Core.ServiceAccount", "MingMo.Core.AssetProject",
    "MingMo.Core.People.Decisions.DecisionPermission", "MingMo.Core.Continuity.OfficeGrant",
    "MingMo.Core.Continuity.Commitment"
};
var rows = new List<string[]>();
var entries = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
var models = trees.Select(t => code.GetSemanticModel(t)).ToArray();

void Record(SemanticModel model, SyntaxNode node, string kind)
{
    var owner = model.GetEnclosingSymbol(node.SpanStart);
    // Include local helpers as well as the enclosing scheduling method.
    while (owner is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
    {
        if (kind is "write" or "create" && owner is IMethodSymbol { MethodKind: MethodKind.LocalFunction })
            entries.Add(owner);
        owner = owner.ContainingSymbol;
    }
    if (kind is "write" or "create") entries.Add(owner);
    var expression = node.ReplaceTrivia(node.DescendantTrivia(), (_, _) => default)
        .NormalizeWhitespace(indentation: "", eol: " ").ToString();
    rows.Add(new[] { kind, node.SyntaxTree.FilePath, owner.ToDisplayString(), expression,
        (node.GetLocation().GetLineSpan().StartLinePosition.Line + 1).ToString() });
}

foreach (var model in models)
{
    foreach (var node in model.SyntaxTree.GetRoot().DescendantNodes())
    {
        if (node is ObjectCreationExpressionSyntax creation &&
            records.Contains(model.GetTypeInfo(creation).Type?.ToString()))
            Record(model, node, "create");
        if (node is VariableDeclaratorSyntax { Initializer: not null, Identifier.ValueText: "Silver" } variable &&
            SymbolEqualityComparer.Default.Equals(model.GetDeclaredSymbol(variable), silver))
            Record(model, node, "write");
        if (node is not IdentifierNameSyntax id || id.Identifier.ValueText != "Silver") continue;
        if (!SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(id).Symbol, silver)) continue;

        SyntaxNode target = id.Parent is MemberAccessExpressionSyntax member && member.Name == id ? member : id;
        while (target.Parent is ParenthesizedExpressionSyntax ||
               target.Parent is ArgumentSyntax { Parent: TupleExpressionSyntax })
            target = target.Parent is ArgumentSyntax ? target.Parent.Parent : target.Parent;

        // A writable reference can change elsewhere without naming Silver again.
        if (target.Parent is RefExpressionSyntax or MakeRefExpressionSyntax ||
            target.Parent is ArgumentSyntax arg && arg.RefOrOutKeyword.Text is "ref" or "out")
        {
            Console.Error.WriteLine($"Untracked Silver alias at {id.GetLocation().GetLineSpan()}");
            return 1;
        }
        if (target.Parent is AssignmentExpressionSyntax assignment && assignment.Left == target ||
            target.Parent.IsKind(SyntaxKind.PreIncrementExpression) ||
            target.Parent.IsKind(SyntaxKind.PostIncrementExpression) ||
            target.Parent.IsKind(SyntaxKind.PreDecrementExpression) ||
            target.Parent.IsKind(SyntaxKind.PostDecrementExpression))
            Record(model, target.Parent, "write");
    }
}

// Resolve actual overloads, including method group conversions. The source
// expression identifies changes of arguments and repeated identical calls.
var names = entries.Select(m => m.Name).ToHashSet();
foreach (var model in models)
{
    foreach (var node in model.SyntaxTree.GetRoot().DescendantNodes())
    {
        if (node is not ObjectCreationExpressionSyntax &&
            !(node is SimpleNameSyntax id && names.Contains(id.Identifier.ValueText))) continue;
        if (model.GetSymbolInfo(node).Symbol is not IMethodSymbol method ||
            !entries.Contains((method.ReducedFrom ?? method).OriginalDefinition)) continue;
        var use = node.Parent is MemberAccessExpressionSyntax access && access.Name == node ||
            node.Parent is MemberBindingExpressionSyntax ? node.Parent : node;
        if (use.Parent is InvocationExpressionSyntax call && call.Expression == use)
            Record(model, call, "call");
        else
            Record(model, use, use is ObjectCreationExpressionSyntax ? "call" : "reference");
    }
}

JsonSerializer.Serialize(Console.OpenStandardOutput(), rows);
return 0;
