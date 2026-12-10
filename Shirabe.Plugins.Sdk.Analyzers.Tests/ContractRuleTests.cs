namespace Shirabe.Plugins.Sdk.Analyzers.Tests;

/// <summary>SHDSP001 and SHDSP008: what the marks themselves must look like.</summary>
public class ContractRuleTests
{
    [Fact]
    public async Task A_processor_with_both_audio_thread_members_marked_is_clean()
    {
        var ids = await Harness.RunAsync(Harness.Processor("""
            [RealTimeSafe] public void Process(Span<float> interleaved) { }
            [RealTimeSafe] public void Reset() { }
            """));

        Assert.Empty(ids);
    }

    [Theory]
    [InlineData("public void Process(Span<float> interleaved) { }\n[RealTimeSafe] public void Reset() { }")]
    [InlineData("[RealTimeSafe] public void Process(Span<float> interleaved) { }\npublic void Reset() { }")]
    public async Task Process_and_Reset_must_be_marked(string members) =>
        Assert.Equal(["SHDSP001"], await Harness.RunAsync(Harness.Processor(members)));

    [Fact]
    public async Task Both_missing_is_reported_twice()
    {
        var ids = await Harness.RunAsync(Harness.Processor("public void Process(Span<float> interleaved) { }\npublic void Reset() { }"));

        Assert.Equal(["SHDSP001", "SHDSP001"], ids);
    }

    [Fact]
    public async Task An_explicit_implementation_must_be_marked_too()
    {
        var ids = await Harness.RunAsync(Harness.Processor("""
            void IDspProcessor.Process(Span<float> interleaved) { }
            [RealTimeSafe] public void Reset() { }
            """));

        Assert.Equal(["SHDSP001"], ids);
    }

    [Fact]
    public async Task An_override_of_a_marked_member_must_be_marked()
    {
        var ids = await Harness.RunAsync("""
            using Shirabe.Plugins;
            public class Base { [RealTimeSafe] public virtual float Next(float x) => x; }
            public class Derived : Base { public override float Next(float x) => x * 2; }
            public class Marked : Base { [RealTimeSafe] public override float Next(float x) => x * 3; }
            """);

        Assert.Equal(["SHDSP001"], ids);
    }

    [Fact]
    public async Task Code_nobody_marked_is_left_alone()
    {
        var ids = await Harness.RunAsync("""
            using System.Collections.Generic;
            public class Plain { public List<int> Make() => new() { 1, 2 }; }
            """);

        Assert.Empty(ids);
    }

    [Theory]
    [InlineData("[RealTimeTrusted(\"\")]")]
    [InlineData("[RealTimeTrusted(\"  \")]")]
    [InlineData("[RealTimeTrusted(null!)]")]
    public async Task A_trust_mark_without_a_reason_is_an_error(string mark)
    {
        var ids = await Harness.RunAsync($$"""
            using Shirabe.Plugins;
            public class Lib { {{mark}} public static float Fast(float x) => x; }
            """);

        Assert.Equal(["SHDSP008"], ids);
    }

    [Fact]
    public async Task A_trust_mark_with_a_reason_is_fine_on_a_method_a_type_and_the_assembly()
    {
        var ids = await Harness.RunAsync("""
            using Shirabe.Plugins;
            [assembly: RealTimeTrusted("Vendor.Dsp 2.1, read through: arithmetic only")]
            [RealTimeTrusted("whole type checked")] public class A { }
            public class B { [RealTimeTrusted("pure arithmetic")] public static float Fast(float x) => x; }
            """);

        Assert.Empty(ids);
    }

    [Fact]
    public async Task An_assembly_trust_mark_without_a_reason_is_an_error()
    {
        var ids = await Harness.RunAsync("""
            using Shirabe.Plugins;
            [assembly: RealTimeTrusted("")]
            """);

        Assert.Equal(["SHDSP008"], ids);
    }

    [Fact]
    public async Task These_errors_cannot_be_silenced_with_a_pragma()
    {
        var ids = await Harness.RunAsync("""
            using Shirabe.Plugins;
            #pragma warning disable SHDSP008
            public class Lib { [RealTimeTrusted("")] public static float Fast(float x) => x; }
            #pragma warning restore SHDSP008
            """);

        Assert.Equal(["SHDSP008"], ids);
    }
}
