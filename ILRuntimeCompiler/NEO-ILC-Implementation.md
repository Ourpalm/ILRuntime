# NEO ILC 完整预编译施工手册

**交付范围**　本文件列出完整施工步骤与验收条件。已执行的阶段 1 和阶段 2 工作见 [布局与模块索引记录](../ILRuntimeCompiler.Tests/Baselines/NativeSlots.md)，性能基线和内联复测见 [旧版基线](../ILRuntimeCompiler.Tests/Baselines/40c23e2f.md) 与 [内联复测](../ILRuntimeCompiler.Tests/Baselines/InlineCheck.md)。

**目标**　独立编译器与 HybridPatch 产出标准 NEO ILC。完全确定的方法在首次使用时解码即可取得执行指令、Frame 和 CallMap。只有泛型实参和 CLR 值类型的运行时布局可以使部分编译工作推迟。

## 如何使用

按下表顺序施工。每阶段先核对入口，再执行编号步骤，最后留下对应验收证据。路径相对仓库根目录，后文的 `RegisterVM/` 指 `ILRuntime/Runtime/Intepreter/RegisterVM/`。以文件和符号定位，行号会随改造变化。附录汇总已确认的行为，步骤中的测试输入是验证示例。遇到未定义行为直接报错并记录复现条件，向需求方确认后处理，不补默认值、不自动切换执行路径。

| 阶段 | 依赖 | 交付给下一阶段的内容 | 当前可验证入口 |
| --- | --- | --- | --- |
| 1. 基线与布局 | 改造前工作区 | 可重复的对照数据和统一槽位规则 | 旧 DLL、旧 ILC |
| 2. 索引与执行器 | 1 | 模块索引和 JIT 产生的最终执行数据 | 新 JIT 加载 DLL |
| 3. 离线后端 | 2 | 最终方法体和模板的内存表示 | 编译结果、签名布局、JIT 对照 |
| 4. 文件与初始化 | 3 | 可直接加载的新 ILC、符号和保护路径 | 单程序集编译到执行 |
| 5. 批量与补丁 | 4 | 多输入编译和标准补丁程序集 | 多程序集、注入宿主 |
| 6. 验收 | 1 至 5 | 逐项回归、性能报告、审查结论 | 配套版本的三组对照 |

阶段 2、3 先用 DLL 和编译器侧样例验证。阶段 4 同时切换 NEO 读写两端。中间产物不作为正式格式发布。保留旧工具和旧运行时做对照，避免在新运行时中实现旧文件兼容层。

## 先看现有链路

当前 `ILMethod.InitCodeBody` 取到模板后调用 `EnsureBound`，再调用 `JITCompiler.BindTemplate`。`NeoTemplateBinder.cs` 会复制寄存器指令、遍历 relocation 并调用 `FinishRegisters`。后者执行 `TypeSpecializeAndRenameNeoRegisters` 和 `BindFrame`。这解释了为什么禁止从 CIL 编译后仍会重跑后端。代码审查要沿两条入口一直追到执行数据发布处。

| 输入 | 编译器应交付 | 首次初始化允许做的工作 |
| --- | --- | --- |
| 普通算术、确定布局的 IL 调用 | 最终指令、槽位、参数拷贝映射 | 解码、解析所用索引并发布 |
| 普通方法调用已封闭泛型 | 按封闭签名形成调用点，目标仍只有定义模板 | 解析目标引用，目标实例按自身需求初始化 |
| 泛型类型上与实参无关的方法 | 一份确定的方法执行数据 | 同一域共享执行数据，分别保留方法身份和静态状态 |
| 泛型方法或动态 CLR 值类型 | 已确定的指令和局部计算描述 | 替换实参、取得布局、修正依赖位置和地址 |
| CLRBinding 或尚未确定的虚分派 | 已有调用指令和候选位置 | 只特化符合条件的指令或分派槽，不重做 Frame |
| 无 IL 方法体的声明 | 保留声明和签名语义 | 按现有声明语义处理，不捏造空执行体 |

## 阶段 1　先取基线，再修改布局

### 1.1 固定可复现输入

1. 记录当前工作区版本、已有本地改动、SDK、操作系统、处理器架构、构建配置和编译宏。保存相同的 TestCases 输入、依赖、PDB、编译器、运行时、宿主和补丁。新旧工具分别放置，避免后续构建覆盖基线。
2. 阅读 `ILRuntimeCompiler.Tests/Regression.ps1` 的构建矩阵和 `Program.cs` 的 `--compare`、`--cross`、`--symbols` 分支。按阶段 6 的计时边界准备同一份外部测试驱动。先在旧运行时采样，再改产品代码。记录每项 OUTCOME 和原始日志。
3. 现有 `ILR_MEASURE_LOAD=1` 在 `--compare` 中只计 ILC 加载。DLL 加载分支、冷调用、预热和稳定窗口需补齐同口径测量。测试驱动不得加入编译路径计数器或正式运行时探针。

### 1.2 审计宽度与偏移

1. 从 `ILRuntime/CLR/TypeSystem/MemoryLayoutHelpers.cs` 的大小、对齐和原生拷贝分支开始，逐处区分 VM 存储、原生读写、整数运算三种用途。不可全局替换 `IntPtr.Size`。
2. 检查 `CLRType.cs`、`ILType.cs` 的字段排列、嵌套值类型、数组步长和直接 CLR 布局判定。VM 内 IntPtr、UIntPtr 都占 8 字节且按 8 对齐。原生布局不同时禁止把两种布局视作同一块可直接复制的数据。
3. 同步核对 `JITCompiler.NeoHelpers.cs`、`Optimizer.NeoTypeSpecialize.cs`、`Optimizer.NeoUnsafe.cs`、`ILIntepreter.InvocationFrame.cs`、`ILIntepreter.Neo.References.cs` 的参数、返回值、取址和常量折叠。32 位有符号和无符号值写入 VM 分别扩展，原生访问保持实际平台宽度。
4. 用同一结构体内连续的 int、IntPtr、UIntPtr 和嵌套结构体检查偏移。另测负值、高位、ref 写回、数组第二个元素、独立指针 sizeof 和 VM 结构体 sizeof。记录预期与实测。真实 32 位未执行时明确列为未验证。

**完成条件**　旧版性能与功能数据可复查。布局检查能分别说明 VM 存储宽度和原生语义。普通 int、uint 及引用索引大小没有连带变化。

## 阶段 2　先让 JIT 与执行器共用模块索引

### 2.1 建立索引所有权

