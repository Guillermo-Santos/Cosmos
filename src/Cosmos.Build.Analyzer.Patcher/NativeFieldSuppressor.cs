// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Cosmos.Build.Analyzer.Patcher;

/// <summary>Native storage is supplied by the linker, so C# sees no assignment.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NativeFieldSuppressor : DiagnosticSuppressor
{
    private static readonly SuppressionDescriptor s_nativeStorage =
        new("COSMOSSPR001", "CS0649", "The linker binds this field to native storage.");

    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions => [s_nativeStorage];

    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        foreach (var diagnostic in context.ReportedDiagnostics)
        {
            var location = diagnostic.Location;
            if (location.SourceTree is not { } tree ||
                tree.GetRoot(context.CancellationToken).FindNode(location.SourceSpan) is not VariableDeclaratorSyntax variable ||
                context.GetSemanticModel(tree).GetDeclaredSymbol(variable, context.CancellationToken) is not IFieldSymbol { IsStatic: true } field)
            {
                continue;
            }

            if (field.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is
                "Cosmos.Build.API.Attributes.NativeSymbolAttribute" or "Cosmos.Build.API.Attributes.NativeAddressAttribute"))
            {
                context.ReportSuppression(Suppression.Create(s_nativeStorage, diagnostic));
            }
        }
    }
}
