using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Shirabe.Plugins.Sdk.Analyzers.Tests;

/// <summary>SHDSP007: a warning, so that tier-0 code is not what the audio thread meets first.</summary>
public class TieringRuleTests
{
    private static Task<string[]> Run(string members) => Harness.RunAsync(Harness.Processor(members), withTieringWarning: true);

    [Fact]
    public async Task Marked_methods_without_the_flag_are_warned_about() =>
        Assert.Equal(["SHDSP007", "SHDSP007"], await Run("""
            [RealTimeSafe] public void Process(Span<float> interleaved) { }
            [RealTimeSafe] public void Reset() { }
            """));

    [Theory]
    [InlineData("MethodImplOptions.AggressiveOptimization")]
    [InlineData("MethodImplOptions.AggressiveInlining")]
    [InlineData("MethodImplOptions.AggressiveOptimization | MethodImplOptions.NoInlining")]
    public async Task Either_flag_is_enough(string flags) =>
        Assert.Empty(await Run($$"""
            [RealTimeSafe, MethodImpl({{flags}})] public void Process(Span<float> interleaved) { }
            [RealTimeSafe, MethodImpl({{flags}})] public void Reset() { }
            """));

    [Fact]
    public async Task Unmarked_methods_and_interface_members_are_left_alone()
    {
        var ids = await Harness.RunAsync("""
            using System.Runtime.CompilerServices;
            using Shirabe.Plugins;
            public interface IGate { [RealTimeSafe] float Get(); }
            public abstract class Base { [RealTimeSafe] public abstract float Next(); }
            public class Plain { public float Slow() => 1f; }
            """, withTieringWarning: true);

        Assert.Empty(ids);
    }

    [Fact]
    public async Task The_warning_can_be_turned_off_unlike_the_errors()
    {
        var tree = CSharpSyntaxTree.ParseText("""
            using Shirabe.Plugins;
            public class P { [RealTimeSafe] public float Next() => 1f; }
            """, cancellationToken: TestContext.Current.CancellationToken);
        var compilation = CSharpCompilation.Create("Plugin", [tree], Harness.ReferencesForTests);
        var options = new AnalyzerOptions([]);
        var off = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic> { ["SHDSP007"] = ReportDiagnostic.Suppress });

        var result = await compilation.WithOptions(off).WithAnalyzers([new RealTimeAnalyzer()], options)
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain(result, d => d.Id == "SHDSP007");
    }
}