1. 从 `ILRuntime/Metadata/ModuleBuilder.cs`、`ILRuntime/CLR/TypeSystem/ILType.cs`、`ILRuntime/CLR/Method/ILMethod.cs` 追踪模块、定义和封闭实例的关联。明确每个调用点以调用方模块解释索引，进入目标方法后切换到目标模块。
2. 分别整理方法、类型、字段、字符串的生产者和消费者。对每个使用位置记录 Opcode、操作数字段、旧表示、新表及解析时机。区分直接偏移、表索引和普通整数，避免将字段偏移误解为表下标。
3. 在模块维度共享固定项和动态追加项。ILC 固定索引保持原值，JIT 与泛型实例按需追加。统一写锁覆盖去重、扩容和发布，已发布索引永不改指向。执行器只读已就绪数据。只注册本模块定义，解析引用时不强制加载目标方法体。
4. 动态注册同一运行时方法或类型对象时复用已有索引。字段按所属类型和字段身份共同去重，避免混淆不同封闭类型的静态字段。每次进入方法时获取所属模块当前的索引数组。扩容时完整复制已有项再发布新数组，保证执行中的方法可继续使用原数组。写锁仅保护索引表变更，不扩大到方法或类型的首次初始化。

### 2.2 成对替换生产端与消费端

1. 从 `RegisterVM/JITCompiler.cs`、`Optimizer.Neo.cs` 写入操作数的位置，逐组追踪至 `ILIntepreter.Neo.cs` 及其分部文件。每迁移一种索引，同步处理调试显示、异常路径和调用映射。检查构造、虚调用、方法指针、类型操作、字段操作和 ldstr。
2. `JITCompiler.Templates.cs` 的 `TryInline` 和 JIT 实际内联入口共用 NEO 内联资格判定。只有同一模块允许内联。跨模块调用保留调用点，目标在自己的模块内继续解析引用。对目标已确定的 final 方法和 sealed 类上的虚方法使用相同规则。保留接口与可重写目标的动态分派，统一检查 NoJIT、NoInlining、ForceInline、异常处理、静态初始化和指令数限制。
3. 核对 `AppDomain.Prewarm` 与 `ILMethod.Prewarm`。非递归仅初始化当前方法。递归以已访问集合阻断自递归和互递归，按附录规定遍历静态目标。运行时实际接收者仍负责最终虚分派。
4. 检查 `ILMethod.PrewarmBodyRegister` 对中间指令的依赖。让 NEO 从方法依赖信息取得递归目标，包括实例绑定后才确定的封闭目标。即使 JIT 已释放 `CodeBody`，或最终 ILC 从未保存 `BodyRegister`，已初始化的方法仍能继续递归预热。不为预热保留或重建中间指令。

**完成条件**　用两个 DLL 构造相同索引对应不同目标的用例，往返调用结果正确。检查同一模块重复引用、泛型追加和扩容后旧索引仍然有效。验证递归预热终止、方法指针和委托行为。审查执行热路径没有新增读锁。

### 跨阶段待验收项

依赖后续实现的目标先挂账，保留原验收条件。依赖就绪后再验证并记录结果，不为提前通过用例增加临时路径。

| 来源 | 待验收目标 | 验证时机 |
| --- | --- | --- |
| 2.2、3.1 | `OfflineTests.Run` 已验证含 TimeSpan 局部变量的目标保留布局依赖，调用方独立生成最终体和复制映射。 | 4.1 从新文件解码后复核相同映射 |
| 2.1 | 当前模板的固定索引和动态追加已验证。新格式的最终执行体仍须检查方法、类型、字段索引与文件一致。 | 4.1 切换文件读写后复核 |
| 2.2 | 最终 ILC 仅有最终执行体时，先非递归再递归预热，仍能遍历封闭泛型和方法指针目标。 | 4.2 完成初始化和特化后验证，旧模板路径的结果不计入此项 |

## 阶段 3　拆分离线编译与局部绑定

### 3.1 先使参数布局独立于目标方法体

1. 沿 `RegisterVM/Optimizer.Neo.cs` 中 `new NeoCallParamMap()` 向前追踪 paramInfos 的产生位置。将参数目标位置的计算与读取目标 CompiledFrame 分开。输入限于签名、调用约定、接收者形式和参数布局。
2. 在 `JITCompiler.cs` 的 `StackSlotInfo`、`NeoCallParamMap` 和 `CompiledFrame` 间逐项核对。区分调用方源位置、被调用方参数位置、原始字节复制、引用复制、结构体内引用、按引用返回及临时返回槽。
3. 逐项核对接口、委托、newobj、值类型 this、CLR 重定向所需的临时位置。与 `ILIntepreter.Neo.cs` 中 CopyNeoCallArguments、CopyNeoCallRefs 和 InvokeNeoPreparedCall 的消费顺序对应。
4. 构造 A 调用 B 且 B 含动态局部变量的用例。只要 B 的参数布局确定，A 的映射就能离线完成。再用 A 与 B 相互调用验证生成映射不递归初始化目标执行体。

**当前进度**　`Optimizer.Neo.cs` 先恢复 CLR 委托签名中被擦除的值类型，再由 `GetCallParameters` 计算目标槽位。IL 目标与自身 Frame 共用 `ILMethod.NeoParameters`。只有 `BuildCallMap` 需要将调用方源槽位与目标槽位配对。构造和重定向所需的临时槽仍由调用方分配。

`ILRuntimeCompiler.Tests/Caller/Call.cs` 中的 `LayoutCaller` 向 `LayoutTarget` 传递含引用的结构体、对象、long 和 ref int。目标方法含 TimeSpan 局部变量。`--cross` 先非递归预热调用方，检查目标尚未初始化及映射中的字节和引用复制项。执行后核对按引用返回值的别名关系，并逐项比较复制目标、长度和目标 Frame 的参数槽位。另由 `WarmLeft`、`WarmRight` 覆盖互递归。DLL 与现有 ILC 模板交叉加载验证的是运行时边界，离线分类由下方的编译器侧用例验证。

### 3.2 按实际依赖产出方法

**编译器侧入口**　`AssemblyCompiler.Compile` 在同模块内联和方法表、虚表生成后调用 `TemplateSet.LowerMethods`。按内联后保留的指令和签名检查布局依赖。目标方法的局部变量不参与调用点判定。以下内容保存在 `MethodPatchInfo.Plan`，阶段 4 再切换文件读写。

| 输入 | 可复用的 JIT 结果 | 实例绑定工作 |
| --- | --- | --- |
| 签名和指令均已确定 | `SpecializeRegisters` 和 `BindFrame` 生成的执行指令、槽位、调用映射、跳转表和异常区间 | 解析模块引用、按位置检查 CLR 重定向和待定虚分派 |
| 寄存器类型已知，CLR 存储布局待定 | `RegisterPlan` 保存寄存器重命名、特化修改、槽位顺序、固定大小和可直接替换的字节偏移操作数 | 通过 IType 求动态槽大小，分别修正后续字节偏移与引用偏移，处理受布局影响的访问和调用 |
| 泛型实参或元素类型尚未确定 | `TemplateRegisters` 保存单次写入的已知结果、特化指令、分支入口和待处理位置 | 代入实参，只在记录的位置处理类型、重命名及合流，展开时同步重定位 |

