using System;

using Microsoft.CodeAnalysis;

namespace Shirabe.Plugins.Sdk.Analyzers;

/// <summary>
/// The diagnostics. Errors carry <c>NotConfigurable</c>: neither an .editorconfig nor a ruleset can lower them. The way past a
/// call the analyzer cannot judge is <c>[RealTimeTrusted("reason")]</c>, which a reviewer can see.
/// </summary>
internal static class Rules
{
    private const string Category = "Shirabe.RealTime";

    public static readonly DiagnosticDescriptor MustBeMarked = Error(
        "SHDSP001",
        "Implementation of a [RealTimeSafe] member must be marked",
        "'{0}' implements or overrides '{1}', which is [RealTimeSafe], so it must be marked [RealTimeSafe] too");

    public static readonly DiagnosticDescriptor TrustNeedsReason = Error(
        "SHDSP008",
        "[RealTimeTrusted] needs a reason",
        "[RealTimeTrusted] needs a reason that says why the code is safe on the audio thread");

    private static DiagnosticDescriptor Error(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            customTags: [WellKnownDiagnosticTags.NotConfigurable]);
}
