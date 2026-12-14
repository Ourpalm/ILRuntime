# InvocationContext 的 ref/out 参数交接

2026-12-14 · 本轮基于 `0921c4e0`

本轮保留 Neo 的 handle 机制，补齐泛型引用参数和 CrossBinding 生成逻辑。**是否恢复 Legacy 调用方式、是否提前分配引用参数区，尚未决定。** 本轮没有实施预分配方案，也没有删除已有公开接口。

## 历史与证据

| 提交 | 可以确认的事实 |
| --- | --- |
| `e1d828aa` | Legacy 引入 `PushReference(int index)`，按 `ebp + index` 引用已压栈的位置。 |
| `15a05eed`、`cff6dcba` | Step 12 引入 InvocationFrame，Step 12b 实现引用槽和间接读写。 |
| `202c2dcb`、`e0ac0f4f` | Step 13、13b 完善 CLR 值类型、泛型读写与嵌套值类型。 |
| `6871719a` | Step 13c 同时提交了基于参数索引的设计文档和基于 handle 的实现。代码引入 `PutRefInt32/64`、`ReadRefInt32/64`、`refArgCursor` 和延迟启动 Frame。 |
| `99902c9e` | Step 19 更新原交接文档的测试记录，§2.1 仍描述参数索引方案。 |
| `0921c4e0` | CrossBinding 生成器对 int、long 使用 Neo handle，其余类型仍生成 Legacy 形式。 |

[原规格](spec.md#L118)要求保留公开签名，[伪代码](spec.md#L81)用 `ParamInfos[index].Offset` 寻址。[任务记录](tasks.md#L33)和[检查表](checklist.md#L13)也按此方案标记完成。复查时以 `git show 6871719a:ILRuntime/Runtime/Enviorment/InvocationContext.cs` 和同次提交的 `ILIntepreter.InvocationFrame.cs` 为准。

代码注释明确说明，嵌套调用从 `frameBase + TotalStructSize` 开始使用下一段内存。临时值如果放在 Frame 末尾且未计入布局，就可能被覆盖。将其放在 Frame 之前可以保证整个调用期间地址稳定。未找到独立的设计变更记录或当时触发改动的失败现场，无法确定这一风险是否是引入公开 handle 的唯一原因。

## 三种调用方式

以下均调用静态方法 `Increment(ref int x)`，初值 41，预期读回 42。每段使用独立的 InvocationContext。

```csharp
// Legacy，0 是调用者先压入的临时值索引
ctx.PushInteger(41);
ctx.PushReference(0);
ctx.Invoke();
int result = ctx.ReadInteger(0);
```

```csharp
// Step 13c Neo，handle 是相对于 StackBase 的字节偏移
int handle = ctx.PutRefInt32(41);
ctx.PushReference(handle);
ctx.Invoke();
int result = ctx.ReadRefInt32(handle);
```

```csharp
// 本轮 Neo，0 是目标方法的形参序号，不计 this
var handle = ctx.PutRef(0, 41);
ctx.PushReference(handle);
ctx.Invoke();
int result = ctx.ReadRef(handle);
```

单个 int 的第一个 handle 恰好也是 0，不能据此认定两种整数参数语义相同。Legacy 的索引可以指向临时值。JIT 的 `ParamInfos` 仅包含形参和可选的 this。上述静态方法只有一个 8 字节引用槽，无法再把该槽同时用作被引用的 int 和指向它的地址。这是原规格示例缺少的布局信息。

## 当前实现

- [InvocationContext.cs](../../../ILRuntime/Runtime/Enviorment/InvocationContext.cs) 的 `PutRef<T>` 根据形参元素类型取得布局。基本类型和枚举在栈前缀按对齐要求分配，其他类型使用 `NeoValueOwner` 保存字节和托管引用，并在 Frame 启动前加入托管栈。后者有堆分配，尚未做性能测量。
- 先分配全部引用参数，再推入 this 和实际参数。首次 Push 或 Invoke 会固定 Frame 起点，之后调用 PutRef 会抛异常。栈前缀长度向上对齐到 8 字节。
- `Reference<T>` 保存 owner 索引、偏移和类型。`PushReference<T>` 写入 8 字节引用槽，栈地址编码为 `(-1, 相对 StackBase 的偏移)`，托管对象编码为 `(托管栈索引, 对象内偏移)`。调用结束后在 Dispose 前用 `ReadRef<T>` 读回，Dispose 释放本次调用持有的引用。
- [CrossBindingCodeGenerator.cs](../../../ILRuntime/Runtime/Enviorment/CrossBindingCodeGenerator.cs) 使用形参的 `Position` 分配 handle，按声明顺序推入参数并读回。生成器目前为每个 byref 形参独立分配，尚未验证同一变量传给多个形参时的别名语义。

## 后续方案与验证

建议先验证预计算布局的可行性。可在编译时按 byref 元素类型计算临时区的大小、对齐和托管引用数量，独立于被调用方法的 `ParamInfos`。仅外部调用需要这段临时区。BeginInvoke 可一次性预留空间，内部仍使用现有引用槽编码。是否向调用者暴露 handle 可以单独决定。

主要待决问题是 Legacy 调用者能否自由决定临时值数量和顺序。例如 `Foo(ref x, ref x)` 可以只压入一个值，再两次调用 `PushReference(0)`。若按形参数量把前两次 Push 都当作临时值，就会误判参数边界。若要求完整兼容，需测试共享引用、混合普通参数、实例方法以及不同对齐，必要时延迟确定边界。若只约定生成器固定顺序，应明确手写调用者的兼容范围。

后续测试还应覆盖嵌套调用后写回、异常退出后复用解释器，以及多播委托切换。当前 `AdvanceDelegate` 只检查 `refArgCursor` 判断引用参数，单独使用托管 owner 时游标仍可能为零，需结合委托入口核查可达性。

本轮回归入口为 [NeoStep13cTest.cs](../../../TestCases/NeoStep13cTest.cs) 和 [NeoStep13cCLRHost.cs](../../../ILRuntimeTestBase/TestFramework/NeoStep13cCLRHost.cs)。重点复跑 `NeoStep13cPushReferenceIncrement`、`GeneratedMixedAdapter`、`MixedReferences` 和 `GenericStructBoundary`。Debug_Neo、Release_Neo 均运行 694 个用例，排除 14 个 HybridPatch 后仍有 3 个既有失败（DelegateTest24、ReflectionTest08、ReflectionTest17）。Legacy Debug 的 NeoStep13cTest 分组 14 个通过，全量在 `NeoStep14FinallyNestedFinally` 超时，修改前的 `0921c4e0` 可单独复现。
