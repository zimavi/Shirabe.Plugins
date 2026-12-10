using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

using Shirabe.Plugins.Sdk.Analyzers;

namespace Shirabe.Plugins.Sdk.Analyzers.Tests;

/// <summary>Compiles a source with the plugin contract on its references and runs the analyzer over it.</summary>
internal static class Harness
{
    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(RealTimeSafeAttribute).Assembly.Location)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    public static MetadataReference[] ReferencesForTests => References;

    /// <summary>
    /// The analyzer's diagnostics as ids, in source order. The source itself must compile without errors. SHDSP007 (a
    /// loop without <c>MethodImpl</c> <c>AggressiveOptimization</c>) is left out unless asked for, so that the other rules' sources stay short.
    /// </summary>
    public static async Task<string[]> RunAsync(string source, bool withLoopRule = false)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest));
        var compilation = CSharpCompilation.Create("Plugin", [tree], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        var broken = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(broken.Count == 0, "The test source does not compile: " + string.Join("; ", broken));

        var result = await compilation.WithAnalyzers([new RealTimeAnalyzer()]).GetAnalyzerDiagnosticsAsync();
        return result.Where(d => withLoopRule || d.Id != "SHDSP007")
            .OrderBy(d => d.Location.SourceSpan.Start).Select(d => d.Id).ToArray();
    }

    /// <summary>A processor with <paramref name="members"/> added to its body.</summary>
    public static string Processor(string members) => $$"""
        using System;
        using System.Runtime.CompilerServices;
        using Shirabe.Plugins;

        public sealed class Fx : IDspProcessor
        {
            private float _gain = 1;
            public void Prepare(DspFormat format, int maxFrames) { }
            public void Dispose() { }
            {{members}}
        }
        """;
}
