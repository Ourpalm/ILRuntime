# Step 20 · Neo 原生接口调用和宿主异步库

## 代码边界

- `Runtime/Async` 负责 Builder 方法签名匹配、状态机表示、挂起与恢复、编译器临时值分析。宿主执行原有 Builder、awaiter 和完成源。系统 Task、ValueTask 与测试宿主自定义异步类型走同一机制。
- 标准枚举、释放、异步状态机、awaiter 通知、ValueTask 完成源和比较接口由运行时识别。热更实现通过 IL 方法表分派，只有 CLR 签名要求接口时才按需创建桥接实例。自定义闭合 CLR 接口仍可在加载实现之前使用 `AppDomain.RegisterCLRInterface(typeof(...))` 登记 IL 内分派。登记不提供 CLR 代理。`INeoCursor<int>` 是自定义接口对照组。
- 复用 Step 18.2 的 `NeoValueLayout`、`NeoValueOwner`、`CopyNeoValue`、Ref Slot 和 `InvocationFrame`。struct 首次挂起时转移状态机，Builder 保持同一箱内引用，每次挂起都解除已保存临时值与解释器缓存的关联。class 使用已有 IL 实例。宿主 Start 同步调用 MoveNext，挂起时由 Await 调用接收可跨帧保存的表示。
- 生成的 Binding 对可寻址接收者原位调用。需要反射读写的 CLR 字段和布局不兼容的 Inline 值沿用封送与写回。未加载生成代码的 .NET 运行时可在方法绑定时创建强类型 Builder 委托。常规 CLI 保留 Legacy 的历史 Binding，Neo 排除其中返回默认 awaiter 或遗漏值类型结果的旧版本。

## 域隔离

ILType 与 CLRType 各自持有 IType.NeoValueLayout，ILType 按需缓存 AsyncTargets。数组不再登记实例与类型的映射。JIT 预解析带元素类型的数组指令，复用 CompiledFrame.NeoValueLayouts。IL 引用数组不检查不同 IL 类之间的协变存储，CLR 存储限制仍然有效。IL 值数组的元素引用直接指向预分配实例，整值覆盖保留实例身份。

验证工程在两个域中加载同一份程序集，检查 IL 和 CLR 布局在域内复用且跨域独立，分别写入各自的静态 struct 数组并挂起。先恢复并释放第二个域，再恢复第一个域，检查结果分别为 22 和 11。

## 验证

.NET 8 Debug_Neo 与 Release_Neo 的默认测试程序集各通过 196/196 个 NeoStep 用例。强制优化后的 Step 16 各通过 17/17，Step 20 各通过 13/13。数组引用身份用例同时验证优化后的 beq 和 bne.un 按对象身份比较。Legacy Debug 的 Test05 寄存器与栈模式各通过 32/32。Neo netstandard2.1 两种配置均编译通过。

独立测试在 Release_Neo 下编译生成的 Binding，使用启用 Optimize 的测试程序集，预热 1,000 次后用 GC.GetAllocatedBytesForCurrentThread 计量 10,000 次调用。入口返回 void，并在测试内部消费结果。反射调用和 Debug class 状态机不适用这些分配数字。

| 测试 | 每次调用的分配 |
| --- | ---: |
| 同步 ValueTask<int> 等待已完成 Task | 0 B |
| 同步 Task<int> 返回 42 | 72 B |
| 原生 CLR Task<int> 返回 42 | 72 B |
| 受约束 IL struct | 0 B |
| 受约束 CLR struct | 48 B |
| CLR 计数器短循环 / 100 次循环 | 48 B / 48 B |

### 复现

从仓库根目录执行。生成器仅写入本验证工程的 Generated 目录。

```powershell
dotnet build ILRuntimeTestCLI -c Release_Neo -f net8.0
dotnet build TestCases -c Debug_Neo
Push-Location .trae/specs/implement-neo-step20
dotnet build Fixture -c Release
dotnet run -c Release -p:GenerateBindings=true -- generate
dotnet run -c Release -- run
dotnet run -c Release -- values
Pop-Location
```

