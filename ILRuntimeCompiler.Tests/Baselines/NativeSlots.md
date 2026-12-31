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

两份 ILC 均为 647415 B。二进制对照有 14 个字节不同，对应 9 个类型的实例大小、静态区大小和字段偏移。例如 NeoStep13BClrFieldLayout 的 WithReference 内含 CLR string 引用，Tail 偏移在 x64 为 32、x86 为 24。当前模板加载运行会按目标环境重建这些布局。阶段 3 应继续按动态 CLR 布局处理这些位置，不可直接固化生产端偏移。

## 阶段 2.1 与 2.2 的方法索引部分

| 位置 | 操作数及处理 |
| --- | --- |
| AppDomain.InitializeFromModule、AssemblyPatch.InitializeTypes、ILType.MakeGenericInstance | 每个输入模块或补丁共享一张 NeoModuleIndices 表，封闭类型继承定义所在表 |
| JITCompiler.BindFrame | Call、Callvirt 及其 IL、CLR、Bound 形式、Newobj、EventAdd、EventRemove、Ldftn、Ldvirtftn、方法 Ldtoken 使用 Operand2。寄存器体保留令牌，执行体改为调用方模块的索引。0 仍表示忽略调用 |
| ILIntepreter.ExecuteNeo、OpCodeR、DebuggerInspection.CallMap | 以所属 ILMethod 读取模块方法表。进入被调方法后重新读取其模块的数组，写入扩容不影响已进入的调用 |

Integration.ps1 的 --cross 覆盖 DLL 与 ILC 四种组合。Caller 的槽位 1 指向 Child.Sum，Minimal 的槽位 1 指向 Child.Add。AcrossGrowth 在两次 Sum 之间调用 Grow，注册八个不同的 One<T> 实例，验证扩容、旧数组可读、索引复用和重复调用。

当前 ILC 仍经旧模板绑定路径注册动态方法索引。文件固定索引、类型、字段、字符串索引和递归预热尚未迁移。最终验收仍需重跑 ILRuntimePerf。

## 本轮回归与性能

Test.ps1、Integration.ps1、Regression.ps1、Symbols.ps1 在方法表迁移后全部通过。NEO 普通和 Harden 的 ILC、AOT 以及 DLL 组各 833 项，DLL 加补丁 912 项，零失败。原始日志在 ILRuntimeCompiler.Tests/bin/NativeSlots。

ILRuntimePerf 副本位于 F:/SVN/ILRuntimePerf-NativeSlots-85f5d4a5。标准四组均通过。沿用内联复测的补测宿主，Neo DLL 与 ILC 分别解析 10 次，结果均与 CLR 一致。以下为同一轮 Neo.log 与 NeoILC.log 的汇总。单轮耗时只用于记录。

| 输入 | 总耗时 ms | 每次分配 B | 持有 10 份结果的保留量 B | 峰值工作集 B | 私有字节 B |
| --- | ---: | ---: | ---: | ---: | ---: |
| DLL | 325.084 | 10414640 | 99949360 | 80281600 | 54001664 |
| ILC | 322.668 | 10414640 | 99949360 | 94134272 | 60051456 |
