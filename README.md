# Shirabe.Plugins

Shared packages for [Shirabe](https://github.com/zimavi/Shirabe.Client) plugins. .NET 10.

| Package | For | Contents |
|---|---|---|
| `Shirabe.Plugins.Abstractions` | the app and plugins | The entry point, host API, provider contracts, data types and permission ids. No dependencies. |
| `Shirabe.Plugins.Packaging` | the app's installer and authors' tooling | `plugin.json` (read, check) and `.shplugin` packages (pack, inspect, unpack safely). Depends on Abstractions. |

The SDK follows. Plugins are experimental: while the version is 0.x, every minor version may
break the contract.

```
dotnet add package Shirabe.Plugins.Abstractions
```

```csharp
using Shirabe.Plugins;

public sealed class HelloPlugin : IShirabePlugin
{
    public Task StartAsync(IPluginHost host, CancellationToken cancellationToken)
    {
        host.Log("Hello from a plugin");
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask; // stop everything the plugin started
}
```

## What a plugin may do

A plugin only gets what the user allows, and each permission can be switched off at any time; a refused call throws
`PermissionDeniedException`. **This is not a sandbox**: a plugin is ordinary .NET code in the app's process and can do
anything the user's account can. Install only plugins you trust.

## License

Apache-2.0, see [LICENSE.txt](LICENSE.txt).
