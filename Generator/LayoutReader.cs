using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace FixedBytes.Generator;

internal readonly struct Metrics
{
    public readonly int Size;
    public readonly int Alignment;
    public Metrics(int size, int alignment) => (Size, Alignment) = (size, alignment);
}

// Managed layout only. In particular, bool and char are not their P/Invoke representations.
internal sealed class LayoutReader
{
    private readonly Compilation compilation;
    private readonly TargetLayout target;
    private readonly MetadataLayouts metadata;
    private readonly Dictionary<ITypeSymbol, Metrics> cache = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ITypeSymbol> active = new(SymbolEqualityComparer.Default);

    internal LayoutReader(Compilation compilation, TargetLayout target)
    {
        this.compilation = compilation;
        this.target = target;
        metadata = new MetadataLayouts(compilation);
    }

    internal Metrics Measure(ITypeSymbol type)
    {
        if (cache.TryGetValue(type, out var result)) return result;
        if (active.Count >= 128 || !active.Add(type))
            throw new NotSupportedException("recursive or excessively nested field layout");
        try
        {
            result = MeasureCore(type);
            cache.Add(type, result);
            return result;
        }
        finally { active.Remove(type); }
    }

    private Metrics MeasureCore(ITypeSymbol type)
    {
        if (type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer)
            return new Metrics(target.PointerSize, target.PointerSize);
        if (type is not INamedTypeSymbol named || !named.IsValueType || named.IsRefLikeType)
            throw new NotSupportedException($"cannot determine the size of {type}");
        if (named.EnumUnderlyingType != null) return Measure(named.EnumUnderlyingType);
        switch (named.SpecialType)
        {
            case SpecialType.System_Boolean:
            case SpecialType.System_SByte:
            case SpecialType.System_Byte: return new Metrics(1, 1);
            case SpecialType.System_Char:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16: return new Metrics(2, 2);
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Single: return new Metrics(4, 4);
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Double:
            case SpecialType.System_DateTime: return new Metrics(8, target.LongAlignment);
            case SpecialType.System_Decimal: return new Metrics(16, target.LongAlignment);
            case SpecialType.System_IntPtr:
            case SpecialType.System_UIntPtr: return new Metrics(target.PointerSize, target.PointerSize);
        }

        bool source = SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, compilation.Assembly) ||
                      compilation.GetMetadataReference(named.ContainingAssembly) is CompilationReference;
        if (!source && FrameworkType(named) is Metrics standard) return standard;

