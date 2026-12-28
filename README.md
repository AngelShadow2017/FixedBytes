# FixedBytes

**This project is entirely powered by AI. If you don’t like it or reject AI-generated code, feel free to ignore it—that’s perfectly fine. In short, this is a simple project that implements unmanaged struct type erasure for C# 10. You can also write your own code generator to achieve the same result.**

让内存大小相同的 `unmanaged` 值共用一个强类型容器。Roslyn 在编译时按需生成 `BytesN` 和具体的 `.Erase()` 重载。每个槽位只保存 N 字节的内联数据，没有类型标签、引用或额外的长度字段。

## 快速使用

```csharp
using System;
using FixedBytes;

public struct Position { public float X, Y; }
public struct Velocity { public float X, Y; }

public static class Example
{
    public static float Run()
    {
        var p = new Position { X = 1, Y = 2 };
        var v = new Velocity { X = 3, Y = 4 };

        var data = p.Erase();   // 编译期类型为 Bytes8
        Span<Bytes8> rows = stackalloc Bytes8[2];
        rows[0] = data;
        rows[1] = v.Erase();
        // rows[1] = 1.Erase(); // Bytes4 不能赋给 Bytes8

        ref Position edit = ref rows[0].AsRef<Position>();
        edit.X += rows[1].As<Velocity>().X;

        Position result = rows[0].As<Position>();
        return result.X;        // 4，原始 p.X 仍是 1
    }
}
```

若要放入列表，直接写 `var list = new List<Bytes8> { p.Erase(), v.Erase() };`，并导入 `System.Collections.Generic`。读取时用 `list[0].As<Position>()`。列表索引器按值返回，修改时先取出槽位再写回。需要原地修改时，使用变量、数组或 `Span<Bytes8>` 的可写元素。

## Unity 2022.3 和 Unity 6

1. 导入 `dist/FixedBytes.unitypackage`。也可以将完整压缩包里 `Unity/Assets` 的内容复制进项目的 `Assets`，保留 `.meta`。两种方式选一种。
2. 对使用它的程序集开启 **Allow ‘unsafe’ Code**。有 `.asmdef` 时在对应的 Assembly Definition 上启用 `allowUnsafeCode`。默认程序集使用 Player Settings 中的同名选项。API 兼容级别选择 **.NET Standard 2.1**。
3. 脚本中添加 `using FixedBytes;`，然后直接调用 `.Erase()`。可复制 `Samples/QuickStart.cs` 并调用 `FixedBytesDemo.QuickStart.Run()`，应返回 `true`。

在 Unity 中也可以直接使用 `new UnityEngine.Vector2(1, 2).Erase()`。和上面的 `Position` 一样，它得到 `Bytes8`。生成器使用 C# 10 编写，输出代码兼容 C# 9。生成器 DLL 仅在编译时加载。手动配置 DLL 时，请使用 **RoslynAnalyzer** 标签，取消 Any Platform、Editor 和 Standalone，放在不受其他 asmdef 限制的目录。

## 普通 .NET 项目

运行时需要 .NET Standard 2.1 对应的 API。以下用 C# 10 和 SDK 风格项目。将下载的 NuGet 包放到本地目录，在消费项目目录中运行这条命令并替换路径。

```sh
dotnet add package FixedBytes.Generator --version 1.0.0 --source /path/to/dist
```

项目文件中开启固定缓冲区支持。

```xml
<PropertyGroup>
  <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
</PropertyGroup>
```

也可跳过 NuGet，直接把 DLL 作为 Analyzer 引入项目。请勿同时加载两份生成器。

```xml
<ItemGroup>
  <Analyzer Include="path/to/FixedBytes.Generator.dll" />
</ItemGroup>
```

## 接口语义

| 操作 | 行为 |
| --- | --- |
| `value.Erase()` | 按实际布局推断返回类型，复制数据到新的 `BytesN` |
| `slot.As<T>()` | 复制 N 字节，按 T 解释，同样大小的其他类型也可读取 |
| `slot.AsRef<T>()` | 返回指向当前槽位的可写托管引用，不复制数据 |
| `slot.TryAs(out T value)` | 成功时拷贝到输出变量。大小不符时写入默认值并返回 `false` |
| `Bytes8.From(value)` | 已知槽位大小时显式写入，同样检查大小 |
| `Bytes8.Size` | 编译期常量 8 |

