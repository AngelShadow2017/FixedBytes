using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;

namespace FixedBytes.Generator;

internal sealed class LayoutSpec
{
    internal bool Automatic;
    internal bool Explicit;
    internal int Pack;
    internal int Size;
    internal readonly Dictionary<string, int> Offsets = new(StringComparer.Ordinal);

    internal int OffsetOf(IFieldSymbol field)
    {
        if (Offsets.TryGetValue(field.MetadataName, out int offset)) return offset;
        foreach (var attr in field.GetAttributes())
            if (attr.AttributeClass?.ToDisplayString() == "System.Runtime.InteropServices.FieldOffsetAttribute" &&
                attr.ConstructorArguments.Length == 1 && attr.ConstructorArguments[0].Value is int value)
                return value;
        throw new NotSupportedException($"field offset unavailable for {field}");
    }

    internal static LayoutSpec FromSource(INamedTypeSymbol type)
    {
        var spec = new LayoutSpec();
        foreach (var attr in type.GetAttributes())
        {
            if (attr.AttributeClass?.ToDisplayString() != "System.Runtime.InteropServices.StructLayoutAttribute")
                continue;
            if (attr.ConstructorArguments.Length == 1)
            {
                var kind = (LayoutKind)Convert.ToInt32(attr.ConstructorArguments[0].Value);
                spec.Automatic = kind == LayoutKind.Auto;
                spec.Explicit = kind == LayoutKind.Explicit;
            }
            foreach (var pair in attr.NamedArguments)
            {
                if (pair.Key == "Pack") spec.Pack = Convert.ToInt32(pair.Value.Value);
                if (pair.Key == "Size") spec.Size = Convert.ToInt32(pair.Value.Value);
            }
        }
        return spec;
    }
}

// StructLayout and FieldOffset are pseudo-attributes. Roslyn doesn't expose them via
// GetAttributes() on a DLL, so read their metadata tables without loading the assembly.
internal sealed class MetadataLayouts
{
    private readonly Compilation compilation;
    private readonly Dictionary<ISymbol, ModuleIndex> indices = new(SymbolEqualityComparer.Default);

    internal MetadataLayouts(Compilation compilation) => this.compilation = compilation;

    internal LayoutSpec Read(INamedTypeSymbol type)
    {
        var module = type.ContainingModule;
        if (!indices.TryGetValue(module, out var index))
        {
            var reference = compilation.GetMetadataReference(module.ContainingAssembly);
            if (reference is CompilationReference) return LayoutSpec.FromSource(type);
            if (reference is not PortableExecutableReference pe || pe.GetMetadata() is not AssemblyMetadata asm)
                throw new NotSupportedException($"no assembly metadata for {type}");
            var data = asm.GetModules().FirstOrDefault(m => m.Name == module.Name);
            if (data == null) throw new NotSupportedException($"missing module for {type}");
            index = new ModuleIndex(data.GetMetadataReader());
            indices.Add(module, index);
        }
        return index.Read(type);
    }

    private sealed class ModuleIndex
    {
        private readonly MetadataReader reader;
        private readonly Dictionary<string, TypeDefinitionHandle> roots = new(StringComparer.Ordinal);

        internal ModuleIndex(MetadataReader reader)
        {
            this.reader = reader;
            foreach (var handle in reader.TypeDefinitions)
            {
                var def = reader.GetTypeDefinition(handle);
                if (!def.GetDeclaringType().IsNil) continue;
                roots[reader.GetString(def.Namespace) + "." + reader.GetString(def.Name)] = handle;
            }
        }

        private TypeDefinitionHandle Find(INamedTypeSymbol type)
        {
            if (type.ContainingType != null)
            {
                var outer = reader.GetTypeDefinition(Find(type.ContainingType));
                foreach (var child in outer.GetNestedTypes())
                    if (reader.StringComparer.Equals(reader.GetTypeDefinition(child).Name, type.MetadataName))
                        return child;
            }
            else
            {
                var ns = type.ContainingNamespace;
                string prefix = ns.IsGlobalNamespace ? "" : ns.ToDisplayString();
                if (roots.TryGetValue(prefix + "." + type.MetadataName, out var handle)) return handle;
            }
            throw new NotSupportedException($"missing layout metadata for {type}");
        }

        internal LayoutSpec Read(INamedTypeSymbol type)
        {
            var def = reader.GetTypeDefinition(Find(type));
            var layout = def.GetLayout();
            var kind = def.Attributes & TypeAttributes.LayoutMask;
            var spec = new LayoutSpec
            {
                Automatic = kind == TypeAttributes.AutoLayout,
                Explicit = kind == TypeAttributes.ExplicitLayout,
                Pack = layout.PackingSize,
                Size = layout.Size
            };
            if (spec.Explicit)
            {
                foreach (var handle in def.GetFields())
                {
                    var field = reader.GetFieldDefinition(handle);
                    if (field.GetOffset() >= 0) spec.Offsets[reader.GetString(field.Name)] = field.GetOffset();
                }
            }
            return spec;
        }
    }
}