模板按展开前的位置记录 CLR 候选和待定虚调用，已知分派只保存指令种类与槽位。签名固定时可复用目标参数槽。源槽形态固定且不包含运行域对象的映射可以共享复制目标和长度，在实例中分别填入变化的字节与引用来源。接口、委托、含运行域布局的值参数等仍由共享的 JIT 逻辑生成实例映射。删除 Push 时同步移动后续索引位置。

`BindFrame` 在 `AsyncTemporaries.Mark` 后筛选候选位置，宿主注册由 `BindClrRedirections` 单独应用。封闭方法引用按模块文件索引复用，避免多维数组和异步构建器在各调用点重复创建目标。依赖实参的引用按实例解析。开放泛型不跨调用点内联，静态可决定的同模块内联沿用 JIT 的预算和限制。

`OfflineTests.Run` 直接读取编译结果，核对 `Caller → Duration`、`Record` 的首字段与后续字段、按值复制、`Counter<T>.Add`、`Next`、`Identity<T>`、`Math.Abs` 与带 switch 的异常区间。测试在两个独立运行域中使用内存模板。现有文件仍按原有符号寄存器格式执行。`--check-inlining` 另将五个方法的离线最终指令种类、帧大小和槽位与 DLL JIT 对照。

1. 在 `ILRuntime/CLR/AssemblyCompiler.Methods.cs` 的 BuildMethods 和 `JITCompiler.Templates.cs` 中追踪签名、局部、异常、调用点及指令依赖。将仅需解析身份的引用与会改变指令形态或布局的依赖分开。
2. 拆分 FinishRegisters 中的类型特化、寄存器重命名、Frame 布局及指令生成。离线完成所有与泛型实参和动态 CLR 布局无关的步骤。JIT 保持从 DLL 生成相同最终格式的能力。
3. 完全确定的方法直接产出 NeoExecuteBody、Frame、CallMap、控制流和异常数据。泛型方法仅保存定义模板。泛型声明类型上的普通方法须依据实际依赖判断是否能共享。
4. 对未确定项，按原槽位顺序记录布局计算描述和受影响的操作数位置。字节与引用两条偏移分别追踪。一个动态槽位之后的固定槽可能仍需更新偏移，其大小、类型和已确定的指令选择无需重算。
5. 按附录“编译与绑定的精确判定规则”分别分析字段偏移、按值传参、托管引用和泛型静态字段。生成调用指令时记录 CLRBinding 候选位置及尚待确定的虚分派信息，供阶段 4 使用。
6. 在产出最终执行体前完成同模块内联。对相同配置下可静态确定的调用逐项比较 JIT 和 ILC 的内联决策。检查展开后的字段访问、调用点、符号及 Frame。开放泛型或离线缺少必要布局信息时记录限制，禁止在加载最终体时重跑内联。

### 3.3 局部展开与地址修正

**验证记录**　`OfflineTests.Run` 在两个运行域中绑定同一份 `Duration` 布局。默认域的 TimeSpan 占 4 字节和 1 个引用，注册 Binder 的域占 8 字节和 0 个引用，两次调用均返回 42。`Identity<T>` 分别传入 int、string、double，`Counter<int>` 和 `Counter<string>` 分别累加。`Measured` 验证四参数调用移除 Push 后的字节和引用来源，两个域共享目标数组。`Mix<T>` 验证分支两侧写入和合流，`InvokeVirtual` 验证模板使用固定虚表槽。

`ExpandTemplate` 写出指令时同时记录分支位置和原始边界。文件索引跟随原指令，跳转和符号指向前缀开头，运行时异常区间的包含式结束地址按 `address[end + 1] - 1` 计算。`OfflineTests.CheckExpansion` 核对等长展开后的条件跳转、leave、switch、filter、文件索引和末端边界。`CheckSymbols` 在独立测试夹具中将空调用移到 try 开头，实际执行 switch 和异常路径，核对中间分支仍定位到 DebugFixture.cs 第 741 行。

1. 调整 `RegisterVM/NeoTemplateBinder.cs`。以实例实参和 IType 缓存布局求值，只更新描述指定的位置。实例结果不可反向修改定义模板。移除对完整 FinishRegisters 的依赖。
2. 展开时维护原指令边界至最终边界的对应关系，同时收集分支位置。完成后统一处理条件跳转、leave、switch、异常区间、filter 和符号。明确区间结束位置与指令地址的区别，核对现有 HandlerEnd、TryEnd 的转换。
3. 设计一个前段插入、后段删除且总长度不变的用例，让分支指向两次变化之间，并让异常处理跨越变化区。检查目标指令、异常捕获及源码行分别正确。

**完成条件**　对照方法分类表检查编译产物。每个待定项都能说明依赖来源和受影响范围。普通 CLR 调用、非泛型调用者和仅目标局部布局不确定的调用不会被整体降为模板。

## 阶段 4　同时切换 NEO 文件生产端和消费端

### 4.1 按数据逐项联调

先在 `ILRuntime/CLR/PrecompiledAssembly.cs` 核对文件头、模式、段目录和保护标志。沿 `PrecompiledAssembly.Validation.cs`、`PrecompiledAssembly.Module.cs` 查找假定所有方法都已展开或都有 relocation 的逻辑，逐项迁移。NEO 维持 ILRN v2，旧 NEO ILC 和补丁必须重建。Legacy 分支按原约定读写。

| 数据 | 写入端 | 加载及首次使用 | 验证重点 |
| --- | --- | --- | --- |
| 声明和模块索引 | AssemblyCompiler、MetadataPools | ModuleBuilder 构造声明，固定项保留索引 | 无需原 DLL、无内嵌 PE、两个域独立 |
| 方法目录与指令 | 按方法记录种类、定位信息，沿用 CompactInstructions | 方法体段复制一次，按偏移及长度解码 | 相邻方法互不串读，声明和执行体可区分 |
| Frame 与 CallMap | 按方法紧凑编码槽位、布局、参数映射 | 恢复执行所需字段，实例只修正受影响项 | 有符号边界、空值、零长度、值类型内引用 |
| 分支与异常 | 最终地址或模板地址 | 最终体直接使用，模板按展开结果映射 | switch、leave、filter、末尾边界 |
| 符号 | EmbeddedSymbols.Encode 生成可定位记录 | 加载目录，按需读取单条记录 | 断点、内联栈、局部和异常行号 |
| Harden | IlcProtection 和 Opcode 映射 | 流式校验后回到输入起点，字面量首次使用时解密 | 方法体不额外加密，错误输入不重试其他格式 |

