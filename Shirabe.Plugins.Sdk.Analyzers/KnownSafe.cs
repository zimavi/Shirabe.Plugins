using System;
using System.Collections.Generic;

using Microsoft.CodeAnalysis;

namespace Shirabe.Plugins.Sdk.Analyzers;

/// <summary>
/// The framework members a <c>[RealTimeSafe]</c> method may call without further marks. Short on purpose: it is the only
/// sound way to keep blocking calls out, since a list of banned calls always has holes. Add a type here only when every
/// member of it (bar <see cref="Denied"/>) neither allocates, blocks nor takes a lock.
/// </summary>
internal static class KnownSafe
{
    // Never allowed, on any type below: they build a string, a number from text, or a copy.
    private static readonly HashSet<string> Denied = ["ToString", "ToArray", "Parse", "TryParse", "TryFormat"];

    private static readonly HashSet<string> WholeTypes =
    [
        "System.Math", "System.MathF", "System.Half", "System.Nullable`1",
        "System.Span`1", "System.ReadOnlySpan`1",
        "System.Threading.Volatile", "System.Threading.Interlocked",
        "System.Numerics.Vector", "System.Numerics.Vector`1", "System.Numerics.Vector2", "System.Numerics.Vector3",
        "System.Numerics.Vector4", "System.Numerics.BitOperations",
        "System.Runtime.CompilerServices.Unsafe",
    ];

    // Types of which only some members are safe: the rest copy, build or look things up.
    private static readonly Dictionary<string, HashSet<string>> Members = new()
    {
        ["System.Array"] = ["Length", "LongLength", "Clear"],
        ["System.MemoryExtensions"] = ["AsSpan", "SequenceEqual", "IndexOf", "LastIndexOf", "Contains", "Reverse", "StartsWith", "EndsWith"],
        ["System.BitConverter"] =
        [
            "SingleToInt32Bits", "Int32BitsToSingle", "SingleToUInt32Bits", "UInt32BitsToSingle",
            "DoubleToInt64Bits", "Int64BitsToDouble", "DoubleToUInt64Bits", "UInt64BitsToDouble",
        ],
        ["System.Runtime.InteropServices.MemoryMarshal"] = ["Cast", "GetReference", "CreateSpan", "CreateReadOnlySpan", "AsBytes"],
    };

    public static bool IsAllowed(IMethodSymbol method)
    {
        if (method.ContainingType is not { } type) return false;

        // An accessor is judged by its property's name: Span<T>.Length, not get_Length.
        var name = method.AssociatedSymbol?.Name ?? method.Name;
        if (Denied.Contains(name)) return false;

        if (type.SpecialType is SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Int16
            or SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_UInt16 or SpecialType.System_UInt32
            or SpecialType.System_UInt64 or SpecialType.System_Byte or SpecialType.System_SByte) return true;

        var ns = type.ContainingNamespace.ToDisplayString();
        var full = ns + "." + type.MetadataName;
        if (WholeTypes.Contains(full)) return true;
        if (Members.TryGetValue(full, out var members)) return members.Contains(name);

        return ns == "System.Runtime.Intrinsics" || ns.StartsWith("System.Runtime.Intrinsics.", StringComparison.Ordinal);
    }
}
