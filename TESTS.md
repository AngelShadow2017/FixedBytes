# 验证记录

## 运行结果

以下各项除了编译，还实际执行了相应架构的二进制文件。宿主机是 Linux x64。x86、ARM32 与 ARM64 使用 QEMU 用户态模拟。所有主测试均以 Release 或开启优化的方式运行。

| 运行时 | 架构 | `nint` | `byte + nint` | `byte + long` | 100 万次循环分配 | 250 个布局 |
| --- | --- | --- | --- | --- | --- | --- |
| Mono 6.12.0.199 | x64 | 8 | 16 | 16 | 0 B | 通过 |
| Mono 6.12.0.199 | x86 | 4 | 8 | 12 | 0 B | 通过 |
| Mono 6.12.0.199 | ARM32 | 4 | 8 | 16 | 0 B | 通过 |
| Mono 6.12.0.199 | ARM64 | 8 | 16 | 16 | 0 B | 通过 |
| .NET 8 NativeAOT | x64 | 8 | 16 | 16 | 0 B | 通过 |
| .NET 8 NativeAOT | ARM64 | 8 | 16 | 16 | 0 B | 通过 |
| .NET 10 NativeAOT | ARM32 | 4 | 8 | 16 | 0 B | 通过 |

前三个尺寸列的单位为字节。后两种组合都是含两个字段的顺序布局结构体，包含对齐所需的填充。另在 .NET 8 CoreCLR x64 上运行了主测试和 250 个布局用例。

### 检查内容

- 主测试覆盖相同大小混存、原类型恢复、跨类型解释、修改副本与引用、GC 之后的数组元素引用、错误大小、固定缓冲区、显式布局、私有字段、属性、嵌套泛型、位数、别名、跨程序集类型复用和字典相等性。
- 分配测试预先分配数组和列表并预热，先用一次 1024 字节数组分配确认 `GC.GetAllocatedBytesForCurrentThread()` 能记录分配。测量期间反复执行 `Erase`、`AsRef`、`As`、`TryAs` 的成功及失败分支，以及已预留容量的列表写入、读取和 `Contains`。结束后检查累计值和当前线程的分配增量。结果不包括初始化、容器扩容或抛出异常。
- `Verification/layout_cases.py` 使用固定种子组合 250 个布局，包括不同 Pack、Size、顺序和显式布局、嵌套、指针宽度和固定缓冲区。每个用例对照运行时 `sizeof`，逐字节检查擦除、按值读取、输出参数读取，核对引用地址并写回最后一字节。
- 在四种 Mono 架构下各编译 6 个应当失败的程序，检查不同尺寸赋值、引用类型读取、临时值取可写引用、含托管字段、开放泛型和用户自定义 Auto 布局确实被拒绝。

### 安装包验证

解压完整包后，重新构建解决方案并运行两个测试项目。另建 C# 10 项目，从本地 NuGet 包安装生成器，运行 QuickStart、record struct、私有类型显式写入和 System.Numerics 向量测试。从 Unity 安装包中读回 DLL，校验它与 NuGet 中的 DLL 一致，并以 .NET Standard 2.1 引用程序集编译 QuickStart。

### Unity 相关验证

生成器以 .NET Standard 2.0 和 Microsoft.CodeAnalysis.CSharp 3.8.0 为编译基线，已用 Roslyn 3.8.0 和 4.3.1 运行生成器并用 C# 9 编译消费代码。独立 .NET 测试使用 C# 10。另测试了以 .NET Standard 2.1 为目标的共享程序集。

从 Unity 官方包 `com.unity.mathematics` 1.3.2 独立编译数学库，排除依赖 UnityEngine 的两个适配文件。在 Mono 上切换模拟的 Editor、Android ARM32、Android ARM64 和桌面 x86 编译符号，运行 `Verification/MathematicsSmoke.cs` 和 `Samples/QuickStart.cs`。四组都通过。测试涵盖 `bool3`、`half4`、`float2`、`float3`、`int3`、`double3`、`quaternion`、`RigidTransform`、`float3x3` 和 `float4x4`。发布物不包含 Unity 数学库。

没有启动 Unity Editor 或执行 IL2CPP 构建。NativeAOT 验证了原生预编译路径，Unity 的资源导入、代码剥离和 IL2CPP 仍需以具体项目为准。

### Mono ARM64 的已知边界

独立探针在 Mono 6.12 ARM64 JIT 中发现，仅含浮点固定数组的结构体经过禁止内联的普通 C# 按值方法时，部分元素可能丢失。极端错位的显式浮点字段按值传递还可能触发 Mono JIT 的断言。这两个现象都能在不引用 FixedBytes 的情况下复现。最终实现使用直接字节复制并建议 JIT 内联，优化开启的 250 个用例全部通过。禁用内联时，已验证 `TryAs(out T)` 和 `AsRef<T>()` 能让浮点固定数组避开按值返回路径。涉及上述特殊布局的 ARM64 Mono 项目请优先使用这两个入口。

## 复现方法

普通 .NET 测试依赖 .NET 8 SDK。布局用例生成需要 Python 3，NativeAOT 还需要目标平台相应的本机链接工具链。在源码根目录运行以下命令。

```sh
dotnet build FixedBytes.sln -c Release
dotnet run --project Tests -c Release
dotnet run --project Verification -c Release
dotnet publish Tests -c Release -r linux-x64
Tests/bin/Release/net8.0/linux-x64/publish/Tests
dotnet publish Verification -c Release -r linux-x64
Verification/bin/Release/net8.0/linux-x64/publish/Layouts
```

对于 ARM64，使用对应的本机 SDK 或交叉编译工具链，将 RID 改为 `linux-arm64`。对于 ARM32，使用 .NET 10 SDK，传入 `-p:TestFramework=net10.0 -r linux-arm`。交叉发布时应配置目标的 sysroot 和链接器，并在对应设备或模拟器中执行发布产物。本次跨架构测试使用 Clang/LLD 19 以及目标架构的 glibc、libgcc 和 zlib。

Mono 验证脚本支持覆盖编译器、运行器和基础库路径。默认使用本机 SDK 中的 Roslyn、`mono` 和 `/usr/lib/mono/4.5/mscorlib.dll`。运行器须匹配传入的目标架构。

```sh
bash Verification/mono.sh x64
CSC_DLL=/path/to/csc.dll MONO_BIN=/path/to/mono32 \
  MONO_MSCORLIB=/path/to/mscorlib.dll bash Verification/mono.sh x86
```