1. 先打通一个确定方法的写入、读取、执行，再加入动态模板、异常及符号。逐项对照阶段 3 的内存结果和解码结果。编译期的临时对象、进程地址和运行时对象身份不得成为跨进程索引。
2. 在 CreateModule、Attach、BindReferences 及 `ILMethod.InitCodeBody` 区分 Legacy、NEO 最终方法和 NEO 模板。审查读取 CodeBodyRegister.Length、Relocations.Length 和逐指令校验的调用方，避免加载阶段为检查长度展开全部方法。保留已有格式错误检查的职责。
3. 在测试中确认目录定位、方法体复制和反序列化的内存归属。不要为了延迟读取把完整文件先读入 MemoryStream。输入流由调用方持有，使用完成后先销毁 AppDomain 再释放流。
4. 按附录“执行数据及接口契约”逐项对照 `CompiledFrame` 的写入、解码与使用位置。检查模板展开后调用点与候选位置仍对应同一条指令，异常表和符号共用正确的地址映射。

### 4.2 方法初始化和特化

1. 首次初始化读取本方法数据，解析所需的模块索引。只有模板进入阶段 3 的局部绑定。解析方法引用本身不触发目标方法体初始化。
2. 对照附录的调用判定规则，先确定待定的虚分派形式，再对符合条件的调用检查 CLRBinding。验证有绑定与无绑定时的指令数量、Frame 和 CallMap 相同。晚注册不重新扫描。虚调用仍以实际接收者选择重写目标。
3. 依赖就绪后发布完整执行数据。封闭类型复用与泛型上下文无关的结果时，分别验证静态状态和调试身份。两个 AppDomain 不能共享已解析的运行时引用。
4. 用相同样例分别直接调用、非递归预热后调用、递归预热后调用。比较返回值、异常和副作用。仅依靠代码审查确认完整后端未被重跑。

### 4.3 调试和保护

1. 检查 `ILRuntimeCompiler.Tests/Program.cs` 的 launcher、compare、cross 分支和符号用例。修正提前结束的 using 作用域及显式 file.Close()。旧测试通过反射读取 CodeBodyRegister 的地方，按新方法体格式验证原有优化结果。
2. 符号读取仅在定位和复制单条记录时持有流锁。锁外解析并缓存，嵌套解析期间保持外层临时数据有效。用同一文件分别加载到两个域，验证一个域释放后另一个域仍能单步和解析异常。
3. 分开验证普通版、仅混淆 Opcode、带元数据保护的构建。覆盖损坏数据、错误密钥、字符串首次与重复访问。按既有机制传播错误，禁止失败后切换为无保护方式加载。
4. 将 `EmbeddedSymbols.BuildIndex` 在加载时扫描记录的工作移到编译期。目录按方法分别定位源码记录和寄存器符号记录，建立索引无需解码指令数组。用 A 内联 B 的符号查询验证嵌套读取不会覆盖 A 的临时记录。
5. 普通版加载单遍读取。Harden 第一遍使用固定大小的临时缓冲区分块完成增量校验，校验成功后回到输入起点。第二遍对受保护的元数据边解密边反序列化，字面量保留按需解密。两种模式共用方法体段复制、目录定位和按方法解码流程。

**完成条件**　单程序集在无原 DLL 和 PDB 的消费目录中可运行。调试信息可按需读取。NEO JIT 与 ILC 结果一致，Legacy 两种独立 ILC 仍可编译运行。核对加载后保留内存的组成。

## 阶段 5　接入批量编译与 HybridPatch

### 5.1 批量编译

1. 修改 `ILRuntimeCompiler/Program.cs` 的位置参数、输出路径、PDB 和各项冲突处理。将全部输入传给 `ILRuntime/CLR/AssemblyCompiler.cs`，为本批建立统一编译上下文。先注册全部热更模块的类型定义，再解析编译依赖、计算布局和编译方法，最后按模块分别输出独立 ILC。输入顺序不决定类型分类。运行时仍由使用者按依赖顺序加载。
2. 测试 Library 与 Caller 同批输入。Caller 只在本模块保存引用，跨模块不内联。运行时先加载 Library，再加载 Caller。仅把 Library 所在目录放入 -r 时，验证它按 CLR 依赖分类。
3. 分别验证单输入、多个目录、--out-dir、重复 -r、内嵌 PDB、同名 PDB、单目标指定 PDB 和批量保护参数。为附录列出的每项参数错误构造单独输入，确认直接报错。同步更新 `ILRuntimeCompiler/README.md` 和依赖旧命令的脚本。

以下是实施后的命令示例。路径代表测试夹具，当前版本尚未验证这些新参数。

```powershell
$compiler = './ILRuntimeCompiler/bin/Release_Neo/net8.0/ilrtc-neo.exe'
& $compiler ./input/Library.dll ./input/Caller.dll -r ./host --out-dir ./out
& $compiler ./input/Caller.dll -r ./host -o ./out/CallerOnly.ilc
```

### 5.2 先固定宿主边界，再接入六条指令

1. 从 `ILRuntime/HybridPatch/AssemblyInjector.cs` 和 `AssemblyInjector.Neo.cs` 核对接口实现、继承、泛型宿主、字段 ID 与静态委托注册。沿用原 ApplyPatch 安装流程。NEO 用宏切换签名，反射导入实际 AutoList 类型。删除逐字段生成访问方法的依赖。
2. 在 `PatchGenerator.cs`、`PatchGenerator.Neo.cs` 对照原宿主 Hash 分类。已有字段复用原 ID。宿主类新增实例字段使用扩展对象。所有已有宿主结构体拒绝新增实例字段，允许新增静态字段。核对 Injector 对有构造函数的结构体生成扩展对象的旧条件，避免改变原 StructStorage。
3. 从 `AssemblyPatch.Neo.cs` 的 BindNeoBody 追踪按名称查找逐字段访问器的调用点。将需特殊处理的宿主访问落实为编译器可识别的字段操作，安装端沿用已有映射。补丁方法体走标准 ILC，普通属性和方法按正常调用处理。
4. 在 `ILRuntime/Runtime/Intepreter/OpCodes/OpCodeREnum.cs`、编译器、CompactInstructions、校验、Harden 映射和 NEO 执行器逐项登记下表六种语义。下表用 CIL 名称说明来源，不指定新增枚举的拼写。

