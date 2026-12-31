// This code is licensed under the BSD 3-Clause license (see LICENSE for details)

using Cosmos.Build.Analyzer.Patcher;
using Cosmos.Build.API.Attributes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Cosmos.Tests.Build.Analyzer.Patcher;

public class NativeFieldSuppressorTests
{
    [Fact]
    public async Task UnassignedFieldWarningRemainsForOrdinaryStorage()
    {
        const string source = """
            using Cosmos.Build.API.Attributes;
            public static class Storage
            {
                [NativeSymbol("counter")] private static int s_counter;
                [NativeAddress(4096)] private static int s_register;
                private static int s_ordinary;
                public static int Read() => s_counter + s_register + s_ordinary;
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create("Test", [tree],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(NativeSymbolAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
                MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("netstandard").Location)
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var diagnostics = await compilation.WithAnalyzers([new NativeFieldSuppressor()]).GetAllDiagnosticsAsync();
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var warning = Assert.Single(diagnostics, d => d.Id == "CS0649" && !d.IsSuppressed);
        Assert.Equal("s_ordinary", tree.GetText().ToString(warning.Location.SourceSpan));
    }
}
