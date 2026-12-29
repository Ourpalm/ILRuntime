# ILRN v2 验证记录

## 内嵌调试符号

运行 `./ILRuntimeCompiler.Tests/Symbols.ps1`。使用 Release 编译器，分别验证 DLL + PDB 对照、同名 PDB、显式 PDB 路径和内嵌 Portable PDB。测试进程只从独立目录加载生成的预编译文件，关闭输入流后通过调试协议检查条件断点、两层调用栈、局部变量、单步和异常行号。三种模式及 Debug_Neo_AOT 均通过。

下表使用 TestCases 的 Release 和 Release_Neo 构建，单位为字节。分别开关 `--debug`，读取末段目录项中的长度。数据随输入程序集和源文件路径变化。

| 模式 | 无符号 | 带符号 | 符号段 | 原 PDB | 文件增幅 |
| --- | ---: | ---: | ---: | ---: | ---: |
| StackVM | 575,916 | 642,013 | 66,077 | 112,392 | 11.5% |
| RegisterVM | 726,911 | 815,237 | 88,306 | 112,392 | 12.2% |
| Neo | 798,542 | 908,349 | 109,787 | 163,128 | 13.8% |

三种模式的文件增量都等于符号段加 20 字节目录项。StackVM 的无符号文件已包含加载所需的元数据。旧版无符号 StackVM 文件的 534 个类型、2,262 个方法通过读写往返测试，加载执行时会明确拒绝缺少运行时元数据的文件。

ILRuntimeTestCLI 加载带符号文件时，StackVM 和 RegisterVM 各报告 516 项、0 失败、47 忽略、7 待办。Release_Neo_AOT 报告 830 项、0 失败、47 忽略、4 待办。StackVM 无符号文件与带符号文件的 516 项结果逐项一致。

## 既有验证环境

2026-12-26，Windows 10 x64，AMD Ryzen 7 3700X，.NET SDK 10.0.302，.NET 8.0.29。使用 PowerShell 7，在仓库根目录运行。

```powershell
./ILRuntimeCompiler.Tests/Test.ps1
./ILRuntimeCompiler.Tests/Integration.ps1
```

## 结果

- `Test.ps1` 的 StackVM、Legacy RegisterVM 和 Neo 序列化往返通过。两种寄存器路径均在独立进程中关闭 ILC 输入流后完成最小加法和扩展夹具测试。
- `Integration.ps1` 使用临时随机密钥与独立的生成源码目录，在普通、加固两种构建下验证 Legacy RegisterVM 和 Neo。两个 Neo AOT 配置均通过 netstandard2.1 和 net8.0 编译。工具输出目录会随最后一次构建切换，发布前请用发布配置重建。
- 验证内容包括 v1、截断、模式错配、错误密钥、目录及各段篡改、有效 HMAC 下的错误编号表、基包错配、编号可复现性和 .NET 8 HKDF、AES、HMAC 互操作。首次访问前检查未执行方法的字面量缓存状态，首次访问后检查重复返回的对象引用。
- 执行验证覆盖静态及方法内数组、重复读取、闭合泛型静态状态隔离、静态字段触发的初始化异常、枚举、虚调用、属性读写、特性、泛型方法、switch 和 catch。Neo 另验证两个 ILC 间调用，及同一运行域内先执行 ILC、应用注入补丁、验证泛型返回值从 1 变为 11、再次调用 ILC。
- Neo 的 TestCases 有 546 个类型，普通 ILC 为 872,962 字节，加固 ILC 为 1,143,449 字节。分别启动 DLL + PDB 和 ILC 进程，运行 27 个反射用例、45 个委托用例及 5 个异常过滤器用例。普通与加固均通过对照。DelegateTest17 输出运行时对象哈希，只校验整数格式。仓库标为待办的 DelegateTest26 和 DelegateTest27 在两条路径抛出相同异常。
- 对现有 DLL/JIT 和 v2 补丁运行 ILRuntimeTestCLI。Legacy 报告 595 项、0 失败、47 忽略、8 待办。Neo 报告 904 项、0 失败、47 忽略、4 待办。完整 DLL 回归与上述 ILC 用例的覆盖范围不同。
- 已核验私有 Cecil 的编译输出、netstandard2.0 依赖副本、运行时、编译器及 PatchTool 的 DLL 哈希一致。

