namespace Shirabe.Plugins.Sdk.Analyzers.Tests;

/// <summary>SHDSP004 and SHDSP005: what a marked method may call.</summary>
public class CallRuleTests
{
    private static Task<string[]> Run(string statements, string extra = "") => Harness.RunAsync(Harness.Processor($$"""
        [RealTimeSafe] public void Process(Span<float> interleaved) { {{statements}} }
        [RealTimeSafe] public void Reset() { }
        private float[] _buf = new float[4];
        private int _count;
        private Func<float>? _callback;
        private readonly System.Collections.Generic.List<int> _list = new();
        {{extra}}
        """));

    [Theory]
    [InlineData("_gain = Plain(1f);")]
    [InlineData("_gain = Other.Twice(1f);")]
    [InlineData("var n = System.Linq.Enumerable.Count(_buf);")]
    [InlineData("System.Array.Sort(_buf);")]
    [InlineData("var t = System.Environment.TickCount;")]
    [InlineData("var a = interleaved.ToArray();")]
    [InlineData("var p = new Pair(1f);")]
    [InlineData("foreach (var i in _list) { }")]
    [InlineData("var c = Level;")]
    [InlineData("var s = _num + _num;")]
    public async Task A_call_nobody_vouched_for_is_reported(string statements) =>
        Assert.Equal(["SHDSP004"], await Run(statements, """
            private static float Plain(float x) => x;
            private float Level => _gain;
            private struct Pair { public Pair(float a) { } }
            private Num _num;
            private struct Num { public Num(float a) { } public static Num operator +(Num a, Num b) => a; }
            """ + "\n" + "public static class Other { public static float Twice(float x) => x * 2; }"));

    [Theory]
    [InlineData("_gain = Plain(1f);")]
    [InlineData("_gain = Level;")]
    [InlineData("var p = new Pair(1f);")]
    [InlineData("var s = _num + _num;")]
    [InlineData("_gain = Twice(2f);")]
    public async Task Marked_or_trusted_code_may_be_called(string statements) =>
        Assert.Empty(await Run(statements, """
            [RealTimeSafe] private static float Plain(float x) => x;
            private float Level { [RealTimeSafe] get => _gain; }
            private struct Pair { [RealTimeSafe] public Pair(float a) { } }
            private Num _num;
            private struct Num { [RealTimeSafe] public Num(float a) { } [RealTimeSafe] public static Num operator +(Num a, Num b) => a; }
            [RealTimeTrusted("vendor routine, read through: arithmetic only")] private static float Twice(float x) => x * 2;
            """));

    [Fact]
    public async Task A_type_marked_trusted_trusts_all_its_members() =>
        Assert.Empty(await Run("_gain = Vendor.Twice(2f);", """
            [RealTimeTrusted("whole class read through")] private static class Vendor { public static float Twice(float x) => x * 2; }
            """));

    [Theory]
    [InlineData("_gain = Math.Abs(_gain) + MathF.Sin(_gain) + MathF.Sqrt(2f);")]
    [InlineData("var ok = float.IsNaN(_gain) || float.IsInfinity(_gain);")]
    [InlineData("_gain = float.Abs(_gain);")]
    [InlineData("interleaved.Fill(0f); interleaved.Clear(); System.Array.Clear(_buf);")]
    [InlineData("var t = interleaved.Slice(1); t[0] = interleaved.Length;")]
    [InlineData("interleaved[0] = _buf[0];")]
    [InlineData("var s = _buf.AsSpan(); s.CopyTo(interleaved);")]
    [InlineData("var n = System.Numerics.Vector<float>.Count; var v = new System.Numerics.Vector<float>(interleaved); v.CopyTo(interleaved);")]
    [InlineData("var h = System.Numerics.Vector.IsHardwareAccelerated;")]
    [InlineData("var d = new System.Numerics.Vector2(1, 2) + new System.Numerics.Vector2(2, 3);")]
    [InlineData("var l = System.Numerics.BitOperations.Log2(8u);")]
    [InlineData("var b = BitConverter.SingleToInt32Bits(_gain);")]
    [InlineData("var u = System.Runtime.CompilerServices.Unsafe.As<float, int>(ref _gain);")]
    [InlineData("var c = System.Runtime.InteropServices.MemoryMarshal.Cast<float, int>(interleaved);")]
    [InlineData("var x = System.Threading.Interlocked.Exchange(ref _count, 1) + System.Threading.Volatile.Read(ref _count);")]
    [InlineData("var f = (Half)_gain; _gain = (float)f;")]
    [InlineData("foreach (var s in interleaved) { _gain += s; } foreach (var s in _buf) { _gain += s; }")]
    [InlineData("int? n = _count; var m = n.HasValue ? n.Value : 0;")]
    public async Task What_a_dsp_routine_needs_is_on_the_list(string statements) =>
        Assert.Empty(await Run(statements));

    [Fact]
    public async Task A_local_function_is_part_of_the_method()
    {
        Assert.Empty(await Run("float Twice(float x) => x * 2; _gain = Twice(_gain);"));
        Assert.Equal(["SHDSP002"], await Run("float[] Make() => new float[3]; Make();"));
    }

    [Fact]
    public async Task An_auto_property_is_a_field() =>
        Assert.Empty(await Run("Cutoff = Cutoff * 2f;", "private float Cutoff { get; set; } = 1f;"));

    [Fact]
    public async Task A_delegate_call_is_reported() =>
        Assert.Equal(["SHDSP005"], await Run("_gain = _callback!();"));

    [Fact]
    public async Task An_interface_call_is_reported_unless_the_member_is_marked()
    {
        Assert.Equal(["SHDSP005"], await Run("_gain = _gate.Get();", "private IGate _gate = null!; public interface IGate { float Get(); }"));
        Assert.Empty(await Run("_gain = _gate.Get();", "private IGate _gate = null!; public interface IGate { [RealTimeSafe] float Get(); }"));
    }

    [Fact]
    public async Task A_virtual_call_is_reported_unless_the_member_is_marked()
    {
        Assert.Equal(["SHDSP005"], await Run("_gain = _b.Next(1f);", "private Base _b = null!; public class Base { public virtual float Next(float x) => x; }"));
        Assert.Empty(await Run("_gain = _b.Next(1f);", "private Base _b = null!; public class Base { [RealTimeSafe] public virtual float Next(float x) => x; }"));
    }

    [Fact]
    public async Task Members_every_object_has_are_virtual() =>
        Assert.Equal(["SHDSP005"], await Run("var h = _buf.GetHashCode();"));

    [Fact]
    public async Task A_virtual_property_is_reported() =>
        Assert.Equal(["SHDSP005"], await Run("_gain = _b.Level;", "private Base _b = null!; public class Base { public virtual float Level => 1f; }"));

    [Fact]
    public async Task Waiting_and_thread_local_state_keep_their_own_messages()
    {
        Assert.Equal(["SHDSP003"], await Run("System.Threading.Thread.Sleep(1);"));
        Assert.Equal(["SHDSP006"], await Run("_gain = _local.Value;", "private readonly System.Threading.ThreadLocal<float> _local = new();"));
    }

    [Fact]
    public async Task Code_that_is_not_marked_may_call_anything() =>
        Assert.Empty(await Run("", "private void Setup() { var n = System.Linq.Enumerable.Count(_buf); Console.WriteLine(n); }"));
}
