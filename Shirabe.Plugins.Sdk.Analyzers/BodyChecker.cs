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
        // A constant (a folded "a" + "b", a nameof) runs nothing.
        if (operation.ConstantValue.HasValue) return;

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
            case IObjectCreationOperation { Constructor: { IsImplicitlyDeclared: false } constructor }:
                CheckCall(operation, constructor);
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
            case IInterpolatedStringOperation:
                Allocation(operation, "an interpolated string is built");
                break;
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } when IsString(operation):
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
                if (!ReportedAsSpecial(operation, invocation.TargetMethod)) CheckCall(operation, invocation.TargetMethod);
                break;
            case IPropertyReferenceOperation property:
                CheckProperty(property);
                break;
            case IBinaryOperation or IUnaryOperation or IConversionOperation or IIncrementOrDecrementOperation
                or ICompoundAssignmentOperation when OperatorOf(operation) is { } operatorMethod:
                CheckCall(operation, operatorMethod);
                break;
            case IForEachLoopOperation loop when !IsSimpleSequence(WithoutImplicitConversions(loop.Collection).Type):
                NotKnownSafe(operation, $"foreach over '{WithoutImplicitConversions(loop.Collection).Type?.Name}'");
                break;
            case IDynamicInvocationOperation or IDynamicMemberReferenceOperation or IDynamicObjectCreationOperation:
                NotKnownSafe(operation, "a dynamic call");
                break;
            case IFunctionPointerInvocationOperation:
                Indirect(operation, "a function pointer", "its target cannot be known");
                break;
            case IFieldReferenceOperation field when HasAttribute(field.Field, "ThreadStaticAttribute"):
                report(Diagnostic.Create(Rules.ThreadLocalState, operation.Syntax.GetLocation(), $"'{field.Field.Name}'"));
                break;
        }

        foreach (var child in operation.ChildOperations) Walk(child);
    }

    // Thread-local state and waiting have a message of their own, so they are told apart before the general call rules.
    private bool ReportedAsSpecial(IOperation operation, ISymbol member)
    {
        var type = Outermost(member.ContainingType);
        if (type is null) return false;

        var ns = type.ContainingNamespace.ToDisplayString();
        if (ns == "System.Threading" && type.Name is "ThreadLocal" or "AsyncLocal")
        {
            report(Diagnostic.Create(Rules.ThreadLocalState, operation.Syntax.GetLocation(), $"'{type.Name}'"));
            return true;
        }

        if (!IsBlockingType(ns, type.Name)) return false;

        Blocking(operation, $"'{type.Name}.{member.Name}' may wait");
        return true;
    }

    private void CheckProperty(IPropertyReferenceOperation reference)
    {
        var property = reference.Property;
        if (ReportedAsSpecial(reference, property)) return;

        // Reading, writing or both: only the accessors that run are called.
        var written = reference.Parent is IAssignmentOperation assignment && assignment.Target == reference
                      || reference.Parent is IIncrementOrDecrementOperation;
        var read = !written || reference.Parent is ICompoundAssignmentOperation or IIncrementOrDecrementOperation;
        if (read && property.GetMethod is { } getter) CheckCall(reference, getter);
        if (written && property.SetMethod is { } setter) CheckCall(reference, setter);
    }

    private void CheckCall(IOperation operation, IMethodSymbol called)
    {
        var method = called.OriginalDefinition;
        if (method.MethodKind == MethodKind.LocalFunction) return; // its body is part of this one, and is walked

        if (method.MethodKind == MethodKind.DelegateInvoke)
        {
            Indirect(operation, Describe(method), "a delegate cannot be marked");
        }
        else if (Marks.IsMarkedOrOverridesMarked(method) || Marks.IsTrusted(method) || KnownSafe.IsAllowed(method))
        {
            return;
        }
        else if (method.IsVirtual || method.IsAbstract || method.IsOverride || method.ContainingType?.TypeKind == TypeKind.Interface)
        {
            Indirect(operation, Describe(method), "it is virtual or an interface member and is not marked [RealTimeSafe]");
        }
        else if (!IsTrivialAutoAccessor(method))
        {
            NotKnownSafe(operation, Describe(method));
        }
    }

    // get; and set; with no body are a field read and write.
    private static bool IsTrivialAutoAccessor(IMethodSymbol method)
    {
        if (method.AssociatedSymbol is not IPropertySymbol) return false;
        if (method.IsImplicitlyDeclared) return true;

        foreach (var reference in method.DeclaringSyntaxReferences)
            if (reference.GetSyntax() is AccessorDeclarationSyntax { Body: null, ExpressionBody: null }) return true;

        return false;
    }

    private static string Describe(IMethodSymbol method) =>
        method.MethodKind == MethodKind.Constructor ? $"new {method.ContainingType.Name}(...)"
        : method.AssociatedSymbol is { } member ? $"{method.ContainingType.Name}.{member.Name}"
        : $"{method.ContainingType.Name}.{method.Name}";

    // A user-defined operator or conversion is a call; the built-in ones have no method.
    private static IMethodSymbol? OperatorOf(IOperation operation) => operation switch
    {
        IBinaryOperation o => o.OperatorMethod,
        IUnaryOperation o => o.OperatorMethod,
        IConversionOperation o => o.OperatorMethod,
        IIncrementOrDecrementOperation o => o.OperatorMethod,
        ICompoundAssignmentOperation o => o.OperatorMethod,
        _ => null,
    };

    // An array is handed to foreach as an IEnumerable, though the loop indexes it.
    private static IOperation WithoutImplicitConversions(IOperation operation)
    {
        while (operation is IConversionOperation { IsImplicit: true, OperatorMethod: null } conversion) operation = conversion.Operand;
        return operation;
    }

    private static bool IsSimpleSequence(ITypeSymbol? type) => type?.TypeKind == TypeKind.Array || IsSpan(type);

    private static bool IsBlockingType(string ns, string name) =>
        ns == "System.Threading" ? BlockingThreadingTypes.Contains(name)
        : ns == "System.Threading.Tasks" || ns.StartsWith("System.Threading.Tasks.", StringComparison.Ordinal)
          || ns == "System.IO" || ns.StartsWith("System.IO.", StringComparison.Ordinal)
          || ns == "System.Net" || ns.StartsWith("System.Net.", StringComparison.Ordinal)
          || ns == "System" && name is "Console" or "GC"
          || ns == "System.Diagnostics" && name == "Process";

    private void Allocation(IOperation operation, string what) =>
        report(Diagnostic.Create(Rules.Allocates, operation.Syntax.GetLocation(), what));

    private void NotKnownSafe(IOperation operation, string what) =>
        report(Diagnostic.Create(Rules.NotKnownSafe, operation.Syntax.GetLocation(), what));

    private void Indirect(IOperation operation, string what, string why) =>
        report(Diagnostic.Create(Rules.Indirect, operation.Syntax.GetLocation(), what, why));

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