`values` 计量 Step 18.2 现有完整测试入口，包括测试对象和数组分配。自然对齐及跨帧 Nullable 复制为 0 B，含引用值复制为 592 B，boxed payload 副本为 216 B。这与 Step 18.2 单项微基准的计量范围不同，未做同版本前后吞吐对比。

## 原 Step 20 验证边界

已验证宿主 struct Builder、安全和非安全 awaiter 注册、同步及异步异常、取消、跨线程、嵌套、并发、重复挂起。完整迭代器、热更 awaiter、异步迭代器和 async void 不在本轮验收范围。Unity Mono 和 IL2CPP 未实测。强制优化仅运行专项测试，Step 18.2 已记录全量强制优化时 Step 10 的基线问题。

## 后续补全与回归

本轮删除带模式名的旧公开转发入口。旧调用方需要改用 `RegisterCLRInterface` 并重新编译。内部 `SupportsILInterfaceDispatch` 供类型加载、虚表构建、JIT 和优化器共用。标准接口用例不预注册 IDisposable 适配器，Legacy 仍使用原注册。

- 同步迭代器验证手写 struct、装箱、泛型协变、重复枚举、提前退出、异常清理和 CLR 枚举。编译器生成的 fault 仅在异常展开时执行。
- 异步迭代器沿用宿主 Builder 和完成源，覆盖挂起、恢复、提前释放和取消。生成绑定与运行时绑定使用相同的热更 awaiter 读写规则，覆盖安全和非安全注册。
- Nullable 一维数组复用真实 CLR 数组。支持有 CLR 映射的底层类型。热更 struct 无法充当 CLR Nullable 的值类型实参，继续抛出明确异常。数组测试覆盖别名、ref 写回、含引用结构体、窄整数、枚举、越界和跨界身份。
- 元组按逻辑字段布局复制。验证热更 struct 的副本、嵌套、八元以上及相等性。Index 和 Range 的常用操作调用强类型宿主 API。Span 测试覆盖数组和字符串借用、切片、索引、跨帧返回、枚举、重叠复制和清空。未覆盖任意指针来源或全部 Span API。

### 本地复现结果

在仓库根目录执行以下 PowerShell。TestCases 的两个 Neo 配置分别输出到 Debug 和 Release，补丁使用 Patched_Neo。

```powershell
foreach ($name in 'Debug', 'Release') {
    $config = "${name}_Neo"
    dotnet build ILRuntimeTestCLI -c $config
    dotnet build TestCases -c $config
    dotnet "ILRuntimeTestCLI/bin/$config/net8.0/ILRuntimeTestCLI.dll" "TestCases/bin/$name/netstandard2.1/TestCases.dll" HotfixAOT/Patched_Neo/HotfixAOT.patch true
}
```

本地 .NET 8 的 Debug_Neo 和 Release_Neo 各报告 862 项、0 失败、47 忽略、6 待办。Legacy 全量在 NeoStep14FinallyNestedFinally 超时，既有记录见 [Step 13c](../implement-neo-step13c/invocation-context-handoff.md)。Legacy 两种配置分别复跑 Test05、TestIs、InheritanceTest、ArrayTest、NeoStep13cTest 共 94 项，均只有 ClrTypeArrayIdentity 失败。单独构建未修改的 02290c8f Release 可复现同一失败。

按上方独立验证工程命令运行。预热 1000 次后，在当前线程计量 10000 次调用。一次和两次挂起用例各创建两个完成源，第一次挂起用例在调用前完成第二个源。结果包含测试驱动自身的分配。

| 用例 | Neo 每次调用 | 宿主对照 |
| --- | ---: | ---: |
| 同步 ValueTask<int> | 0 B | 未单独计量 |
| 同步 Task<int> 返回 42 | 72 B | 72 B |
| 一次挂起 | 600 B | 304 B |
| 两次挂起 | 696 B | 304 B |
| 热更 struct awaiter | 496 B | 未单独计量 |
| 复用 int?[]，读写一次或循环 100 次 | 0 B | 未单独计量 |

同步结果不能代表实际挂起。为保持跨帧数据和回调寿命，仍有额外分配。两次挂起比一次多 96 B，尚未把差额逐项归因。Unity Mono 和 IL2CPP 未实测，尤其需验证泛型桥接类型的 AOT 可用性。