        if (named.IsTupleType && named.TupleUnderlyingType != null) named = named.TupleUnderlyingType;
        var spec = source ? LayoutSpec.FromSource(named) : metadata.Read(named.OriginalDefinition);
        // Reference assemblies can omit the runtime AutoLayout flag on ValueTuple.
        if (!source && named.Name == "ValueTuple" && named.Arity >= 2 &&
            named.ContainingNamespace.ToDisplayString() == "System")
        {
            if (!target.Mono) return ScalarTuple(named);
        }
        else if (spec.Automatic)
            throw new NotSupportedException($"{named} uses platform-specific LayoutKind.Auto");
        return MeasureFields(named, spec);
    }

    // Framework reference assemblies can replace private implementation fields with
    // a single dummy int. Use defined representations, never the dummy field's size.
    private Metrics? FrameworkType(INamedTypeSymbol named)
    {
        string ns = named.ContainingNamespace.ToDisplayString();
        if (ns == "System")
        {
            switch (named.MetadataName)
            {
                case "Guid": return new Metrics(16, 4);
                case "DateTimeOffset": return new Metrics(RoundUp(10, target.LongAlignment), target.LongAlignment);
                case "TimeSpan":
                case "TimeOnly": return new Metrics(8, target.LongAlignment);
                case "Int128":
                case "UInt128": return new Metrics(16, target.PointerSize * 2);
                case "Range": return new Metrics(8, 4);
                case "Index":
                case "DateOnly": return new Metrics(4, 4);
                case "Half": return new Metrics(2, 2);
            }
        }
        if (ns == "System.Text" && named.Name == "Rune") return new Metrics(4, 4);
        if (ns == "System.Runtime.InteropServices" && named.Name == "GCHandle")
            return new Metrics(target.PointerSize, target.PointerSize);
        if (ns == "System.Drawing")
        {
            switch (named.Name)
            {
                case "Size": case "SizeF":
                case "Point": case "PointF": return new Metrics(8, 4);
                case "Rectangle": case "RectangleF": return new Metrics(16, 4);
            }
        }
        if (ns == "System.Runtime.Intrinsics")
        {
            int width = named.MetadataName switch
            {
                "Vector64`1" => 8, "Vector128`1" => 16,
                "Vector256`1" => 32, "Vector512`1" => 64,
                _ => 0
            };
            if (width > 0) return new Metrics(width, Math.Min(width, target.VectorAlignmentLimit));
        }
        if (ns == "System.Numerics")
        {
            switch (named.MetadataName)
            {
                case "Complex": return new Metrics(16, target.LongAlignment);
                case "Vector2": return new Metrics(8, 4);
                case "Vector3": return new Metrics(12, 4);
                case "Vector4":
                case "Quaternion":
                case "Plane": return new Metrics(16, 4);
                case "Matrix3x2": return new Metrics(24, 4);
                case "Matrix4x4": return new Metrics(64, 4);
                case "Vector`1": throw new NotSupportedException("Vector<T> depends on runtime SIMD support");
            }
        }

        return null;
    }

    // For scalar auto-layout tuples CoreCLR groups primitives by width, then
    // rounds up to a power-of-two alignment (up to the native word or widest field).
    private Metrics ScalarTuple(INamedTypeSymbol type)
    {
        int size = 0;
        int limit = target.PointerSize;
        foreach (var item in type.TypeArguments)
        {
            var part = Measure(item);
            if (item.TypeKind != TypeKind.Enum && item.SpecialType is not
                (SpecialType.System_Boolean or SpecialType.System_Char or
                 SpecialType.System_Byte or SpecialType.System_SByte or
                 SpecialType.System_Int16 or SpecialType.System_UInt16 or
                 SpecialType.System_Int32 or SpecialType.System_UInt32 or
                 SpecialType.System_Int64 or SpecialType.System_UInt64 or
                 SpecialType.System_Single or SpecialType.System_Double or
                 SpecialType.System_IntPtr or SpecialType.System_UIntPtr))
                throw new NotSupportedException($"automatic tuple layout with non-scalar {item}");
            size += part.Size;
            limit = Math.Max(limit, part.Alignment);
        }
        int alignment = 1;
        while (alignment < size && alignment < limit) alignment *= 2;
        return new Metrics(RoundUp(Math.Max(size, 1), alignment), alignment);
    }

    private Metrics MeasureFields(INamedTypeSymbol type, LayoutSpec spec)
    {
        checked
        {
            int alignment = 1;
            int end = 0;
            // CLR intrinsics may require more than 8 bytes of alignment when Pack is implicit.
            int pack = spec.Pack == 0 ? 128 : spec.Pack;
            foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
            {
                if (field.IsStatic || field.IsConst) continue;
                if (field.Name == "_dummyPrimitive" && field.Locations.Any(l => l.IsInMetadata))
                {
                    // KeyValuePair's two real generic fields are also present in the contract.
                    if (type.MetadataName == "KeyValuePair`2" &&
                        type.ContainingNamespace.ToDisplayString() == "System.Collections.Generic") continue;
                    throw new NotSupportedException($"reference assembly hides the layout of {type}");
                }
                var part = field.IsFixedSizeBuffer ? MeasureBuffer(field) : Measure(field.Type);
                int fieldAlignment = Math.Min(pack, part.Alignment);
                alignment = Math.Max(alignment, fieldAlignment);
                int offset = spec.Explicit ? spec.OffsetOf(field) : RoundUp(end, fieldAlignment);
                end = Math.Max(end, offset + part.Size);
            }

            int size = Math.Max(1, Math.Max(spec.Size, end));
            if (spec.Size == 0 || (target.Mono && !spec.Explicit)) size = RoundUp(size, alignment);
            foreach (var attr in type.GetAttributes())
                if (attr.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute" &&
                    attr.ConstructorArguments.Length == 1 && attr.ConstructorArguments[0].Value is int length)
                    size *= length;
            return new Metrics(size, alignment);
        }
    }

    private Metrics MeasureBuffer(IFieldSymbol field)
    {
        // Roslyn 3.8 exposes IsFixedSizeBuffer but not IFieldSymbol.FixedSize.
        var element = Measure(((IPointerTypeSymbol)field.Type).PointedAtType);
        foreach (var syntax in field.DeclaringSyntaxReferences)
        {
            if (syntax.GetSyntax() is VariableDeclaratorSyntax { ArgumentList: { } list } &&
                list.Arguments.Count == 1)
            {
                int n = BufferLength(field, list.Arguments[0].Expression);
                if (n > 0) return new Metrics(checked(n * element.Size), element.Alignment);
            }
        }
        foreach (var attr in field.GetAttributes())
            if (attr.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.FixedBufferAttribute" &&
                attr.ConstructorArguments.Length == 2 && attr.ConstructorArguments[1].Value is int count)
                return new Metrics(checked(count * element.Size), element.Alignment);
        throw new NotSupportedException($"unknown fixed buffer length on {field}");
    }

    private int BufferLength(IFieldSymbol symbol, ExpressionSyntax expression)
    {
        if (expression is LiteralExpressionSyntax { Token.Value: int literal }) return literal;

        // Fixed buffer dimensions aren't bound by GetConstantValue in Roslyn 3.8.
        // Bind the same expression as a const in a temporary tree, in its original scope.
        var original = expression.SyntaxTree;
        var owner = compilation;
        if (!owner.ContainsSyntaxTree(original) &&
            owner.GetMetadataReference(symbol.ContainingAssembly) is CompilationReference reference)
            owner = reference.Compilation;
        if (!owner.ContainsSyntaxTree(original)) return 0;
        var field = expression.FirstAncestorOrSelf<FieldDeclarationSyntax>()!;
        var mark = new SyntaxAnnotation();
        var probe = SyntaxFactory.FieldDeclaration(
            SyntaxFactory.VariableDeclaration(SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.IntKeyword)))
                .AddVariables(SyntaxFactory.VariableDeclarator("__FixedBytesLength")
                    .WithInitializer(SyntaxFactory.EqualsValueClause(expression.WithAdditionalAnnotations(mark)))))
            .AddModifiers(SyntaxFactory.Token(SyntaxKind.ConstKeyword));
        var root = original.GetRoot().ReplaceNode(field, probe);
        var tree = original.WithRootAndOptions(root, original.Options);
        var model = owner.ReplaceSyntaxTree(original, tree).GetSemanticModel(tree);
        var value = model.GetConstantValue(tree.GetRoot().GetAnnotatedNodes(mark).Single());
        return value.HasValue && value.Value is int n ? n : 0;
    }

    private static int RoundUp(int size, int alignment) => checked(size + alignment - 1) & -alignment;
}
