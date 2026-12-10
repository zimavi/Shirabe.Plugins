using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Shirabe.Plugins.Sdk.Analyzers;

/// <summary>
/// Checks code that runs on the audio thread. A method marked <c>[RealTimeSafe]</c> must not block, allocate or call
/// anything that might; see <see cref="Rules"/> for what is reported. This is a quality tool, not a security measure.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RealTimeAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [Rules.MustBeMarked, Rules.Allocates, Rules.Blocks, Rules.NotKnownSafe, Rules.Indirect, Rules.ThreadLocalState, Rules.NotPrecompiled, Rules.TrustNeedsReason];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterOperationBlockAction(AnalyzeBody);
        context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
        context.RegisterSymbolAction(AnalyzeTrustMarks, SymbolKind.NamedType, SymbolKind.Method);
        context.RegisterCompilationAction(AnalyzeAssemblyTrustMarks);
    }

    // MethodImplAttributes.AggressiveOptimization; netstandard2.0 does not have it by name.
    private const int AggressiveOptimization = 0x0200;

    // Only what a method says about itself is checked: a marked method, unless it is trusted (checked by hand instead).
    private static void AnalyzeBody(OperationBlockAnalysisContext context)
    {
        if (context.OwningSymbol is not IMethodSymbol method || !Marks.IsMarked(method)) return;

        // The method's own attributes arrive as blocks too, as the object creations they are. Without anything else it has
        // no body (an interface member, an abstract method), and there is nothing to check.
        var bodies = context.OperationBlocks.Where(block => block.Syntax.FirstAncestorOrSelf<AttributeSyntax>() == null).ToList();
        if (bodies.Count == 0) return;

        // Only a loop needs it: a method without one is compiled by the thread that calls it for the first time, which the
        // warm-up already was, and tiers up on a background thread.
        if (((int)method.MethodImplementationFlags & AggressiveOptimization) == 0
            && bodies.Any(body => body.DescendantsAndSelf().OfType<ILoopOperation>().Any()))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.NotPrecompiled, method.Locations[0],
                method.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
        }

        if (Marks.IsTrusted(method)) return;

        var checker = new BodyChecker(context.ReportDiagnostic);
        foreach (var body in bodies) checker.Check(body);
    }

    // What an implementation or override of a marked member must itself be, or the check would stop at the interface.
    private static void AnalyzeType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        foreach (var member in type.GetMembers().OfType<IMethodSymbol>())
        {
            if (member.IsImplicitlyDeclared || Marks.IsMarked(member) || Marks.IsTrusted(member)) continue;
            if (RequiredBy(type, member) is not { } required) continue;

            context.ReportDiagnostic(Diagnostic.Create(Rules.MustBeMarked, member.Locations[0],
                member.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat),
                required.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
        }
    }

    private static IMethodSymbol? RequiredBy(INamedTypeSymbol type, IMethodSymbol method)
    {
        for (var overridden = method.OverriddenMethod; overridden != null; overridden = overridden.OverriddenMethod)
            if (Marks.IsMarked(overridden)) return overridden;

        foreach (var explicitly in method.ExplicitInterfaceImplementations)
            if (Marks.IsMarked(explicitly)) return explicitly;

        foreach (var contract in type.AllInterfaces)
        {
            foreach (var declared in contract.GetMembers().OfType<IMethodSymbol>())
            {
                if (Marks.IsMarked(declared) && SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(declared), method))
                    return declared;
            }
        }

        return null;
    }

    private static void AnalyzeTrustMarks(SymbolAnalysisContext context) =>
        CheckReasons(context.Symbol, context.ReportDiagnostic, context.CancellationToken);

    private static void AnalyzeAssemblyTrustMarks(CompilationAnalysisContext context) =>
        CheckReasons(context.Compilation.Assembly, context.ReportDiagnostic, context.CancellationToken);

    private static void CheckReasons(ISymbol symbol, Action<Diagnostic> report, CancellationToken cancellationToken)
    {
        foreach (var mark in Marks.TrustedMarksOn(symbol))
        {
            var reason = mark.ConstructorArguments.Length > 0 ? mark.ConstructorArguments[0].Value as string : null;
            if (!string.IsNullOrWhiteSpace(reason)) continue;

            var location = mark.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation()
                           ?? symbol.Locations.FirstOrDefault() ?? Location.None;
            report(Diagnostic.Create(Rules.TrustNeedsReason, location));
        }
    }
}