| 来源 | 语义 | 关键验收 |
| --- | --- | --- |
| ldfld | 读取实例字段 | 私有和继承字段 ID 正确，读值与宿主一致 |
| stfld | 写入实例字段 | 修改原对象，验证 Boxed 及嵌套值写回 |
| ldflda | 取得实例字段的托管引用 | 两个 ref 指向同一字段，交叉写入可见 |
| ldsfld | 读取静态字段 | 正确使用声明类型及已有静态委托 |
| stsfld | 写入静态字段 | 宿主可见，封闭泛型静态状态相互隔离 |
| ldsflda | 取得静态字段的托管引用 | 经 ref 调用修改后，静态字段读回一致 |

5. 对照 `ILIntepreter.Neo.References.cs` 核对取址、间接读写和嵌套值写回。宿主对象和 Boxed 走按 ID 分派的访问器。Inline 按字段名取得标识再查询 NEO Layout，接受 Legacy 改名限制。不得增加实例序号或改变 Hash 格式。普通字段热路径不检查 IPatchableType。
6. 按附录的宿主字段接口核对注入端与执行端。专用指令直接使用实例 Getter、Setter 或注册的静态委托，不生成普通调用及其 CallMap。取址复用 NEO 托管引用，实例保留宿主对象和字段 ID，静态保留声明类型和字段 ID。后续间接读写经对应访问器完成，嵌套值沿用父级写回机制。不额外注入取址方法，不用独立临时副本模拟多个指向同一字段的引用。

**完成条件**　重新注入宿主并生成配套补丁，执行既有安装入口。覆盖上表六种操作、混淆后的 ID 路径、Inline 原名路径、普通方法和属性、类新增字段、结构体新增实例字段失败与新增静态字段成功。普通 ILC 和补丁共用执行格式。

## 阶段 6　运行回归，交付证据

### 6.1 从仓库根目录逐项执行

开发期间每步只做最基础的验证。以下完整回归与 6.2 的完整性能矩阵留到最终验收。先核对脚本使用的 SDK、配置和夹具。每项保留完整输出，失败时先定位对应阶段。不得把未运行的配置计为通过。NativeSlots.ps1 使用 Windows x86、x64 两套 .NET 8 宿主，可以通过 -X86 和 -X64 指定路径。

```powershell
./ILRuntimeCompiler.Tests/Test.ps1
./ILRuntimeCompiler.Tests/Integration.ps1
./ILRuntimeCompiler.Tests/Symbols.ps1
./ILRuntimeCompiler.Tests/Regression.ps1
pwsh -NoProfile -File ILRuntimeCompiler.Tests/NativeSlots.ps1
```

| 检查组 | 对照方式与交付证据 |
| --- | --- |
| StackVM、RegisterVM | 各自使用 Legacy 编译器与对应客户端。检查原有方法体、调试及现有支持范围，不给 RegisterVM 增设补丁能力 |
| NEO JIT、ILC、AOT | 对同一组输入比对逐项 OUTCOME。保留 Release_Neo、Release_Neo_AOT 及适用 Debug 配置结果 |
| Harden 和调试 | 分配置运行保护、字符串、错误输入，以及普通模式的断点、单步、栈和异常行号 |
| HybridPatch | 用 ILRuntimeTestCLI 和 PrecompiledAssemblyTests 核对注入、安装、执行及新增边界 |
| 新增功能 | 将阶段 1 至 5 每项验收及附录“关键边界回归用例”映射到用例名或审查位置，单列未覆盖项 |
| 平台 | 记录实际架构。布局检查与真实 32 位运行分列，本轮未将 Unity 和实机 32 位测试另列为必跑项 |

### 6.2 性能对照

- 将同级 `ILRuntimePerf` 的完整矩阵放在最终验收，开发步骤不逐次运行。每次执行性能验收前先按当时的工程、脚本和用例发现结果列出全部套件、模式及输入组合，归档已有输出或使用独立副本。逐项核对计划与实际运行集合，单列漏测、跳过、失败及原因。历史 BattleInfo 单项数据仅作阶段记录。
- `../ILRuntimePerf/Run.ps1` 覆盖 BattleInfo 解析的 Native、LegacyNoJIT、LegacyJIT 和 Neo。保存 BattleResults.csv 与 BattleSummary.csv。另用配套编译器从同源 BattleHotfix.dll 生成 ILC，在相同宿主、绑定、分层编译配置、预热和采样次数下比较。记录版本、输入哈希、CLR 参考值、逐次耗时、分配、保留量、峰值工作集和私有字节。
- 微基准按 `ILRuntimeTestCLI/CompareHotfix.ps1` 和 `ILRuntimeTestCLI --benchmark` 发现并运行全部 HotfixPerformance 项目。核对 LegacyNoJIT、LegacyRegister、Neo 的用例集合，另覆盖配套 ILC 和适用 AOT 组合。逐项保存原始输出和 ns/op 对照，连同 ILRuntimePerf 的其余测试矩阵一起交付。
- 用阶段 1 归档的 TestCases.dll 重新生成 ILC，复测 HotfixPerformance.InstanceCall。按同一窗口报告中位数及原始样本，核实旧版约两倍的差距是否消失。即使两边耗时接近，也要检查两边都实际内联了 Counter.Increment。

- 同一输入、构建优化、保护选项和硬件下比较。不同调试及保护配置分开报告。旧 ILC 用旧编译器和旧运行时，新 ILC 用新编译器和新运行时，新 JIT 用同源 DLL。阶段 1 保存的旧 JIT 可辅助定位执行器变化。
- 文件大小按实际输入文件字节数计，并列明有无符号。加载窗口仅包含 LoadAssembly。冷调用在未预热的新域测量。Prewarm 另起同样初始状态，记录入口与递归选项。稳定执行使用相同调用序列及次数，报告总耗时和吞吐。
- 每个窗口记录分配字节，标明线程范围。加载后保留量与累计分配量分列。保持计时窗口外的环境准备一致，保留重复测量原始数据、样本数和汇总方式。未约定数值门槛，不能用单次耗时宣称零编译。

| 组别 | 文件 B | 加载 ms | 冷调用 ms | Prewarm ms | 各窗口分配 B | 加载后保留 B | 稳态调用/s |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 改造前 ILC | 待测 | 待测 | 待测 | 待测 | 待测 | 待测 | 待测 |
| 改造后 ILC | 待测 | 待测 | 待测 | 待测 | 待测 | 待测 | 待测 |
| NEO JIT | 待测 | 待测 | 待测 | 待测 | 待测 | 待测 | 待测 |

### 6.3 交付前审查清单

