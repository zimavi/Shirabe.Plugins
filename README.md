# Shirabe.Plugins

Shared packages for [Shirabe](https://github.com/zimavi/Shirabe.Client) plugins. .NET 10.

| Package | For | Contents |
|---|---|---|
| `Shirabe.Plugins.Abstractions` | the app and plugins | The entry point, host API, provider contracts, data types and permission ids. No dependencies. |
| `Shirabe.Plugins.Packaging` | the app's installer and authors' tooling | `plugin.json` (read, check) and `.shplugin` packages (pack, inspect, unpack safely). Depends on Abstractions. |
| `Shirabe.Plugins.Sdk` | plugin authors | Reference it from a plugin project: a base class and settings/permission helpers, and a build step that checks `plugin.json` and produces the `.shplugin`. Brings Abstractions along. |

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

## License

Apache-2.0, see [LICENSE.txt](LICENSE.txt).