- `As`、`AsRef` 和 `From` 都会在访问内容前核对源、目标的 `sizeof` 和槽位大小。大小不符会抛出 `ArgumentException`。需避免异常分配时使用 `TryAs`。它只检查大小，不能辨认原始类型。
- 转换成功路径不装箱，不分配托管对象。创建列表、数组、扩容、装箱给 `object`、首次初始化和异常路径另计。大型结构体按值返回依然有复制和栈空间成本。
- `AsRef` 直接修改槽位。请确保其存储可写且满足目标类型的对齐要求，尤其要留意用 Pack 压紧的外层结构。不要将引用带出存储的有效期。若 T 内有指针，复制的仅是指针值，指向的内存仍由调用方管理。
- `==`、`Equals` 和 `GetHashCode` 按全部字节处理，包含填充字节。不同的填充内容可能影响比较结果。若数据要保存或跨机器传输，请另行定义字节序、对齐和字段编码。

## 32 位和 64 位

生成器读取编译目标，不依赖运行 Roslyn 的机器位数。普通 `int`、两个 `float` 等布局与位数无关。带指针、`nint` 或对齐填充的类型需要匹配目标平台。

| 目标 | 设置 |
| --- | --- |
| Unity Editor 2022.3+ | 始终使用 64 位编辑器布局，忽略播放器的位数覆盖 |
| .NET 指定 x86、x64、ARM 或 ARM64 | 通过 `PlatformTarget` 指定，生成器自动读取 |
| Unity 64 位播放器 | 默认使用 64 位。可显式定义 `FIXEDBYTES_64` |
| Unity Android ARMv7 | 在 Scripting Define Symbols 加入 `FIXEDBYTES_32`，按 ARM32 的 8 字节 long 对齐推断 |
| Unity 32 位 x86 | 加入 `FIXEDBYTES_32`。若为 Android x86，再加入 `FIXEDBYTES_ALIGN4` |
| Unity WebGL 32 位播放器 | 自动使用 4 字节指针和 8 字节 long 对齐 |
| 未指定架构的 AnyCPU | 默认 64 位。32 位目标使用 `FIXEDBYTES_32`，若 long 按 8 字节对齐再加 `FIXEDBYTES_ALIGN8` |

`FIXEDBYTES_ALIGN4` 和 `FIXEDBYTES_ALIGN8` 用来覆盖 64 位整数及双精度数的对齐。Unity Editor、`ENABLE_MONO` 和可识别的 Mono mscorlib 自动采用 Mono 的布局规则。通过通用引用程序集编译并部署到独立 Mono 时，请定义 `FIXEDBYTES_MONO`，尤其是用到值元组或含显式 Size 的顺序布局时。

**对于同一份托管程序集同时运行在多种架构的情况**，C# 方法返回类型在编译时已经固定。若某个结构体在两端大小不同，请为每个目标分别编译，或改用固定宽度字段。对于必须共用同一份程序集的场景，可以根据 `IntPtr.Size` 分支分别使用 `Bytes4.From(handle)` 和 `Bytes8.From(handle)` 写入不同容器。即便配置错误，运行时检查也会在复制前拒绝大小不符的操作。

## 自动推导的边界

- 普通使用只需要可访问的具体 `unmanaged` 类型。支持顺序布局、显式布局、Pack、Size、枚举、嵌套结构体、固定缓冲区和已封闭的泛型。大小包含填充，以托管内存为准，例如 `bool` 是 1 字节，`char` 是 2 字节。大小按使用生成，受 CLR 值类型上限及目标平台栈空间限制。
- 生成器扫描源代码里的 `value.Erase()` 调用和 `BytesN` 类型名。`FB001` 表示不能安全生成具体的重载。请将私有嵌套类型声明为程序集可访问的 `internal`，或用 `BytesN.From(value)`。开放泛型的 T、运行时决定宽度的 SIMD 类型、隐藏实际字段的引用程序集以及无法确定的自动布局也可用显式入口。包含托管引用的类型始终被拒绝。`FB002` 表示需要开启 unsafe 编译选项。
- 默认每个程序集内部按 N 共享类型。即便源类型来自不同 DLL，只要在同一个程序集调用 `.Erase()`，同尺寸就会得到同一类型。若多个程序集要直接传递同一个 `List<Bytes8>`，在大家共同引用的程序集里放一条空声明 `namespace FixedBytes { public partial struct Bytes8 { } }`，让生成器在那里定义公共槽位。消费者也启用生成器，自动复用公共类型。参见 `Tests/Referenced/Shared.cs`。
- Mono 6.12 ARM64 JIT 在禁用内联时，某些仅含浮点固定数组或非对齐浮点字段的结构体按值传递可能失真。这类布局优先使用 `TryAs(out T)` 或 `AsRef<T>()`。详见测试记录。

## 源码与验证

- `Generator/` 包含目标布局推导、程序集元数据读取与代码生成。
- `Tests/` 覆盖容器、跨程序集复用、引用写回及分配计数。`Verification/` 包含 250 个确定性布局用例和负向编译测试。
- 使用 .NET 8 SDK 与 Python 3，在项目根目录执行 `python3 Packaging/release.py` 可重新生成安装包。验证命令与平台记录见 [TESTS.md](TESTS.md)。
