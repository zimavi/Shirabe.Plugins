namespace Shirabe.Plugins.Sdk.Analyzers.Tests;

/// <summary>SHDSP002, SHDSP003 and SHDSP006: what a marked method's body may not do.</summary>
public class BodyRuleTests
{
    // A processor whose Process holds the statements under test. Marked helpers go in extra.
    private static Task<string[]> Run(string statements, string extra = "") => Harness.RunAsync(Harness.Processor($$"""
        [RealTimeSafe] public void Process(Span<float> interleaved) { {{statements}} }
        [RealTimeSafe] public void Reset() { }
        private string _name = "";
        private float[] _buf = new float[4];
        private int _count;
        {{extra}}
        """));

    [Theory]
    [InlineData("var l = new System.Collections.Generic.List<int>();")]
    [InlineData("var a = new float[16];")]
    [InlineData("object o = _gain;")]
    [InlineData("var s = $\"gain {_gain}\";")]
    [InlineData("var s = _name + _name;")]
    [InlineData("_name += \"x\";")]
    [InlineData("Action a = () => _gain = 2;")]
    [InlineData("Func<float> f = Own;")]
    [InlineData("float[] a = [1f, 2f];")]
    [InlineData("var x = new { A = 1 };")]
    [InlineData("var e = new Exception();")]
    public async Task Allocation_is_reported(string statements) =>
        Assert.Equal(["SHDSP002"], await Run(statements, "[RealTimeSafe] private static float Own() => 1;"));

    [Fact]
    public async Task A_params_call_allocates_its_array() =>
        Assert.Equal(["SHDSP002"], await Run("_gain = Sum(1f, 2f);", "[RealTimeSafe] private static float Sum(params float[] v) => 0;"));

    [Fact]
    public async Task An_iterator_allocates()
    {
        var ids = await Run("", "[RealTimeSafe] private static System.Collections.Generic.IEnumerable<int> Many() { yield return 1; }");

        Assert.Equal(["SHDSP002"], ids);
    }

    [Fact]
    public async Task A_lambda_is_reported_once_and_not_by_what_is_inside_it() =>
        Assert.Equal(["SHDSP002"], await Run("Action a = () => { var l = new System.Collections.Generic.List<int>(); };"));

    [Theory]
    [InlineData("Span<float> s = stackalloc float[4];")]
    [InlineData("Span<float> s = [1f, 2f];")]
    [InlineData("var v = new System.Numerics.Vector2(1, 2);")]
    [InlineData("var t = (1, 2f);")]
    [InlineData("const string s = \"a\" + \"b\"; var n = s.Length;")]
    [InlineData("var c = new Own();")]
    [InlineData("var n = System.Threading.Interlocked.Increment(ref _count);")]
    [InlineData("var n = System.Threading.Volatile.Read(ref _count);")]
    [InlineData("var n = _buf.Length; interleaved[0] = _buf[0] * _gain;")]
    public async Task What_lives_on_the_stack_is_fine(string statements) =>
        Assert.Empty(await Run(statements, "private struct Own { }"));

    [Fact]
    public async Task Code_that_is_not_marked_may_allocate() =>
        Assert.Empty(await Run("", "private void Setup() { var a = new float[3]; var l = new System.Collections.Generic.List<int>(); }"));

    [Fact]
    public async Task Trusted_code_is_not_looked_into() =>
        Assert.Empty(await Run("", """
            [RealTimeSafe, RealTimeTrusted("calls a vendor routine that was read through")]
            private static void Vendor() { var a = new float[3]; }
            """));

    [Theory]
    [InlineData("lock (_buf) { _gain = 1; }")]
    [InlineData("System.Threading.Monitor.Enter(_buf);")]
    [InlineData("System.Threading.Thread.Sleep(1);")]
    [InlineData("var e = System.IO.File.Exists(\"x\");")]
    [InlineData("System.Console.WriteLine();")]
    [InlineData("System.GC.Collect();")]
    public async Task Blocking_is_reported(string statements) =>
        Assert.Equal(["SHDSP003"], await Run(statements));

    [Fact]
    public async Task Waiting_on_a_task_is_reported() =>
        Assert.Equal(["SHDSP003"], await Run("Wait(null!);", "[RealTimeSafe] private static void Wait(System.Threading.Tasks.Task t) { t.Wait(); }"));

    [Fact]
    public async Task Await_is_reported_with_what_it_waits_for()
    {
        var ids = await Run("", """
            [RealTimeSafe]
            private static async System.Threading.Tasks.Task Later() { await System.Threading.Tasks.Task.Delay(1); }
            """);

        Assert.Equal(["SHDSP003", "SHDSP003"], ids);
    }

    [Fact]
    public async Task A_thread_static_field_is_reported() =>
        Assert.Equal(["SHDSP006"], await Run("_gain = _t;", "[ThreadStatic] private static float _t;"));

    [Fact]
    public async Task A_thread_local_is_reported_and_not_as_blocking() =>
        Assert.Equal(["SHDSP006"], await Run("_gain = _tl.Value;", "private readonly System.Threading.ThreadLocal<float> _tl = new();"));
}
