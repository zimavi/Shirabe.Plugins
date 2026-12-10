using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Shirabe.Plugins.Sdk.Analyzers.Tests;

/// <summary>SHDSP007: a loop in a marked method must not be compiled at tier 0, or it is compiled again on the audio thread.</summary>
public class TieringRuleTests
{
    private static Task<string[]> Run(string members) => Harness.RunAsync(Harness.Processor(members), withLoopRule: true);

    [Fact]
    public async Task A_marked_method_with_a_loop_needs_the_flag() =>
        Assert.Equal(["SHDSP007"], await Run("""
            [RealTimeSafe] public void Process(Span<float> interleaved) { for (var i = 0; i < interleaved.Length; i++) interleaved[i] *= 0.5f; }
            [RealTimeSafe] public void Reset() { }
            """));

    [Theory]
    [InlineData("for (var i = 0; i < s.Length; i++) s[i] = 0;")]
    [InlineData("foreach (ref var x in s) x = 0;")]
    [InlineData("var i = 0; while (i < s.Length) s[i++] = 0;")]
    [InlineData("var i = 0; do { s[i++] = 0; } while (i < s.Length);")]
    public async Task Every_kind_of_loop_counts(string loop) =>
        Assert.Equal(["SHDSP007"], await Run($$"""
            [RealTimeSafe] public void Process(Span<float> s) { {{loop}} }
            [RealTimeSafe] public void Reset() { }
            """));

    [Fact]
    public async Task A_marked_method_without_a_loop_needs_nothing() =>
        Assert.Empty(await Run("""
            [RealTimeSafe] public void Process(Span<float> interleaved) { if (interleaved.Length > 0) interleaved[0] = 0; }
            [RealTimeSafe] public void Reset() { }
            """));

    [Fact]
    public async Task The_flag_satisfies_it_and_other_flags_do_not() =>
        Assert.Equal(["SHDSP007"], await Run("""
            [RealTimeSafe, MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.NoInlining)]
            public void Process(Span<float> s) { for (var i = 0; i < s.Length; i++) s[i] = 0; }
            [RealTimeSafe, MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Reset() { for (var i = 0; i < 3; i++) { } }
            """));

    [Fact]
    public async Task A_trusted_wrapper_with_a_loop_needs_it_too() =>
        Assert.Equal(["SHDSP007"], await Run("""
            [RealTimeSafe] public void Process(Span<float> s) { Wrapped(s); }
            [RealTimeSafe, RealTimeTrusted("audited")] private static void Wrapped(Span<float> s) { for (var i = 0; i < s.Length; i++) { } }
            [RealTimeSafe] public void Reset() { }
            """));

    [Fact]
    public async Task Unmarked_methods_and_interface_members_are_left_alone()
    {
        var ids = await Harness.RunAsync("""
            using System.Runtime.CompilerServices;
            using Shirabe.Plugins;
            public interface IGate { [RealTimeSafe] float Get(); }
            public abstract class Base { [RealTimeSafe] public abstract float Next(); }
            public class Plain { public float Slow() { for (var i = 0; i < 3; i++) { } return 1f; } }
            """, withLoopRule: true);

        Assert.Empty(ids);
    }

    [Fact]
    public async Task It_cannot_be_turned_off()
    {
        var tree = CSharpSyntaxTree.ParseText("""
            using Shirabe.Plugins;
            public class P { [RealTimeSafe] public float Next() { for (var i = 0; i < 3; i++) { } return 1f; } }
            """, cancellationToken: TestContext.Current.CancellationToken);
        var compilation = CSharpCompilation.Create("Plugin", [tree], Harness.ReferencesForTests);
        var off = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            .WithSpecificDiagnosticOptions(new Dictionary<string, ReportDiagnostic> { ["SHDSP007"] = ReportDiagnostic.Suppress });

        var result = await compilation.WithOptions(off).WithAnalyzers([new RealTimeAnalyzer()], new AnalyzerOptions([]))
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

        Assert.Contains(result, d => d.Id == "SHDSP007");
    }
}