- [ ] 从 LoadAssembly、首次调用、Prewarm 三个入口追踪最终方法，列出实际经过的函数，确认未进入完整模板绑定、寄存器重命名或 Frame 重建。
- [ ] 追踪一个泛型方法和一个依赖 CLR 值类型的方法，列出推迟到运行时的具体计算以及依赖，确认未重跑完整后端。
- [ ] 检查 CallMap 不读取目标 CompiledFrame。检查 CLRBinding 特化没有重排指令。检查模块共享表执行读路径与实例共享边界。
- [ ] 记录回归总数、逐项差异、失败、忽略、待办、未运行项和原因，附性能原始数据、对照表和可复现命令。未确认原因的变化单列说明。
- [ ] 在交付说明中注明版本号未变、旧 NEO 产物需重建、调用方持有流、依赖加载顺序和宿主结构体新增字段限制。未经授权不提交仓库修改。

## 附录　已确认的行为约定

### 方法分类与布局

- 保留 CLR 值类型现有 StructStorage 判定，包括 Binder 对分类的影响。Inline 布局由 ILRuntime 生成。
- 按方法选择最终方法体或模板。模板中可确定的工作也必须在编译期完成。仅将依赖 CLR 值类型运行时布局或泛型实参的部分留到运行时，不能因为某个槽位未知就重跑整个方法的编译后端。
- 模板保留现有 Frame 槽位顺序。ILC 预计算确定的布局，写出未定部分的计算描述。运行时仅计算受影响的字节偏移与引用槽偏移，修正依赖它们的操作数。
- CallMap 的目标参数布局直接根据方法签名、调用约定和参数类型布局生成，不读取目标方法的 CompiledFrame。被调方法内部的动态局部变量不影响调用方的预编译。
- 泛型方法只保存定义模板。即使编译期已见 Identity<int>，也不额外保存专用方法体。调用方按封闭签名生成 CallMap，实例化时只绑定模板中仍依赖实参或动态布局的部分。

### 模块索引和执行指令

- 模块内共享索引由同一输入模块的 ILType 共享，包含方法、类型、字段和字符串四类数据。普通方法沿用文件中的方法索引，不回填全局方法索引。无需新增程序集间依赖表或运行时程序集管理抽象。
- 泛型实例绑定时，将依赖实参的调用目标按需追加到调用方所在模块的方法表，索引写入实例指令。共享模板保持不变，不为实例另建引用表。
- 调用方方法首次初始化时按需解析所用的方法引用，同一模块共享解析结果。解析目标引用不要求初始化目标方法体。
- LoadAssembly 只提前创建并注册本模块定义的类型。外部类型和封闭泛型类型按需解析，不依赖泛型上下文的引用沿用文件索引，共享 AppDomain 管理的 IType。依赖实参的类型在实例绑定时按需追加。类型引用初始化不另加锁。
- 布局已确定的字段沿用直接偏移寻址。编译期无法确定的 CLR 字段标识通过模块内字段表解析并共享，不回填到普通执行指令。
- ldstr 使用模块内字符串表，直接保存编译期索引。普通版不要求跨程序集的同值字符串具有相同对象身份。Harden 按记录解密并缓存，方法初始化时不提前解密字面量。
- NEO 运行时 JIT 同步迁移到模块内共享索引。JIT 动态分配索引，ILC 预分配固定索引，两者使用完全一致的最终执行格式和执行器。
- NEO 仅允许程序集内部内联。ILC 在离线编译时内联，JIT 在运行时编译时内联。跨程序集保留正常调用，完整预编译方法无需为内联保留中间指令。
- CLRBinding 不影响方法体分类。ILC 标记候选调用位置，首次初始化时仅将符合条件的 Opcode 替换为 Call_CLR_Bound 或 Callvirt_CLR_Bound，保持指令数量、Frame 和 CallMap 不变。晚注册不做额外处理，不重新扫描已初始化方法。

### 文件格式、流和平台语义

- 输入 Stream 由调用方管理并在 AppDomain 销毁时释放。按 FileStream 场景设计，元数据从流直接反序列化，不保留整份文件镜像。方法体段统一复制到程序集独立的连续缓冲区，不借用输入数组。通过偏移和长度定位，首次初始化时按需展开指令、Frame 和 CallMap。
- 最终 NEO 指令沿用 CompactInstructions 紧凑编码。方法首次初始化时解码为执行器使用的 OpCodeR 数组。
- Frame 和 CallMap 按方法独立紧凑编码，不建跨方法去重池。非负整数使用 7-bit 变长编码，有符号值使用 ZigZag 和变长编码，布尔值和可选项使用标志位，保留完整数值范围和空值语义。
- 模板展开时同步收集分支位置，使用同一份指令地址映射修正分支、leave、switch、异常区间、filter 入口与调试符号。不另存分支修正表。插入和删除数量相等时也要按实际位置变化修正。
- 同一份 NEO ILC 支持 32 位和 64 位。VM 内所有 IntPtr、UIntPtr 均按 8 字节存储和对齐，含结构体字段。32 位分别符号扩展和零扩展。独立 IntPtr、UIntPtr 的 sizeof、运算和原生指针访问遵循目标平台语义。int、uint 及普通引用的 Frame 索引保持 4 字节。
- 对 VM 内结构体执行 Unsafe 操作时，sizeof、指针步长及字段偏移均按 VM 布局计算。与外部原生布局不同的数据由使用者自行转换，ILRuntime 不生成自动转换或写回逻辑。
- Harden 方法体沿用混淆后的 Opcode，不额外加密。输入流按支持 Seek 的约定使用，Harden 先流式校验完整性，再定位回输入起点读取。无需预检查 CanSeek 或自定义异常，底层操作失败时直接传播原异常。两遍读取期间输入内容需保持一致。

### Legacy 与多程序集

- 完整预编译仅针对 NEO。Legacy RegisterVM 和 StackVM 保留独立 ILC 编译和运行能力，维持现有方法体格式和模板绑定流程，仅适配公共代码变化。
- 编译命令中列出的 DLL 构成本次热更程序集集合，每个输入都生成独立 ILC。同一 AppDomain 内相互引用的热更 DLL 一次传齐。未列出的依赖按宿主 CLR 处理，搜索目录只负责定位依赖。取消 --il-reference，不设仅参与解析的热更输入。
- 运行时保留逐个 LoadAssembly 的接口。调用方保证依赖程序集先加载，不增加批量加载接口，不支持循环引用。
- 使用者保证相互依赖的热更产物一致。沿用程序集身份解析，不新增依赖 MVID 或布局与签名兼容性校验。
- 直接替换 NEO 文件格式，版本号保持 ILRN v2，不保留旧格式读取逻辑。旧 ILC 和相关补丁须重新生成，版本号无法区分新旧产物。

### 调试、并发与预热

