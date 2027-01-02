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

## 内嵌调试符号

```powershell
ILRuntimeCompiler/bin/Release/net8.0/ilrtc.exe Game.dll --debug -o Game.stack.ilc
ILRuntimeCompiler/bin/Release/net8.0/ilrtc.exe Game.dll --register --debug -o Game.register.ilc
ILRuntimeCompiler/bin/Release_Neo/net8.0/ilrtc-neo.exe Game.dll --debug=Symbols/Game.pdb -o Game.neo.ilc
```

三种模式都支持两种写法。`--debug` 优先读取 DLL 内嵌的 Portable PDB，没有内嵌符号时读取同目录同名 PDB。`--debug=路径` 只读指定文件。重复指定、符号缺失、损坏或与 DLL 不匹配时编译失败。生成加固文件时禁止使用这两个参数。

运行时照常调用 `domain.LoadAssembly(stream, precompiledAsm: true)`，无需原始 DLL 或 PDB。交互调试需要启用调试服务的运行时和对应版本的源码。文件中包含源码路径、行列与变量名，发布时可省略调试参数。输入程序集已优化掉的变量和源码位置无法从符号恢复。

文件头偏移 8 处标志字的 `0x02` 位表示存在调试符号。完整程序集的可选末段保存去重的路径和变量名、按方法排列的序列点和作用域。寄存器模式按指令区间引用序列点，仅在实际内联时记录调用位置、方法索引和寄存器基址。行号与地址使用变长差值编码。未指定调试参数时不写符号段，原有文件布局不变。带符号的文件需搭配支持该标志的运行时。

## ILRN v2

| Mode | 指令集 ID | 目标 |
| --- | --- | --- |
| 0 | 0 | Legacy StackVM |
| 1 | 1 | Legacy RegisterVM |
| 2 | 0 | Neo |

运行时拒绝 v1 和缺少紧凑元数据标志（文件头 flags 的 `0x04` 位）的旧 v2 文件。升级时同步替换运行时、私有 Cecil、编译器和 PatchTool，重新生成全部 ILC 和补丁。宿主 Hash 格式保持不变。

Legacy、NEO 和补丁共用元数据编码。段目录仍为固定宽度，段内的非负数量和索引采用最短的 7 位变长编码，可空索引以 0 表示缺失，其余值为索引加 1。类型、方法、字段和签名通过标志位记录布尔值和可选字段。完整程序集不含补丁段。

Neo 为能确定布局的类型保存实例和静态字段的偏移。开放泛型保留签名，待实例化后确定布局。依赖外部基类或接口绑定的类型及其派生类设置 `RequiresVirtualBinding`，保留虚调用的声明引用，最终由运行时绑定虚表。执行入口和部署步骤见 [ILC 运行时接入](../ILRuntime/ILC.md)。

NEO 完整程序集按声明顺序连续保存方法体，加载时累加长度建立偏移。方法目录只在符号长度与指令数不同时另写符号长度。静态方法直接恢复最终执行帧，动态模板首次使用时完成绑定。Legacy RegisterVM 和现阶段的 Neo 补丁保留寄存器指令及重定位记录。编译期可确定且不依赖指针宽度的本程序集值类型会将 `sizeof` 折叠为整数常量。开放泛型、目标指针宽度和宿主布局相关的大小在绑定时确定。文件仍使用 v2 编码，部署时请配套更新运行时、编译器和 PatchTool 并重新生成程序集及补丁。

## 紧凑存储

文件头偏移 7 的字节标识文件种类。0 是原完整程序集，1 是补丁，2 是编译器生成的紧凑完整程序集。三种文件都使用 v2 文件头。`LoadAssembly(stream, precompiledAsm: true)` 接受种类 2 的 StackVM、RegisterVM 和 Neo 文件。三种模式均在定义段保存运行时元数据，独立于调试符号。定义段使用 `ILRuntime.Metadata` 的自定义声明和引用表，移除了内嵌 PE 和占位 IL。版本号保持不变，已有 ILC 和补丁必须重新生成。

旧版 `LoadILC` 调用方需要迁移并重新编译。加固构建在首次加载前调用一次 `domain.SetAssemblyMetadataKey(metadataKey)`，同域后续加载共用此密钥。省略开关或传入 false 时按 DLL 读取。

编译器按首次出现顺序为类型、方法、字段和字符串引用分配索引，虚表和显式重写也使用同一方法表。完整程序集中的本地普通成员引用使用从 1 开始的定义编号，编号 0 后跟完整引用。指令始终通过引用表访问成员。主表共享字符串池和类型签名池，补充声明块独立使用相同的池编码。类型和方法泛型参数分别按槽位绑定，声明名称单独保存。每个池的编号从 1 开始，用 7 位变长整数保存。编号 0 表示在此处写入新记录，新类型先占用编号再写子类型。读取时拒绝前向引用和循环签名。

