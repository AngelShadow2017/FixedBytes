using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace FixedBytes.Generator;

// IntPtr.Size inside the generator describes the compiler process, not the target.
internal readonly struct TargetLayout
{
    internal readonly int PointerSize;
    internal readonly int LongAlignment;
    internal readonly bool Mono;
    internal readonly int VectorAlignmentLimit;

    internal TargetLayout(GeneratorExecutionContext context)
    {
        var platform = context.Compilation.Options.Platform;
        var flags = new HashSet<string>(((CSharpParseOptions)context.ParseOptions).PreprocessorSymbolNames);
        bool editor = flags.Contains("UNITY_EDITOR");
        bool web = flags.Contains("UNITY_WEBGL");
        bool android = flags.Contains("UNITY_ANDROID");
        bool arm = platform == Platform.Arm;
        bool x86 = platform == Platform.X86;
        bool arm32Abi = arm || (!x86 && (web || android));

        // In Unity, a single set of player defines can also reach the 64-bit editor.
        // UNITY_64 alone is not reliable for deciding whether a build is 32-bit.
        bool narrow = !editor && !flags.Contains("FIXEDBYTES_64") &&
                      (flags.Contains("FIXEDBYTES_32") || x86 || arm || web);
        PointerSize = narrow ? 4 : 8;
        LongAlignment = narrow && !arm32Abi ? 4 : 8;
        if (!editor && flags.Contains("FIXEDBYTES_ALIGN4")) LongAlignment = 4;
        if (!editor && flags.Contains("FIXEDBYTES_ALIGN8")) LongAlignment = 8;
        // Direct csc users can also target the Mono implementation of mscorlib.
        // A portable reference assembly may hide this internal type.
        var core = context.Compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
        Mono = editor || flags.Contains("ENABLE_MONO") || flags.Contains("FIXEDBYTES_MONO") ||
               core?.GetTypeByMetadataName("Mono.Runtime") != null;
        VectorAlignmentLimit = narrow && arm32Abi ? 8 : platform == Platform.Arm64 ? 16 : 64;
    }
}
