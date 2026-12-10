using System;
using System.Collections.Generic;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Shirabe.Plugins.Sdk.Analyzers;

/// <summary>Walks the body of one <c>[RealTimeSafe]</c> method and reports what must not happen on the audio thread.</summary>
internal sealed class BodyChecker(Action<Diagnostic> report)
{
    // Types whose members wait for something. The rest of System.Threading is judged by the call rules, not named here:
    // CancellationToken.IsCancellationRequested, for one, never waits.
    private static readonly HashSet<string> BlockingThreadingTypes =
    [
        "Monitor", "WaitHandle", "Mutex", "Semaphore", "SemaphoreSlim", "EventWaitHandle", "ManualResetEvent",
        "ManualResetEventSlim", "AutoResetEvent", "ReaderWriterLock", "ReaderWriterLockSlim", "Barrier", "CountdownEvent",
        "Thread", "ThreadPool", "SpinWait", "SpinLock",
    ];

    public void Check(IOperation root) => Walk(root);

    private void Walk(IOperation operation)
    {
        switch (operation)
        {
            // Reported where it is made; what is inside only runs once somebody calls it.
            case IAnonymousFunctionOperation:
                return;
            case IDelegateCreationOperation:
                Allocation(operation, "a delegate is created");
                return;

            case IObjectCreationOperation { Type.IsReferenceType: true } creation:
                Allocation(operation, $"a '{creation.Type!.Name}' is created");
                break;
            case IAnonymousObjectCreationOperation:
                Allocation(operation, "an anonymous type is created");
                break;
            case ITypeParameterObjectCreationOperation:
                Allocation(operation, "'new T()' goes through reflection");
                break;
            case IArrayCreationOperation when !IsStackAlloc(operation):
                Allocation(operation, operation.IsImplicit ? "an array is created for a params call" : "an array is created");
                break;
            case ICollectionExpressionOperation collection when !IsSpan(collection.Type):
                Allocation(operation, "a collection expression creates a collection");
                break;
            case IInterpolatedStringOperation when !operation.ConstantValue.HasValue:
                Allocation(operation, "an interpolated string is built");
                break;
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } when IsString(operation) && !operation.ConstantValue.HasValue:
                Allocation(operation, "strings are joined");
                break;
            case ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add } when IsString(operation):
                Allocation(operation, "strings are joined");
                break;
            case IConversionOperation conversion when conversion.GetConversion().IsBoxing:
                Allocation(operation, $"a '{conversion.Operand.Type?.Name}' is boxed");
                break;
            case IReturnOperation when operation.Kind == OperationKind.YieldReturn:
                Allocation(operation, "an iterator allocates its state machine");
                break;

            case ILockOperation:
                Blocking(operation, "'lock' waits for the lock");
                break;
            case IAwaitOperation:
                Blocking(operation, "'await' hands the method over to the scheduler");
                break;
            case IInvocationOperation invocation:
                CheckMember(operation, invocation.TargetMethod);
                break;
            case IPropertyReferenceOperation property:
                CheckMember(operation, property.Property);
                break;
            case IFieldReferenceOperation field when HasAttribute(field.Field, "ThreadStaticAttribute"):
                report(Diagnostic.Create(Rules.ThreadLocalState, operation.Syntax.GetLocation(), $"'{field.Field.Name}'"));
                break;
        }

        foreach (var child in operation.ChildOperations) Walk(child);
    }

    private void CheckMember(IOperation operation, ISymbol member)
    {
        var type = Outermost(member.ContainingType);
        if (type is null) return;

        var ns = type.ContainingNamespace.ToDisplayString();
        if (ns == "System.Threading" && type.Name is "ThreadLocal" or "AsyncLocal")
        {
            report(Diagnostic.Create(Rules.ThreadLocalState, operation.Syntax.GetLocation(), $"'{type.Name}'"));
        }
        else if (IsBlockingType(ns, type.Name))
        {
            Blocking(operation, $"'{type.Name}.{member.Name}' may wait");
        }
    }

    private static bool IsBlockingType(string ns, string name) =>
        ns == "System.Threading" ? BlockingThreadingTypes.Contains(name)
        : ns == "System.Threading.Tasks" || ns.StartsWith("System.Threading.Tasks.", StringComparison.Ordinal)
          || ns == "System.IO" || ns.StartsWith("System.IO.", StringComparison.Ordinal)
          || ns == "System.Net" || ns.StartsWith("System.Net.", StringComparison.Ordinal)
          || ns == "System" && name is "Console" or "GC"
          || ns == "System.Diagnostics" && name == "Process";

    private void Allocation(IOperation operation, string what) =>
        report(Diagnostic.Create(Rules.Allocates, operation.Syntax.GetLocation(), what));

    private void Blocking(IOperation operation, string what) =>
        report(Diagnostic.Create(Rules.Blocks, operation.Syntax.GetLocation(), what));

    private static INamedTypeSymbol? Outermost(INamedTypeSymbol? type)
    {
        while (type?.ContainingType != null) type = type.ContainingType;
        return type;
    }

    private static bool IsString(IOperation operation) => operation.Type?.SpecialType == SpecialType.System_String;

    private static bool IsSpan(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "Span" or "ReadOnlySpan", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } };

    // stackalloc is an array creation to the operation tree but lives on the stack.
    private static bool IsStackAlloc(IOperation operation) =>
        operation.Syntax is StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax;

    private static bool HasAttribute(ISymbol symbol, string name)
    {
        foreach (var attribute in symbol.GetAttributes())
            if (attribute.AttributeClass?.Name == name) return true;

        return false;
    }
}
