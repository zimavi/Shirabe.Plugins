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

    public static readonly DiagnosticDescriptor Allocates = Error(
        "SHDSP002",
        "Allocation on the audio thread",
        "This allocates on the audio thread: {0}");

    public static readonly DiagnosticDescriptor Blocks = Error(
        "SHDSP003",
        "Blocking on the audio thread",
        "This may block the audio thread: {0}");

    public static readonly DiagnosticDescriptor NotKnownSafe = Error(
        "SHDSP004",
        "Call to code that is not known to be real-time safe",
        "'{0}' is not known to be real-time safe: mark it [RealTimeSafe] if it is your own, or put the call in a method marked "
        + "[RealTimeSafe] and [RealTimeTrusted(\"reason\")] if you have checked it by hand");

    public static readonly DiagnosticDescriptor Indirect = Error(
        "SHDSP005",
        "Call that may reach code that is not real-time safe",
        "A call to '{0}' may reach code that is not real-time safe: {1}");

    // A warning that can be tuned: whether tier-0 code on the audio thread matters is for the proof test to say.
    public static readonly DiagnosticDescriptor NotPrecompiled = new(
        "SHDSP007",
        "Marked method is not compiled ahead of its first call",
        "'{0}' should have MethodImplOptions.AggressiveOptimization (or AggressiveInlining), so that slow unoptimized code never runs on the audio thread",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ThreadLocalState = Error(
        "SHDSP006",
        "Thread-local state on the audio thread",
        "{0} is thread-local, and the warm-up that prepares a processor runs on another thread");

    public static readonly DiagnosticDescriptor TrustNeedsReason = Error(
        "SHDSP008",
        "[RealTimeTrusted] needs a reason",
        "[RealTimeTrusted] needs a reason that says why the code is safe on the audio thread");

    private static DiagnosticDescriptor Error(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true,
            customTags: [WellKnownDiagnosticTags.NotConfigurable]);
}