- ILC 编译期生成独立调试符号目录。加载时只读取目录。按需从原始流读取单条记录到可复用的临时缓冲区，仅在定位和读取时持有流锁，锁外解析并缓存结果。嵌套查询独立持有未解析完的记录。调试器按最终指令地址和模板地址映射定位源码，call-map 使用与执行器一致的模块内方法表。
- 同一模块的动态索引追加、去重和扩容共用一把写锁。已分配的索引不回收、不复用。依赖索引就绪后再发布完整 Frame，执行阶段直接读取数组，不加锁。
- 性能优先，沿用 Legacy 约定。方法首次初始化不新增方法锁，不保证同一实例并发首次初始化安全。调用方在并发执行前完成必要的 Prewarm。性能验收区分加载、预热、首次调用分配和预热后的吞吐。
- 保留 Prewarm API。非递归预热完成当前方法的初始化。递归时按依赖信息遍历可确定的 IL 方法、构造函数、方法指针目标和已封闭的泛型实例，以已访问集合去重。虚调用仅预热有方法体的声明目标，不主动枚举派生类、接口实现、反射或动态委托目标，不为开放泛型猜测实参。额外目标由使用者指定。
- 虚调用的 Opcode 和槽位在编译期能确定时直接写入。受宿主适配器或泛型实参影响的分派信息在方法首次初始化时特化，仅修正相关 Opcode 和槽位。执行时仍由实际接收者决定重写目标。

### 命令行

- NEO 命令行接受一个或多个 DLL 位置参数。-r 可重复指定 CLR 搜索目录。-o 仅适用于单目标，和统一输出目录 --out-dir 互斥。未指定输出时，各目标在原目录生成同名 .ilc。
- --debug 按 DLL 优先读取内嵌 PDB，否则读取同目录同名 PDB。--debug=指定路径 仅限单目标。--opcode-psk 和 --metadata-key 分别对整批产物使用相同的 Opcode 映射和元数据密钥。
- 重复程序集、输出路径冲突、循环依赖、批量指定 -o 或单独 PDB、调试符号缺失、Harden 与 --debug 同用均直接报错。

### 泛型共享与动态布局

- 泛型声明类型中的方法按实际依赖分类。同一方法定义在同一 AppDomain 内的各封闭类型实例若完全不依赖泛型上下文，则共享初始化后不可变的执行指令、布局和 CallMap。保留独立的 ILMethod 身份以及实例相关的调试信息和静态字段。
- 动态类型布局沿用 IType 的计算与缓存机制，包括嵌套、继承及跨模块依赖。ILC 仅记录实际依赖的布局信息。方法绑定时根据 IType 结果计算未定的 Frame 槽位、字段偏移和 CallMap，不另存类型布局计算程序。

### HybridPatch 与宿主字段

- 保留 Injector 已注入的 ApplyPatch 安装入口和现有宿主映射流程，不新增 PatchEntry 或另一套安装机制。
- NEO 复用 Legacy 的字段注入、ID 分派、继承和静态访问器注册路径。实例字段沿用 IPatchableType.ILRuntimeGetFieldValue 和 ILRuntimeSetFieldValue，静态字段沿用 ILRuntimeGetStaticFieldValue、ILRuntimeSetStaticFieldValue 和现有 PatchGetFieldDelegate、PatchSetFieldDelegate。通过 ENABLE_NEO_MODE 切换签名，不加 Neo 后缀。取消逐字段注入的 ___@Get_N 和 ___@Set_N，注入代码按字段 ID 直接访问私有字段，不依赖运行时字段名称。
- NEO 的 IPatchableType 和静态字段委托使用 AutoList 传递托管栈，与 NEO CLRBinding 一致。Injector 沿用现有反射导入机制，由使用者保证注入工具和宿主运行时的相关编译宏一致，不额外检查。Legacy 的 IList<object> 签名保持原样。
- 宿主字段访问允许由 NEO 执行器对接 IPatchableType 及静态访问委托。补丁代码无需接触解释器内部的 Frame 或托管栈。Injector 生成按 ID 分派的访问器，PatchGenerator 提供字段身份，安装入口保持不变。
- NEO 新增六个宿主字段专用 Opcode，分别处理实例和静态字段的读取、写入及取址。执行器提供 Frame 和托管栈，调用注入的通用访问器。托管引用后续读写须保持字段身份、ref 别名和嵌套值类型写回。普通字段读写不增加 IPatchableType 检查。
- 宿主结构体完全沿用 Legacy 分流。Inline 按字段名解析运行时字段标识，再查询 NEO Layout 偏移，接受 Legacy 的字段改名限制。Boxed 通过 IPatchableType 按原字段 ID 访问。保持宿主 Hash 格式，不记录实例序号，不要求混淆保序。注入不得改变原有 StructStorage 分类。
- NEO 下所有已有宿主结构体均禁止新增实例字段，Inline 和 Boxed 一致。PatchGenerator 发现时直接报错。允许新增静态字段，沿用补丁 ILType 存储。宿主类新增实例字段沿用 Legacy 的 ILRuntimeExtraFieldObject。

## 附录　施工细则与验证示例

以下细则将已确认的行为对应到现有源码。字段名、操作数编码用于定位现有实现。接口示例和测试类型用于说明数据流及验收边界。

### 编译与绑定的精确判定规则

#### CLRBinding 候选

对照 `RegisterVM/JITCompiler.cs` 中写入 `Call_CLR_Bound` 的分支。保留现有资格判断，按以下时机拆分。

1. 编译期筛选 `Call` 和 `Callvirt_CLR`。目标须为非委托 Invoke 的 CLR 方法（`!clr.IsDelegateInvoke`）。在异步临时结果归属确定后检查调用映射，以下四项须同时成立。

   ```csharp
   map.ManagedArgumentCount == 0 &&
   map.RedirectReceiverScratch.Size == 0 &&
   !map.TemporaryResult &&
   !map.ForwardResult
   ```

2. 对已确定的调用点，ILC 写入普通调用及符合条件的候选位置。模板只将依赖实参或动态布局的判断留到局部绑定。已排除的调用点不参与特化。
3. 首次初始化时，对已满足上述条件的候选只检查 `clr.RedirectionNeo != null`。已注册时将 `Call` 换为 `Call_CLR_Bound`，将 `Callvirt_CLR` 换为 `Callvirt_CLR_Bound`。未注册时保留原指令。此步骤只修改 Opcode，不重算映射或重排指令。

#### 虚调用

从 `AssemblyCompiler.cs` 的 `RequiresVirtualBinding` 追踪待绑定类型，在 `JITCompiler.NeoHelpers.cs` 核对各调用点的分派选择。

| 已知条件 | 指令 | 槽位处理 |
| --- | --- | --- |
| 已确定 IL 虚方法表槽位 | `Callvirt_IL` | 编码虚方法表槽位 |
| 已确定由 CLR 处理 | `Callvirt_CLR` | 保留 CLR 分派形式，可继续参与 CLRBinding 特化 |
| 接口调用或需根据接收者动态判断 | `Callvirt` | 接口内槽位已知时提前编码，执行时结合接收者的接口偏移分派 |

