# NEO 指针布局与模块方法表

在提交 85f5d4a5 之后的工作区验证。使用 Windows x64 上的 x86 和 x64 .NET 8 进程、Release_Neo、同一份 TestCases.dll。之前的 x86 DLL 在 NeoUnsafeNativeSlots 中报告 native integer VM struct size。

## 阶段 1.2

从仓库根目录运行 `pwsh -NoProfile -File ILRuntimeCompiler.Tests/NativeSlots.ps1`。脚本构建一次 DLL，分别在 x86 和 x64 进程编译 ILC，再在两种进程中运行 DLL 和两份 ILC。六组各 833 项、零失败、47 项忽略、4 项待办。排序后逐项 OUTCOME 相同。日志与产物保存在 ILRuntimeCompiler.Tests/bin/NativeSlots。

| 测试 | 预期与实测 |
| --- | --- |
| NeoUnsafeNativeSlots | 内层 24 B，外层 32 B。第二个元素相距 32 B，字段偏移 0、8、16、24。ref 写回 -7 与 0x80000001，按 64 位读取分别符号扩展与零扩展。两种原生整数数组均写回成功 |
| NeoUnsafeNativeWidth | 独立指针 sizeof 和原生数组步长在 x86 为 4 B、x64 为 8 B。写第一个元素未覆盖第二个元素。带前后 int、uint 参数返回的指针在 VM 中为 -9 |
| NeoUnsafeNativeClrLayout | CLR 宿主读到 19、23、-7、0x80000001。返回后 VM 内嵌套有符号与无符号字段按 64 位读取为 -11、0xffffffff |

本轮 CLRBinding 的 NEO 原生整数参数读取和返回值写入改为 8 B。已有使用这些参数或返回值的生成绑定需要重新生成后用于 x86。原生内存读写仍按平台宽度。

两份 ILC 均为 647415 B。二进制对照有 14 个字节不同，对应 9 个类型的实例大小、静态区大小和字段偏移。例如 NeoStep13BClrFieldLayout 的 WithReference 内含 CLR string 引用，Tail 偏移在 x64 为 32、x86 为 24。当时的模板在加载后按目标环境重建这些布局。

**阶段 3 修订复测**　CLR 结构体内的引用和 Boxed 字段都保存 4 字节托管栈索引。改用 4 字节对齐后，用 NativeSlots.ps1 重新编译同一份 TestCases.dll。两个架构各生成 650210 B，SHA-256 均为 `0BF59F25CC2426DA19AD9BDEAC5C935FD909B75E3582C8C00A313B8460F16EF9`。六组各 833 项，0 失败、47 忽略、4 待办，OUTCOME 一致。此时文件仍使用旧版寄存器模板，阶段 4 切换读写后需复测。

## 阶段 2.1 与 2.2 的方法索引部分

| 位置 | 操作数及处理 |
| --- | --- |
| AppDomain.InitializeFromModule、AssemblyPatch.InitializeTypes、ILType.MakeGenericInstance | 每个输入模块或补丁共享一张 NeoModuleIndices 表，封闭类型继承定义所在表 |
| JITCompiler.BindFrame | Call、Callvirt 及其 IL、CLR、Bound 形式、Newobj、EventAdd、EventRemove、Ldftn、Ldvirtftn、方法 Ldtoken 使用 Operand2。寄存器体保留令牌，执行体改为调用方模块的索引。0 仍表示忽略调用 |
| ILIntepreter.ExecuteNeo、OpCodeR、DebuggerInspection.CallMap | 以所属 ILMethod 读取模块方法表。进入被调方法后重新读取其模块的数组，写入扩容不影响已进入的调用 |

Integration.ps1 的 --cross 覆盖 DLL 与 ILC 四种组合。Caller 的槽位 1 指向 Child.Sum，Minimal 的槽位 1 指向 Child.Add。AcrossGrowth 在两次 Sum 之间调用 Grow，注册八个不同的 One<T> 实例，验证扩容、旧数组可读、索引复用和重复调用。

以上为 c79dacb0 的阶段记录。后续实现见下节。

## 阶段 2 模块索引与预热

