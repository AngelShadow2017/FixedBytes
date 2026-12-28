using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace FixedBytes.Generator;

[Generator]
public sealed class EraseGenerator : ISourceGenerator
{
    private static readonly DiagnosticDescriptor CannotErase = new(
        "FB001", "Cannot infer fixed storage", "Cannot generate Erase() for '{0}': {1}",
        "FixedBytes", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnsafeRequired = new(
        "FB002", "Fixed buffers require unsafe code",
        "Enable Allow unsafe Code for this assembly (AllowUnsafeBlocks in .NET) to use FixedBytes",
        "FixedBytes", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor TooSmall = new(
        "FB003", "FixedBytes capacity too small",
        "'{0}' requires {1} bytes. Bytes{2} has only {2} bytes. Choose a larger capacity or use Erase()",
        "FixedBytes", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InvalidSlot = new(
        "FB004", "Unsupported FixedBytes capacity",
        "'{0}' must target a FixedBytes.BytesN preset. Use 1, 2, a multiple of 4 up to 64, " +
        "a multiple of 16 up to 256, a multiple of 64 up to 1024, 2048 or 4096",
        "FixedBytes", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor ExtraStorage = new(
        "FB005", "Partial slot adds instance storage",
        "Bytes{0} already has its full buffer. Use a marker interface, method, or computed property instead of '{1}'",
        "FixedBytes", DiagnosticSeverity.Error, true);

    private sealed class Calls : ISyntaxReceiver
    {
        internal readonly List<InvocationExpressionSyntax> Sites = new();
        internal readonly SortedSet<int> Sizes = new();
        internal readonly List<ExpressionSyntax> SlotReceivers = new();
        internal bool UsesFixedBytes;
        internal bool UsesByteAccess;

        public void OnVisitSyntaxNode(SyntaxNode node)
        {
            switch (node)
            {
                case InvocationExpressionSyntax call when call.ArgumentList.Arguments.Count == 0 &&
                    call.Expression is MemberAccessExpressionSyntax access &&
                    (access.Name is IdentifierNameSyntax name && Capacities.IsEraseName(name.Identifier.ValueText) ||
                     access.Name is GenericNameSyntax { Arity: 1 } generic && generic.Identifier.ValueText == "Erase"):
                    Sites.Add(call);
                    break;
                case InvocationExpressionSyntax invocation when invocation.Expression is MemberAccessExpressionSyntax member &&
                    member.Name.Identifier.ValueText is "AsRef" or "AsPrefix" or "AsPrefixRef" or "TryAsPrefix" or
                        "Read" or "TryRead" or "Write" or "TryWrite" or "WriteTo" or "TryWriteTo" or
                        "ReadFrom" or "TryReadFrom" or "CopyTo" or "TryCopyTo":
                    SlotReceivers.Add(member.Expression);
                    break;
                case IdentifierNameSyntax id:
                    if (id.Identifier.ValueText == "FixedBytes") UsesFixedBytes = true;
                    else if (id.Identifier.ValueText == "ByteAccess") UsesByteAccess = true;
                    else AddSize(id.Identifier.ValueText);
                    break;
                case StructDeclarationSyntax declaration when declaration.Modifiers.Any(SyntaxKind.PartialKeyword):
                    AddSize(declaration.Identifier.ValueText);
                    break;
            }
        }

        private void AddSize(string name)
        {
            if (Capacities.TryParse(name, "Bytes", out int n)) Sizes.Add(n);
        }
    }

    public void Initialize(GeneratorInitializationContext context) =>
        context.RegisterForSyntaxNotifications(() => new Calls());

    public void Execute(GeneratorExecutionContext context)
    {
        if (context.SyntaxReceiver is not Calls { UsesFixedBytes: true } calls) return;

        // The size includes private fields from referenced assemblies.
        var original = context.Compilation.WithOptions(
            context.Compilation.Options.WithMetadataImportOptions(MetadataImportOptions.All));
        var target = new TargetLayout(context);
        var types = new SortedDictionary<string, StorageRequests>(StringComparer.Ordinal);
        var sizes = calls.Sizes;
        var pending = calls.Sites;
        // A consumer may only access a slot returned by a referenced assembly via
        // 'var', with no BytesN identifier or Erase call anywhere in its source.
        foreach (var group in calls.SlotReceivers.GroupBy(node => node.SyntaxTree))
        {
            var model = original.GetSemanticModel(group.Key);
            foreach (var node in group)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (TryGetSlotSize(model.GetTypeInfo(node).Type, out int n)) sizes.Add(n);
            }
        }

        // A source struct may itself contain a BytesN field. Resolve requested slots
        // before asking Roslyn whether that struct satisfies the unmanaged constraint.
        Compilation WithStorage()
        {
            var source = SourceEmitter.Emit(types, sizes, ImportedSizes(original, sizes));
            return original.AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, (CSharpParseOptions)context.ParseOptions));
        }
        var compilation = (sizes.Count > 0 || calls.UsesByteAccess) && pending.Count > 0 ? WithStorage() : original;

        // A chained call can depend on the return type of an earlier generated method.
        // Rebind only unresolved receivers after making newly discovered overloads visible.
        while (pending.Count != 0)
        {
            var layout = new LayoutReader(compilation, target);
            bool changed = false;
            var unresolved = new List<InvocationExpressionSyntax>();
            foreach (var group in pending.GroupBy(call => call.SyntaxTree))
            {
                var model = compilation.GetSemanticModel(group.Key);
                foreach (var call in group)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var access = (MemberAccessExpressionSyntax)call.Expression;
                    var type = model.GetTypeInfo(access.Expression).Type;
                    if (type == null || type.TypeKind == TypeKind.Error)
                    {
                        unresolved.Add(call);
                        continue;
                    }
                    // Skip unrelated methods. A provisional overload from a previous pass
                    // still needs validation at each newly bound call site.
                    if (model.GetSymbolInfo(call).Symbol is IMethodSymbol bound)
                    {
                        var method = bound.ReducedFrom ?? bound;
                        if (method.ContainingType?.Name != "EraseExtensions" ||
                            !method.DeclaringSyntaxReferences.Any(r => !original.ContainsSyntaxTree(r.SyntaxTree)))
                            continue;
                    }
                    if (!TryGetCapacity(model, access.Name, out int capacity))
                    {
                        context.ReportDiagnostic(Diagnostic.Create(InvalidSlot, access.Name.GetLocation(), access.Name));
                        continue;
                    }
                    var name = Display(type);
                    try
                    {
                        if (!types.TryGetValue(name, out var requests))
                        {
                            if (type is not INamedTypeSymbol named || !named.IsUnmanagedType || named.IsRefLikeType ||
                                named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T ||
                                IsOpen(named) || !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
                                throw new NotSupportedException("use an accessible, closed unmanaged value type");
                            int size = layout.Measure(type).Size;
                            if (size <= 0 || size > Capacities.MaxSize)
                                throw new NotSupportedException("size outside the CLR value type limit");
                            requests = new StorageRequests(size, type.TypeKind == TypeKind.Enum);
                            types.Add(name, requests);
                        }
                        if (capacity != 0 && capacity < requests.Size)
                            context.ReportDiagnostic(Diagnostic.Create(TooSmall, access.Name.GetLocation(),
                                name, requests.Size, capacity));
                        changed |= requests.Request(capacity, access.Name is GenericNameSyntax);
                        sizes.Add(capacity == 0 ? requests.Size : capacity);
                    }
                    catch (Exception e) when (e is NotSupportedException || e is OverflowException)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(CannotErase, call.GetLocation(), name, e.Message));
                    }
                }
            }

            if (unresolved.Count == 0 || !changed) break;
            compilation = WithStorage();
            pending = unresolved;
        }

