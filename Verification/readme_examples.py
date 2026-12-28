"""Compile the actual documentation examples together with the quick-start sample."""
from pathlib import Path
import re

readme = Path(__file__).resolve().parents[1] / "README.md"
for block in re.findall(r"^```csharp\n(.*?)^```", readme.read_text(encoding="utf-8"), re.M | re.S):
    print(block)

print("""
internal static class ExampleRunner
{
    static int Main()
    {
        var p = Example.Run();
        if (p.X != 4 || p.Y != 2) return 1;
        if (!OffsetExample.Run()) return 2;
        return FixedBytesDemo.QuickStart.Run() ? 0 : 3;
    }
}
""")
