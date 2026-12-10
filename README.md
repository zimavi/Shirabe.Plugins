# Shirabe.Plugins

Shared packages for [Shirabe](https://github.com/zimavi/Shirabe.Client) plugins. .NET 10.

| Package | For | Contents |
|---|---|---|
| `Shirabe.Plugins.Abstractions` | the app and plugins | The entry point, host API, provider contracts, data types and permission ids. No dependencies. |
| `Shirabe.Plugins.Packaging` | the app's installer and authors' tooling | `plugin.json` (read, check) and `.shplugin` packages (pack, inspect, unpack safely). Depends on Abstractions. |
| `Shirabe.Plugins.Sdk` | plugin authors | Reference it from a plugin project: a base class and settings/permission helpers, and a build step that checks `plugin.json` and produces the `.shplugin`, and the real-time checker for DSP code. Brings Abstractions along. |

Plugins are experimental: while the version is 0.x, every minor version may break the contract.

## Writing a plugin

```
dotnet new classlib
dotnet add package Shirabe.Plugins.Sdk
```

Add a `plugin.json` next to the project file; its `version` must equal the project's `<Version>` and its `entry` must be the
assembly the project builds (the build fails with the reason when they differ):

```json
{
  "id": "example.com.hello",
  "name": "Hello",
  "version": "1.0.0",
  "api": "0.2",
  "entry": "Hello.dll",
  "authors": ["you"],
  "permissions": ["notifications"]
}
```

```csharp
using Shirabe.Plugins;

public sealed class HelloPlugin : ShirabePlugin
{
    protected override Task OnStartAsync(CancellationToken cancellationToken)
    {
        Host.Log("Hello from a plugin");
        WhenLanguageChanges((_, _) => Host.Log("Language is now " + Host.Language)); // removed when the plugin stops
        return Task.CompletedTask;
    }
}
```

`dotnet build` writes `example.com.hello-1.0.0.shplugin` next to the assembly. Set `<ShirabePluginPack>false</ShirabePluginPack>` to
skip it, or `<ShirabePluginManifest>` to name another manifest file. The build step runs in the .NET SDK's MSBuild (`dotnet
build`, Rider, VS Code); Visual Studio's own MSBuild is not supported. Without the Sdk, implement `IShirabePlugin` from
`Shirabe.Plugins.Abstractions` yourself.

A plugin must end everything it starts (threads, timers, event handlers) when it stops, or Shirabe cannot unload it
from memory until it restarts.

Working examples are in [`samples/`](samples).

## What a plugin may do

A plugin only gets what the user allows, and each permission can be switched off at any time; a refused call throws
`PermissionDeniedException`.

**Until Shirabe's plugin sandbox is released, this is not a sandbox**: a plugin is ordinary .NET code in the app's
process and can do anything the user's account can. Install only plugins you trust.

The sandbox (in development) runs each plugin in a process of its own that the system restricts, so write plugins this
way now:

- Reach the network only through `Host.Http`; a client of your own gets nowhere.
- Keep files in `Host.DataFolder`; the rest of the user's files cannot be read or written.
- Do not count on starting other programs.
- A cover a plugin points to must be on a server listed under `network`.

A plugin that cannot work like that can ask in `plugin.json` to run inside the app:

```json
"isolation": "inprocess"
```

The user is warned and has to accept it, because such a plugin can do anything the user's account can, and can take
Shirabe down with it.

## Effects on the sound (DSP)

A plugin can change the sound: register an `IDspProcessorFactory` with `Host.Register(...)`. It needs the `audio.dsp`
permission and `"isolation": "inprocess"` in `plugin.json`, because the effect runs on Shirabe's audio thread, inside the
output device's callback. A block that takes too long, or a pause for garbage collection, is heard as a dropout.

```csharp
public sealed class LowPass : IDspProcessor
{
    private float _state;
    private volatile float _coefficient = 0.1f;   // changed from a setting, never by rebuilding the processor

    public void Prepare(DspFormat format, int maxFrames) { /* may allocate: make every buffer here */ }
    public void Dispose() { }

    [RealTimeSafe, MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Process(Span<float> interleaved)
    {
        var k = _coefficient;
        for (var i = 0; i < interleaved.Length; i++) interleaved[i] = _state += k * (interleaved[i] - _state);
    }

    [RealTimeSafe, MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Reset() => _state = 0;
}
```

An effect that delays the sound (a lookahead limiter, say) says by how much in `LatencyFrames`, after `Prepare`; the
default is 0. Shirabe then takes it off the playback position, so the lyrics stay in step with what is heard.

`Process` and `Reset` must carry `[RealTimeSafe]`, and Shirabe refuses an effect whose methods do not. The analyzer that
comes with `Shirabe.Plugins.Sdk` checks every marked method as you build:

| Id | Reports |
|---|---|
| SHDSP001 | A member that implements or overrides a `[RealTimeSafe]` member is not marked itself |
| SHDSP002 | Allocation: `new` of a class, arrays (also a `params` call's), delegates, boxing, string building, iterators |
| SHDSP003 | Waiting: `lock`, `await`, threads, tasks, files, sockets, `Console`, `GC` |
| SHDSP004 | A call to code that is not marked, not trusted and not on the list below |
| SHDSP005 | A delegate, interface or virtual call whose member is not marked |
| SHDSP006 | Thread-local state (`[ThreadStatic]`, `ThreadLocal`, `AsyncLocal`): the warm-up runs on another thread |
| SHDSP007 | A marked method with a loop has no `MethodImpl(MethodImplOptions.AggressiveOptimization)`: the runtime would compile it again on the audio thread after about a thousand iterations |
| SHDSP008 | `[RealTimeTrusted]` without a reason |

The errors cannot be lowered by `.editorconfig` or silenced with `#pragma`. A marked method may call other marked
methods and: `Math`, `MathF`, `Half`, `Nullable<T>`, `Span<T>`, `ReadOnlySpan<T>`, `Volatile`, `Interlocked`, the
`System.Numerics` vectors, `BitOperations`, `Unsafe`, the number types, `System.Runtime.Intrinsics`, and some members of
`Array` (`Length`, `Clear`), `MemoryExtensions` (`AsSpan`, `SequenceEqual`, `IndexOf`, ...), `BitConverter` (the bit conversions)
and `MemoryMarshal` (`Cast`, ...). Never `ToString`, `ToArray`, `Parse` and the like.

For code the analyzer cannot see into (another library), check it by hand and put the call in a wrapper:

```csharp
[RealTimeSafe, RealTimeTrusted("Vendor.Dsp 2.1: read through, arithmetic only"), MethodImpl(MethodImplOptions.AggressiveOptimization)]
private static float Filter(float x) => Vendor.Dsp.Filter(x);
```

The analyzer does not look inside a trusted method, and the reason is what a reviewer reads. **What this is and is not:**
it is a quality tool, not security: a plugin built without it can do anything an in-process plugin can. An effect that
allocates nothing can still be paused by a garbage collection another thread starts, and the first call of managed code
may need the JIT; Shirabe warms an effect up before it uses it, but hard real-time needs native DSP.

## License

Apache-2.0, see [LICENSE.txt](LICENSE.txt).
