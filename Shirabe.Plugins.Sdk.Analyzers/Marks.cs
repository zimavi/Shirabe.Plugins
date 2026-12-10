using System.Collections.Generic;
using System.Linq;

using Microsoft.CodeAnalysis;

namespace Shirabe.Plugins.Sdk.Analyzers;

/// <summary>
/// The two attributes, found by name only: the checker works in any project that declares attributes called
/// <c>RealTimeSafeAttribute</c> and <c>RealTimeTrustedAttribute</c>, so an engine does not have to reference the plugin contract.
/// </summary>
internal static class Marks
{
    private const string Safe = "RealTimeSafeAttribute";
    private const string Trusted = "RealTimeTrustedAttribute";

    /// <summary>The member is marked <c>[RealTimeSafe]</c>: its body is checked, and others may call it.</summary>
    public static bool IsMarked(ISymbol symbol) => Has(symbol, Safe);

    /// <summary>The method is marked, or overrides one that is (a call through the derived type is as safe as through the base).</summary>
    public static bool IsMarkedOrOverridesMarked(IMethodSymbol method)
    {
        for (var current = method; current != null; current = current.OverriddenMethod)
            if (IsMarked(current)) return true;

        return false;
    }

    public static bool HasTrustedMark(ISymbol symbol) => Has(symbol, Trusted);

    /// <summary>
    /// Checked by hand: the member, a type around it or its assembly carries <c>[RealTimeTrusted]</c>, so the analyzer neither
    /// looks into it nor objects to a call to it.
    /// </summary>
    public static bool IsTrusted(ISymbol symbol)
    {
        for (var current = symbol; current != null; current = current.ContainingSymbol)
            if (Has(current, Trusted)) return true;

        return symbol.ContainingAssembly is { } assembly && Has(assembly, Trusted);
    }

    public static IEnumerable<AttributeData> TrustedMarksOn(ISymbol symbol) =>
        symbol.GetAttributes().Where(a => a.AttributeClass?.Name == Trusted);

    private static bool Has(ISymbol symbol, string name)
    {
        foreach (var attribute in symbol.GetAttributes())
            if (attribute.AttributeClass?.Name == name) return true;

        return false;
    }
}
