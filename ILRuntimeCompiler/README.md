# ILRuntime 独立编译器

使用 .NET 8 SDK 或兼容的更新版本，在仓库根目录构建两个工具。两个输出目录各自包含对应配置的 ILRuntime.dll，部署时请保留目录隔离。

```powershell
dotnet build ILRuntimeCompiler -c Release
dotnet build ILRuntimeCompiler -c Release_Neo
```

## 编译程序集

```powershell
ILRuntimeCompiler/bin/Release/net8.0/ilrtc.exe Game.dll -o Game.stack.ilc
ILRuntimeCompiler/bin/Release/net8.0/ilrtc.exe Game.dll --register -o Game.register.ilc
ILRuntimeCompiler/bin/Release_Neo/net8.0/ilrtc-neo.exe Game.dll -r Lib -o Game.neo.ilc
```

省略 `-o` 时，工具将输入 DLL 的扩展名换为 `.ilc`，在原目录写入文件。对同一个 DLL 连续使用默认路径会覆盖先前的结果。`-r` 可以重复指定引用程序集目录。Neo 计算字段布局时会将引用程序集加载到编译器进程。遇到无效参数、缺失引用或无法编译的方法，工具向标准错误输出诊断并返回 1。

## ILRN v1

| Mode | 指令集 ID | 目标 |
| --- | --- | --- |
| 0 | 0 | Legacy StackVM |
| 1 | 1 | Legacy RegisterVM |
| 2 | 0 | Neo |

旧 Neo 使用的组合为 (1, 0)，需要重新生成对应的文件和补丁。完整程序集不含补丁段。定义段在共享表后记录类型、字段和方法属性、接口及显式重写映射。两种寄存器目标保存寄存器指令及重定位记录，StackVM 保存栈式指令。

Neo 为能确定布局的类型保存实例和静态字段的偏移。开放泛型保留签名，待实例化后确定布局。依赖外部基类或接口绑定的类型及其派生类设置 `RequiresVirtualBinding`，保留虚调用的声明引用，最终由运行时绑定虚表。直接加载和执行完整 `.ilc` 属于 Step 25。

## 紧凑存储

文件头偏移 7 的字节标识文件种类。0 是原完整程序集，1 是补丁，2 是编译器生成的紧凑完整程序集。新版读取器仍能读取前两种编码。读取新产物需要更新读取器。

编译器按首次出现顺序为类型、方法、字段和字符串引用分配索引，虚表和显式重写也使用同一方法表。所有元数据段共享字符串池和类型签名池。每个池的编号从 1 开始，用 7 位变长整数保存。编号 0 表示在此处写入新记录，新类型先占用编号再写子类型。读取时拒绝前向引用和循环签名。

每条指令以 16 位小端头开始，低 10 位是操作码，高 6 位从低到高标记非零操作数。StackVM 依次存储 TokenInteger、TokenLong。RegisterVM 和 Neo 依次存储 Register1 至 Register4、OperandLong、Operand4。Register3 和 Register4 共用 Operand 的 32 位，OperandLong 覆盖 Operand2 和 Operand3。操作数按原始位模式做 ZigZag 和 7 位变长编码，解码后恢复原指令结构。重定位记录和补丁指令沿用原编码。

## 验证

在仓库根目录运行 `./ILRuntimeCompiler.Tests/Test.ps1`。脚本编译同一份测试 DLL，分别验证三种输出的序列化往返、引用、布局及错误检测，并用独立的小型指令求值器将加法和泛型恒等方法的结果与 DLL 运行结果对照。
