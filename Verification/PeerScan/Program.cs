using System;
using System.IO;
using System.Linq;
using FixedBytes.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal sealed class PeerScan : ISourceGenerator
{
    public bool FoundMarker { get; private set; }
    public bool SawGeneratedStorage { get; private set; }

    public void Initialize(GeneratorInitializationContext context) { }

    public void Execute(GeneratorExecutionContext context)
    {
        var slot = context.Compilation.GetTypeByMetadataName("FixedBytes.Bytes64");
        FoundMarker = slot?.AllInterfaces.Any(i => i.Name == "IScanSlot") == true;
        SawGeneratedStorage = slot?.GetMembers("Size").Length > 0 ||
                              context.Compilation.GetTypeByMetadataName("FixedBytes.Bytes8") != null;
    }
}

internal static class Program
{
    private static SyntaxTree Load(string name)
    {
        using var data = typeof(Program).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(data);
        return CSharpSyntaxTree.ParseText(reader.ReadToEnd(), path: name);
    }

    public static void Main()
    {
        var input = CSharpCompilation.Create("ScanInput",
            new[] { Load("QuickStart.cs"), Load("SlotMarkers.cs") },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        foreach (bool first in new[] { true, false })
        {
            var peer = new PeerScan();
            var generator = new EraseGenerator();
            var driver = first ? CSharpGeneratorDriver.Create(peer, generator)
                               : CSharpGeneratorDriver.Create(generator, peer);
            driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
            foreach (var d in diagnostics.Concat(output.GetDiagnostics()))
                if (d.Severity == DiagnosticSeverity.Error) throw new Exception(d.ToString());
            var slot = output.GetTypeByMetadataName("FixedBytes.Bytes64")!;
            if (!peer.FoundMarker || peer.SawGeneratedStorage ||
                !slot.AllInterfaces.Any(i => i.Name == "IScanSlot") ||
                !slot.GetMembers("Size").OfType<IFieldSymbol>().Any(f => f.ConstantValue is 64) ||
                !slot.IsUnmanagedType)
                throw new Exception("Unexpected partial declaration visibility");
        }
        Console.WriteLine("PASS peer scanner sees the handwritten marker in both generator orders");
    }
}
