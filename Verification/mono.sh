#!/usr/bin/env bash
# Run from a Linux host with the .NET SDK, Mono, bash and Python 3.
set -euo pipefail
cd "$(dirname "$0")/.."
platform=${1:-anycpu}
compiler=${CSC_DLL:-$(dotnet --list-sdks | tail -n 1 | awk '{gsub(/\[|\]/, "", $2); print $2 "/" $1 "/Roslyn/bincore/csc.dll"}')}
core=${MONO_MSCORLIB:-/usr/lib/mono/4.5/mscorlib.dll}
runner=${MONO_BIN:-mono}
out="Verification/obj/mono-$platform"
mkdir -p "$out"
if [[ ${SKIP_BUILD:-0} != 1 ]]; then
    dotnet build Generator -c Release
fi
analyzer=${ANALYZER:-Generator/bin/Release/netstandard2.0/FixedBytes.Generator.dll}
function compile_cs() {
    dotnet --roll-forward Major "$compiler" -nologo -noconfig -nostdlib -langversion:9 \
        -r:"$core" -unsafe -optimize+ -warnaserror+ -platform:"$platform" \
        -define:"${DEFINES:-FIXEDBYTES_MONO}" -analyzer:"$analyzer" "$@"
}
compile_cs -target:library -out:"$out/Referenced.dll" Tests/Referenced/*.cs
compile_cs -r:"$out/Referenced.dll" -out:"$out/Program.exe" Tests/Program.cs
"$runner" "$out/Program.exe"
compile_cs -r:"$out/Referenced.dll" -out:"$out/SharedRead.exe" Verification/SharedRead.cs
"$runner" "$out/SharedRead.exe"
echo "PASS reading a slot imported through var"
python3 Verification/layout_cases.py > "$out/Layouts.cs"
compile_cs -out:"$out/Layouts.exe" "$out/Layouts.cs"
"$runner" "$out/Layouts.exe"

# Keep negative test inputs out of the positive compilation.
function expect_error() {
    local expected="$1" code="$2"
    printf 'using FixedBytes;\n%s\n' "$code" > "$out/Invalid.cs"
    if compile_cs -target:library -out:"$out/Invalid.dll" "$out/Invalid.cs" > "$out/diagnostics.log" 2>&1 ||
       ! grep -q "error $expected:" "$out/diagnostics.log"; then
        cat "$out/diagnostics.log"
        echo "Expected $expected on $code"
        exit 1
    fi
}
expect_error CS0029 'class T { Bytes8 Wrong() => 1.Erase(); }'
expect_error CS8377 'class T { string Wrong() => 1.Erase().As<string>(); }'
expect_error CS1510 'class T { void Wrong() { 1.Erase().AsRef<int>() = 3; } }'
expect_error FB001 'struct S { public string Text; } class T { void Wrong(S s) { s.Erase(); } }'
expect_error FB001 'class Test { void Wrong<T>(T t) where T : unmanaged { t.Erase(); } }'
expect_error FB001 '[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)] struct S { public int X; } class T { void Wrong(S s) { s.Erase(); } }'
expect_error FB003 'class Test { void Wrong(long v) { v.Erase<Bytes4>(); } }'
expect_error FB003 'class Test { void Wrong(long v) { v.Erase4(); } }'
expect_error FB003 'class Test { void Wrong(long v) { v.Erase<Bytes64>(); v.Erase().Erase<Bytes4>(); } }'
expect_error FB003 'class Test { void Wrong(long v) { v.Erase64().Erase32(); } }'
expect_error FB004 'class Test { void Wrong(byte v) { v.Erase<Bytes13>(); } }'
expect_error FB004 'class Test { void Wrong(byte v) { v.Erase13(); } }'
expect_error FB004 'class Test { void Wrong(byte v) { v.Erase<ulong>(); } }'
expect_error FB004 'class Test { void Wrong(byte v) { v.Erase0(); } }'
expect_error FB005 'namespace FixedBytes { partial struct Bytes64 { public int Extra { get; set; } } }'
expect_error CS1501 'class Test { void Wrong(long v) { v.Erase(); v.Erase(64); } }'
expect_error CS1510 'class T { void Wrong() { 1.Erase64().AsPrefixRef<int>() = 3; } }'
expect_error CS8168 'class T { ref int Wrong() { var slot = 1.Erase64(); return ref slot.AsPrefixRef<int>(); } }'
echo 'PASS compile-time rejection cases'