同一模块的类型和封闭实例共享 NeoModuleIndices。加载时为文件引用预留槽位，首次绑定使用原始文件索引。JIT 和依赖调用方泛型实参的引用按需追加。忽略调用保留在方法固定区之后，DLL 中为 0，ILC 中为 MethodReferences.Length。模板展开和删除 Push 时同步移动指令对应的文件索引。寄存器体仍用于优化和内联，BindFrame 在执行副本上完成以下转换。

| 指令 | 绑定前 | 执行时 |
| --- | --- | --- |
| Call、Callvirt 及 IL、CLR、Bound 变体，Newobj、EventAdd、EventRemove、Ldftn、Ldvirtftn、方法 Ldtoken | Operand2 方法令牌 | Operand2 调用方方法索引。调用映射编号仍在 Operand。调试器与执行器读取同一方法表 |
| Box、Unbox 及变体、Isinst、Castclass、Newarr、Initobj、Ldobj、Stobj、Cpobj | Operand 类型令牌 | Operand 类型索引。值布局编号仍属于当前 Frame |
| EnterCatch、类型 Ldtoken、字段 Ldtoken | Operand2 异常或目标类型令牌，字段所有者在 Operand3 | 前两者用 Operand2 类型索引。字段所有者移到 Operand4 类型索引，Operand2 保留静态字段编号 |
| Ldfld、Stfld | Operand3 所属类型令牌和 Operand2 CLR 字段标识 | Operand2 字段索引，Operand3 清零。专用数值、引用和值类型指令继续使用直接偏移 |
| Ldflda | Operand4 接收者类型令牌，Operand2 字段标识或偏移 | Operand 所有者类型索引。Operand2 仅对非内联 CLR 字段改用字段索引 |
| Ldsfld、Stsfld | Operand2 所有者令牌，Operand3 字段标识或组合偏移 | Operand2 类型索引。Operand3 为 CLR 字段索引或原 IL 偏移。Stsfld 的 Operand 保留来源引用偏移 |
| Ldsflda | Operand 字段类型令牌，Operand3 所有者令牌，Operand2 字段标识或偏移 | 两个类型令牌原位改为类型索引。Operand2 为 CLR 字段索引或 IL 偏移 |
| Ldstr | DLL 字面量或文件字符串编号 | Operand2 模块字符串索引。Harden 首次取值时按记录解密 |

ExecuteNeo 每次进入方法取得方法、类型和字段数组快照。扩容复制并发布新数组，旧快照继续有效。普通字符串直接读数组，受保护字符串沿用首次解密同步。新增的模块写锁只用于绑定和追加，执行路径没有增加索引读锁。JIT 和模板均在索引与依赖就绪后发布 Frame。

非递归预热只初始化当前执行体，内联候选只需提供寄存器指令。递归预热从 NeoDependencies 取得调用、构造和方法指针目标，用已访问集合终止互递归。虚方法只预热声明目标，实际调用时再分派。方法 Ldtoken 不产生调用依赖。

普通 --cross 的四种 DLL/ILC 组合通过，覆盖固定槽位、Unit<T> 动态扩容、跨模块异常、泛型字段隔离、中间指令释放后递归预热、封闭方法指针和虚委托。五个内联结构对照方法差异为零。Harden AOT 的跨模块检查在内联候选改动前通过。阶段 4 仍须验证新格式最终执行体，详见实施计划的跨阶段待验收项。

## 本轮回归与性能

Test.ps1、Integration.ps1、Regression.ps1、Symbols.ps1 在方法表迁移后全部通过。NEO 普通和 Harden 的 ILC、AOT 以及 DLL 组各 833 项，DLL 加补丁 912 项，零失败。原始日志在 ILRuntimeCompiler.Tests/bin/NativeSlots。

ILRuntimePerf 副本位于 F:/SVN/ILRuntimePerf-NativeSlots-85f5d4a5。标准四组均通过。沿用内联复测的补测宿主，Neo DLL 与 ILC 分别解析 10 次，结果均与 CLR 一致。以下为同一轮 Neo.log 与 NeoILC.log 的汇总。单轮耗时只用于记录。

| 输入 | 总耗时 ms | 每次分配 B | 持有 10 份结果的保留量 B | 峰值工作集 B | 私有字节 B |
| --- | ---: | ---: | ---: | ---: | ---: |
| DLL | 325.084 | 10414640 | 99949360 | 80281600 | 54001664 |
| ILC | 322.668 | 10414640 | 99949360 | 94134272 | 60051456 |