按现有 `EncodeCallvirtDispatch` 编码，`Operand4` 低 16 位为槽位，高 16 位为 `this` 参数偏移。首次初始化修正槽位时保留参数偏移。宿主适配器或泛型实参导致的未定项只影响相关调用点，不在初始化时固定实际接收者的重写方法。

#### 动态布局与泛型上下文

以跨模块结构体 `PlayerData { int Id; Vector3 Position; int HP; }` 为例。假设 `Position` 的 CLR 存储布局待定，`Id` 偏移已知。分别分析以下操作，不按整个类型统一降级。

| 使用方式 | 编译期确定 | 运行时待定 |
| --- | --- | --- |
| 经 `ref PlayerData` 读取 `Id` | 读取指令及字段偏移 | 此次读取无布局待定项 |
| 经 `ref PlayerData` 读取 `HP` | 整数读取指令 | 根据 IType 布局补齐受影响的字段偏移 |
| 按值传递 `PlayerData` | 已知的调用形式及映射部分 | 受布局影响的槽位大小、引用槽和 CallMap |
| 仅传递 `ref PlayerData` | 托管引用的传递方式 | 仅持有引用不会引入整个值的布局计算 |

同样区分 `Container<T>` 上三个非泛型方法。静态 `Add(int, int)` 只做整数加法，各封闭类型共享不可变执行数据。`GetValue()` 返回类型为 T 的实例字段，按实参绑定。`GetCount()` 读取当前封闭类型的静态 int 字段，延迟绑定字段身份，不能跨封闭类型共用静态状态。

### 执行数据及接口契约

#### 方法体读写对照

以 `RegisterVM/JITCompiler.cs` 的 `CompiledFrame` 为核对入口。下表列出应恢复的执行数据，不规定二进制字段排列顺序。

| 执行数据 | 写入及恢复要求 |
| --- | --- |
| `NeoExecuteBody` | CompactInstructions 编码，恢复为执行用的 `OpCodeR[]` |
| `LocalInfos`、`ParamInfos` | 按槽位保存字节偏移、引用偏移、大小、引用数及引用标记 |
| Frame 大小和返回值信息 | 保存已确定数值及返回位置，模板仅补齐受布局影响的部分 |
| `NeoCallParams` | 按调用点保存紧凑映射，保持指令到映射的对应关系，区分缺失项和零长度数组 |
| `NeoValueLayouts` | 用所属模块的类型索引标识布局依赖，经 IType 取得运行时布局 |
| `NeoExceptionHandlers` | 保存处理区间、filter 入口和适用的异常类型索引，类型索引按所属模块解析 |
| `SwitchTargets` | 保存各跳转表及目标，模板展开后与分支、异常区间和符号共用地址映射 |

#### 宿主字段接口参考

已确定沿用 Legacy 方法名，通过 `ENABLE_NEO_MODE` 切换签名，NEO 使用 `AutoList`。以下为讨论中的实例接口示例，参数形式参照 `AppDomain.cs` 的 `CLRFieldNeoGetterDelegate` 和 `CLRFieldNeoSetterDelegate`。逐参数声明以注入端、接口和执行端联调核对为准。

```csharp
#if ENABLE_NEO_MODE
unsafe void ILRuntimeGetFieldValue(
    int fieldIdx, ILIntepreter intp, byte* dst, int dstRefBase, AutoList mStack);

unsafe void ILRuntimeSetFieldValue(
    int fieldIdx, ILIntepreter intp, byte* src, AutoList mStack);
#endif
```

Getter 将字段值写到目标 Frame 地址 `dst`，用 `dstRefBase` 定位托管引用槽。Setter 从源 Frame 地址 `src` 读取。静态方法与 `PatchGetFieldDelegate`、`PatchSetFieldDelegate` 同步采用对应的地址和托管栈参数，沿用 `RegisterTypeStaticFieldAccessor` 注册。Legacy 分支保留原签名。

`DEBUG && !DISABLE_ILRUNTIME_DEBUG` 成立时，`AutoList` 为 `System.Collections.Generic.List<object>`，其余配置为 `ILRuntime.Other.UncheckedList<object>`。联调时核对 `ReflectionReferences.cs` 导入的实际签名，宏一致性仍由使用者负责。

### 关键边界回归用例

按阶段 6 记录输入、预期、实测和审查位置。编译产物及执行路径通过现有工具和代码审查核对，不新增运行时探针。

| 阶段 | 输入与操作 | 预期结果 |
| --- | --- | --- |
| 2、3、6 | Release_Neo 的 Integration.ps1 使用 `--check-inlining` 对照 InstanceCall、InstanceField、InterfaceCall、ComplexInstanceCall、Loop | 五个入口的指令对照通过。InstanceCall 的最终执行体包含字段写回且不再调用 Counter.Increment |
| 2 | 方法执行期间由嵌套调用触发索引扩容，返回后访问旧索引，再次进入方法 | 原数组仍可读取旧项，新入口可见已发布的新数组，重复注册复用索引 |
| 2、4 | 先非递归预热 A，再对已初始化的 A 递归预热。分别覆盖 JIT 已释放中间指令和 ILC 只有最终体的情况 | 仍能遍历 A 调用的 B 和封闭泛型目标，互递归可终止 |
| 3、5 | 跨模块分别执行上述四种 PlayerData 操作，比较 Inline 和 Boxed 布局 | 固定偏移不重算，后续字段和按值映射按实际布局修正，仅传引用不扩大绑定范围 |
| 3、4 | 对 `Container<int>`、`Container<float>` 调用上述三个方法，分别写入不同 Count | Add 共享执行数据，GetValue 按实参工作，GetCount 返回各自的值 |
| 4 | 覆盖已注册、未注册、晚注册、委托 Invoke，并分别使四项映射条件中一项不成立 | 只有首次初始化时全部符合条件的调用改用 Bound 指令，Frame 与 CallMap 保持一致 |
| 4 | 同一虚调用点传入不同派生对象，另测接口、CLR 及泛型待定槽位 | 调用实际重写目标，槽位修正不破坏 this 偏移 |
| 5 | 将 Caller 和 Library 交换命令行顺序编译，两次均先加载 Library | 均识别跨模块 IL 类型和方法，布局与执行结果一致 |
| 5 | 实例和静态字段分别传入 ref、out，同一字段同时作为两个 ref 参数，再修改嵌套结构体成员 | 别名在调用过程中立即互见，out 和嵌套修改写回原字段，封闭泛型静态字段彼此隔离 |