每条指令以 16 位小端头开始，低 10 位是操作码，高 6 位从低到高标记非零操作数。StackVM 依次存储 TokenInteger、TokenLong。RegisterVM 和 Neo 依次存储 Register1 至 Register4、OperandLong、Operand4。Register3 和 Register4 共用 Operand 的 32 位，OperandLong 覆盖 Operand2 和 Operand3。操作数按原始位模式做 ZigZag 和 7 位变长编码，解码后恢复原指令结构。重定位记录和补丁指令沿用原编码。

## 加固构建

每个 VM 的编译器只需构建一次。省略密钥参数时生成普通文件。`--opcode-psk` 启用操作码混淆，追加 `--metadata-key` 启用元数据加密和整包认证。单独传入 `--metadata-key` 会报错。两个文件分别存放独立的 32 字节随机操作码 PSK 和元数据密钥，均为原始二进制。以下路径均相对于仓库根目录。

```powershell
dotnet build ILRuntimeCompiler -c Release_Neo
$compiler = 'ILRuntimeCompiler/bin/Release_Neo/net8.0/ilrtc-neo.exe'
& $compiler --generate-opcodes ILRuntime $env:ILR_OPCODE_PSK_FILE
dotnet build ILRuntime -c Release_Neo_AOT -f netstandard2.1 -p:ILRuntimeHardened=true
& $compiler Game.dll -r Lib -o Game.neo.ilc
& $compiler Launcher.dll -r Lib -o Launcher.ilc --opcode-psk $env:ILR_OPCODE_PSK_FILE
& $compiler Game.dll -r Lib -o Game.neo.hardened.ilc --opcode-psk $env:ILR_OPCODE_PSK_FILE --metadata-key $env:ILR_METADATA_KEY_FILE
```

加固客户端可用未设置密钥的 AppDomain 加载 `Launcher.ilc`。Launcher 在第二个 AppDomain 上调用 `SetAssemblyMetadataKey` 后加载 `Game.neo.hardened.ilc`。两个文件和客户端须使用同一张编号表。只混淆操作码的文件没有 HMAC，元数据、方法引用和字符串仍为明文。请仅加载来源可信的 Launcher，勿在其中硬编码密钥。双域执行示例见 [Bootstrap.cs](../ILRuntimeCompiler.Tests/Launcher/Bootstrap.cs)。

生成的 `ILRuntime/Runtime/Intepreter/OpCodes/OpCodeREnum.Generated.cs` 已忽略。构建系统需保留发布版本对应的 PSK 和生成器版本。若有 N 条寄存器操作码，生成器连续分配 0 至 N−1，指令头中的操作码仍占 10 位，最多支持 1024 条。

为使两个解释器都能使用密集跳转表，生成器将截至 `Call_Redirect` 的操作码和 `EnterCatch` 放在第一组，其余 Neo 扩展指令放在第二组。每组按原始序号生成排序键，使用 ASCII 前缀 `ILRN2/opcodes/v1/` 加大写四位十六进制序号，计算 HMAC-SHA256 并按结果的 Base64 字符串做 Ordinal 排序。两组依次编号。表标识取生成的常量声明文本 SHA-256 的前 16 字节。客户端无需 PSK。

编译器写出加固文件时用与 `--generate-opcodes` 相同的 PSK 计算编号表。从旧版稀疏编号升级或轮换 PSK 时，需重新生成操作码源码，用同一张表重建 PatchTool 和客户端，并重新生成全部加固程序集和补丁。

Legacy 加固使用 `Release` 和 `--register`。StackVM 仅支持普通文件。客户端仍需按普通或加固模式分别构建，加载对应的文件。补丁构建见 [PatchTool](../PatchTool/README.md)。

## 验证

在仓库根目录运行 `./ILRuntimeCompiler.Tests/Test.ps1`。脚本编译同一份测试 DLL，分别验证三种输出的序列化往返、引用、布局及错误检测，并用独立的小型指令求值器将加法和泛型恒等方法的结果与 DLL 运行结果对照。另用独立进程验证关闭流后的方法执行。运行 `./ILRuntimeCompiler.Tests/Integration.ps1` 可重建两种模式，验证跨程序集、AOT 补丁、加固互操作和 DLL/ILC 反射与委托对照。详见 [验证记录](../ILRuntimeCompiler.Tests/RESULTS.md)。