        bool needsStorage = sizes.Count != 0 || calls.UsesByteAccess;
        if (needsStorage && original.Options is CSharpCompilationOptions { AllowUnsafe: false })
        {
            context.ReportDiagnostic(Diagnostic.Create(UnsafeRequired, Location.None));
            return;
        }
        // Partial declarations can add behavior, but an extra instance field would
        // break the slot's declared byte count (including auto-property backing fields).
        foreach (int n in sizes)
        {
            var declared = original.Assembly.GetTypeByMetadataName("FixedBytes.Bytes" + n);
            if (declared == null) continue;
            foreach (var field in declared.GetMembers().OfType<IFieldSymbol>())
            {
                if (field.IsStatic) continue;
                var member = field.AssociatedSymbol ?? field;
                context.ReportDiagnostic(Diagnostic.Create(ExtraStorage, member.Locations.FirstOrDefault(),
                    n, member.Name));
            }
        }

        string output = needsStorage ? SourceEmitter.Emit(types, sizes, ImportedSizes(original, sizes)) :
            "namespace FixedBytes { }";
        context.AddSource("FixedBytes.g.cs", SourceText.From(output, Encoding.UTF8));
    }

    private static bool TryGetSlotSize(ITypeSymbol? type, out int size)
    {
        size = 0;
        return type is INamedTypeSymbol { TypeKind: TypeKind.Struct, Arity: 0, ContainingType: null } slot &&
               slot.ContainingNamespace.ToDisplayString() == "FixedBytes" &&
               Capacities.TryParse(slot.Name, "Bytes", out size);
    }

    private static bool TryGetCapacity(SemanticModel model, SimpleNameSyntax method, out int capacity)
    {
        capacity = 0;
        if (method is GenericNameSyntax generic)
        {
            var argument = generic.TypeArgumentList.Arguments[0];
            if (!TryGetSlotSize(model.GetTypeInfo(argument).Type, out capacity)) return false;
        }
        else
        {
            if (method.Identifier.ValueText == "Erase") return true;
            if (!Capacities.TryParse(method.Identifier.ValueText, "Erase", out capacity)) return false;
        }
        return Capacities.IsPreset(capacity);
    }

    // Opt in to a common public storage type with "public partial struct Bytes8 { }"
    // in a shared assembly. Otherwise types are internal to avoid assembly collisions.
    private static HashSet<int> ImportedSizes(Compilation compilation, SortedSet<int> sizes)
    {
        var imported = new HashSet<int>();
        foreach (int n in sizes)
        {
            var type = compilation.GetTypeByMetadataName("FixedBytes.Bytes" + n);
            if (type != null && type.DeclaredAccessibility == Accessibility.Public &&
                !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) &&
                type.GetMembers("Size").OfType<IFieldSymbol>().Any(f => f.ConstantValue is int size && size == n))
                imported.Add(n);
        }
        return imported;
    }

    private static string Display(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol named)
            type = named.NativeIntegerUnderlyingType ?? named.TupleUnderlyingType ?? named;
        // Native integer aliases and tuple labels do not make distinct overloads.
        // Normalize them inside constructed generic arguments as well.
        var text = new StringBuilder();
        foreach (var part in type.ToDisplayParts(SymbolDisplayFormat.FullyQualifiedFormat))
        {
            if (part.Kind == SymbolDisplayPartKind.FieldName)
            {
                if (text.Length > 0 && text[text.Length - 1] == ' ') text.Length--;
                continue;
            }
            string token = part.ToString();
            if (part.Symbol is ITypeSymbol { IsNativeIntegerType: true } ||
                part.Kind == SymbolDisplayPartKind.Keyword)
            {
                if (token == "nint") token = "global::System.IntPtr";
                if (token == "nuint") token = "global::System.UIntPtr";
            }
            text.Append(token);
        }
        return text.ToString();
    }

    private static bool IsOpen(ITypeSymbol type) =>
        type is ITypeParameterSymbol || type is INamedTypeSymbol named &&
        (named.TypeArguments.Any(IsOpen) || named.ContainingType != null && IsOpen(named.ContainingType));
}