## 13 类型夹具单次实测

| 目标 | 文件字节 | 加载 ms | 加载分配字节 | 首次调用 ms | 热调用 μs/次 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Legacy 普通 | 11270 | 45.99 | 187224 | 28.69 | 3.82 |
| Legacy 加固 | 18687 | 54.61 | 494952 | 28.63 | 3.70 |
| Neo 普通 | 11967 | 46.78 | 192256 | 33.23 | 3.80 |
| Neo 加固 | 19427 | 56.40 | 503112 | 37.50 | 3.73 |

每组使用独立进程，加载包含打开文件和注册类型，分配量取当前线程的累计分配差值。首次调用包含绑定和宿主运行时开销。热调用取随后 1000 次带结果检查的 Invoke 均值。数据会受进程预热和系统负载影响，分配量不能代表常驻内存。

## Unity 2022.3.62f3 播放器验证

在 Integration.ps1 之后运行 `./ILRuntimeCompiler.Tests/Unity.ps1 -Editor '本机 Unity.exe 路径'`。临时工程位于 `ILRuntimeCompiler.Tests/bin/UnitySmoke`。该工程在 StreamingAssets 中包含随机测试密钥，只用于本机验证，禁止作为发布宿主。脚本构建加固的 Windows x64 Mono 和 IL2CPP 客户端。生产宿主必须自行管理密钥并按实际反射入口配置裁剪保留。

2026-12-27 复验通过。使用 Windows x64、Unity 2022.3.62f3（96770f904ca7）、Release_Neo_AOT 加固构建。两个后端共用打开 `ILRuntimeUnityIL2CPP` 的 netstandard2.1 DLL。使用 `-batchmode -nographics` 启动构建出的播放器，随后用 `-PlayersOnly` 重跑。两轮结果如下。

| 后端 | 构建后启动 | 单独重跑 | 日志 |
| --- | --- | --- | --- |
| Mono2x | 退出码 0 | 退出码 0 | `Mono2x.log` 含 `ILRN PLAYER PASSED` |
| IL2CPP | 退出码 0 | 退出码 0 | `IL2CPP.log` 含 `ILRN PLAYER PASSED` |

两端的 StreamingAssets 中 ILC（19,427 字节）及补丁（1,026 字节）的 SHA-256 分别一致，均未部署 Fixture.dll。测试先验证错误密钥触发 CryptographicException，再使用正确密钥加载并关闭输入流。脚本检查静态及局部数组、反射特性、Secret 字面量首次执行前未解密、执行后缓存且重复返回同一对象、注入宿主返回值从 5 变为 6，以及补丁后闭合泛型静态状态返回 1111。

本次修复了 IL2CPP 的高维数组 C++ 编译错误及裁剪 netstandard 后的框架类型解析错误。详见 [运行时接入](../ILRuntime/ILC.md)。无图形运行时 Unity 报告内置 Sprite 着色器不适用于空图形设备，测试未涉及渲染。未测移动端、生产裁剪配置和播放器性能。

**发布产物检查** 使用示例的全量保留配置，Mono 的 ILRuntime.dll 中可读到 OpCodeREnum 的 435 个互异整数常量。IL2CPP 的 global-metadata.dat 中能找到该类型名及全部 435 个同名字符串，构建备份的 C++ 中能看到编号校验逻辑。名称匹配不能证明原生发布文件保留了完整的名称与编号映射。编号混淆不保证隐藏名称或执行语义。构建备份和测试密钥不得随产品分发。

加上 `-ManagedOnly` 可单独调用该安装随附的 Mono 6.13.0 和 C# 编译器。该测试已通过，覆盖加固 netstandard2.1 客户端、关闭输入流、静态和局部数组、反射特性、字符串重复取值、注入宿主调用结果从 5 变为 6、补丁后闭合泛型静态状态。此过程没有启动 Unity 引擎。
