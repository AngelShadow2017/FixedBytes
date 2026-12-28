using System;
using System.Collections.Generic;
using System.Globalization;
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
    private const int MaxSize = 0xFFFFF;
    private static readonly DiagnosticDescriptor CannotErase = new(
        "FB001", "Cannot infer fixed storage", "Cannot generate Erase() for '{0}': {1}",
        "FixedBytes", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnsafeRequired = new(
        "FB002", "Fixed buffers require unsafe code",
        "Enable Allow unsafe Code for this assembly (AllowUnsafeBlocks in .NET) to use FixedBytes",
        "FixedBytes", DiagnosticSeverity.Error, true);

    private sealed class Calls : ISyntaxReceiver
    {
        internal readonly List<InvocationExpressionSyntax> Sites = new();
        internal readonly SortedSet<int> Sizes = new();
        internal bool UsesFixedBytes;

        public void OnVisitSyntaxNode(SyntaxNode node)
        {
            switch (node)
            {
                case InvocationExpressionSyntax call when call.ArgumentList.Arguments.Count == 0 &&
                    call.Expression is MemberAccessExpressionSyntax access &&
                    access.Name is IdentifierNameSyntax name && name.Identifier.ValueText == "Erase":
                    Sites.Add(call);
                    break;
                case IdentifierNameSyntax id:
                    if (id.Identifier.ValueText == "FixedBytes") UsesFixedBytes = true;
                    else AddSize(id.Identifier.ValueText);
                    break;
                case StructDeclarationSyntax declaration when declaration.Modifiers.Any(SyntaxKind.PartialKeyword):
                    AddSize(declaration.Identifier.ValueText);
                    break;
            }
        }

        private void AddSize(string name)
        {
            if (name.Length > 5 && name.Length <= 12 && name[5] != '0' &&
                name.StartsWith("Bytes", StringComparison.Ordinal) &&
                int.TryParse(name.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out int n) &&
                n > 0 && n <= MaxSize) Sizes.Add(n);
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
        var types = new SortedDictionary<string, (int Size, bool IsEnum)>(StringComparer.Ordinal);
        var sizes = calls.Sizes;
        var pending = calls.Sites;
        // A source struct may itself contain a BytesN field. Resolve requested slots
        // before asking Roslyn whether that struct satisfies the unmanaged constraint.
        Compilation WithStorage()
        {
            var source = SourceEmitter.Emit(types, sizes, ImportedSizes(original, sizes));
            return original.AddSyntaxTrees(CSharpSyntaxTree.ParseText(source, (CSharpParseOptions)context.ParseOptions));
        }
        var compilation = sizes.Count > 0 && pending.Count > 0 ? WithStorage() : original;

        // A chained call can depend on the return type of an earlier generated method.
        // Rebind only unresolved receivers after making newly discovered overloads visible.
        while (pending.Count != 0)
        {
            var layout = new LayoutReader(compilation, target);
            int known = types.Count;
            var unresolved = new List<InvocationExpressionSyntax>();
            foreach (var group in pending.GroupBy(call => call.SyntaxTree))
            {
                var model = compilation.GetSemanticModel(group.Key);
                foreach (var call in group)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var receiver = ((MemberAccessExpressionSyntax)call.Expression).Expression;
                    var type = model.GetTypeInfo(receiver).Type;
                    if (type == null || type.TypeKind == TypeKind.Error)
                    {
                        unresolved.Add(call);
                        continue;
                    }
                    if (model.GetSymbolInfo(call).Symbol != null) continue;
                    var name = Display(type);
                    if (types.ContainsKey(name)) continue;
                    try
                    {
                        if (type is not INamedTypeSymbol named || !named.IsUnmanagedType || named.IsRefLikeType ||
                            named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T ||
                            IsOpen(named) || !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
                            throw new NotSupportedException("use an accessible, closed unmanaged value type");
                        int size = layout.Measure(type).Size;
                        if (size <= 0 || size > MaxSize)
                            throw new NotSupportedException("size outside the CLR value type limit");
                        types.Add(name, (size, type.TypeKind == TypeKind.Enum));
                        sizes.Add(size);
                    }
                    catch (Exception e) when (e is NotSupportedException || e is OverflowException)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(CannotErase, call.GetLocation(), name, e.Message));
                    }
                }
            }

            if (unresolved.Count == 0 || types.Count == known) break;
            compilation = WithStorage();
            pending = unresolved;
        }

        if (sizes.Count != 0 && original.Options is CSharpCompilationOptions { AllowUnsafe: false })
        {
            context.ReportDiagnostic(Diagnostic.Create(UnsafeRequired, Location.None));
            return;
        }
        string output = sizes.Count == 0 ? "namespace FixedBytes { }" :
            SourceEmitter.Emit(types, sizes, ImportedSizes(original, sizes));
        context.AddSource("FixedBytes.g.cs", SourceText.From(output, Encoding.UTF8));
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
