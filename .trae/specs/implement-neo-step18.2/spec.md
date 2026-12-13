# Step 18.2 · Neo 语言基础值类型设施

## 目标与范围

为 C# 语法引入的值类型和 `Span<T>` 这类基础设施类型建立可复用的 Neo 表达方式。值尽可能直接存在 Neo 的字节区和托管引用区，引用字段可以持有 CLR 对象。真实 CLR 签名确实需要宿主值时，在既有互操作边界按签名处理。

以当前 [Step 18.1 Nullable 实现](../implement-neo-step18.1/spec.md) 为行为和性能基线。18.2 的交付通过 Nullable 迁移验收。编译器生成的 async 状态机、`ValueTask`、`foreach` 的 struct enumerator 和 Span 用于检查公共设施的边界。它们的成员语义、专用绑定、挂起恢复和具体接口适配分别由后续步骤交付。任意 CLR 泛型值类型与任意 CLR 方法体的 Neo 执行不在本步范围内。

Nullable 和普通内联 IL struct 在 Neo 自有存储中共用赋值、`initobj`、`ldobj`、`stobj`、`cpobj`、参数和返回值搬运。实际 CLR 存储继续使用既有封送路径。本步验证自然对齐布局。

## 闭合值布局与搬运

- 沿用 `IType`、`CLRType`、`IMethod`、`CLRMethod` 和 `ILRuntimeWrapperType` 的现有身份。Neo 在泛型参数解析后按需取得内部布局。纯 Neo 的 `Nullable<ILStruct>` 仍可在无需创建对应闭合 CLR 类型的情况下执行。
- 公共布局描述值的大小、对齐、托管引用槽及搬运时需要重定位的引用位置，复用现有 IL 字段布局、CLR `StructStorage` 和 `StackSlotInfo`。Nullable 自身提供 `HasValue`、payload 类型和偏移。空值语义、默认值、装箱规则和具体 API 行为归 Nullable。
- 清零、按值复制和跨帧搬运使用共同的布局信息。搬运时同步处理值字节与根引用，并更新依赖引用区基址的索引。复用已有 boxed payload 的按值复制语义，保证副本间的独立性。原有标量和可直接复制的值保留直接路径。
- Nullable 的构造结果、赋值、参数、返回值和地址读写通过这些公共操作完成。`initobj`、`ldobj`、`stobj`、`cpobj` 等操作保留各自的指令语义。

## 临时槽、地址与生存期

- 沿用现有 8 字节 Ref Slot ABI。`newobj` 的临时结果、比较器的临时 `this` 和帧内拆箱值复用临时槽分配与地址定位。构造结果仍按既有顺序在成功后提交。
- 用通用的存储拥有者表示可独立存放的值。字段访问和间接读写按拥有者及其存储位置定位数据。移除 Nullable 拆箱的专用返回搬运路径。
- `unbox.any` 直接产生 Nullable 值。原始 `unbox` 返回指向物化值的托管指针。验收覆盖 ECMA-335 §III.1.8.1.2.2 允许的用法，包括作为 `ldobj` 的地址、`cpobj` 的源或实例调用接收者。CIL 验证器和普通 struct 的原始 `unbox` 箱内地址语义属于独立工作。
- lowering 仅做方法内分析。可以证明旧地址在槽复用前失效时使用帧内槽，同时存活的物化值有独立存储。普通帧内借用受原拥有者生存期约束，byref-like 值不能依靠堆搬运延长生存期。

## 调用与互操作

- 调用公共层接收已解析的方法目标与 `ref this`，支持原位调用和类型化参数、结果搬运。复用已有的 `constrained.` 解析。具体接口的目标解析扩展、显式接口适配与真实宿主回调由相应功能步骤处理。
- 保持现有 Neo redirection ABI。每个 Nullable 成员分别绑定专用入口，实现在 `CLRRedirections.cs`。共享帧、地址和调用机制放在公共层，单一入口的业务实现留在 redirection。Nullable 比较在绑定时选用类型化路径，沿用现有确实需要 `object` 的分支与宿主回退。
- 迁移沿用 18.1 的互操作范围和诊断。Nullable 字段与数组元素、`List<T?>` 等复合 CLR 签名、宿主 `ref T?` / `out T?` / ref return 和 CLR 反射枚举逻辑 Nullable 成员继续单独验收。Legacy 沿用现有路径。

## 指令与性能

以执行性能为首要标准。lowering 尽量预先解析布局、目标位置与存储方式，保留热路径中的直接偏移访问。`Move_Nullable` 和 `Unbox_NullableFrame` 可以保留专用物理编码，同时复用公共布局、槽位或地址设施。是否合并物理指令依据实测吞吐和分配决定，指令数量不作为验收指标。

## 验收

1. Nullable 和普通 IL struct 的 Neo 值搬运通过公共层执行。Nullable 保有自身的值语义和成员实现。原位调用和临时存储沿用现有公有类型及方法抽象。
2. 覆盖 `newobj` 与直接 `.ctor`、空值和有值 `0`、比较和相等、跨帧复制及 `ref` 写回、带嵌套引用的 IL struct payload、boxed CLR payload 的副本独立性、装箱与拆箱、真实 CLR 按值边界。原始 `unbox` 验证符合 ECMA-335 的读取、合法重叠生存期与槽位复用。以 blittable Nullable 的类型化读取验证跨帧对齐。
3. 用同等配置对比迁移前后的 Release 分配与吞吐。重点检查比较、帧内拆箱、跨帧复制和含引用 payload。原本无需额外分配的快路径不得新增逐操作分配。若共同实现或物理编码合并导致热路径回退，保留或恢复专用快路径并共用其下层设施。
4. 复用现有测试工程与宿主方法，优先使用 C# 编译器生成的用例。只有 C# 无法表达而验收确实依赖的原始 IL 语义，例如原始 `unbox` 地址，才使用最小 IL 用例。沿用 18.1 的 Debug/Release Neo、Neo `netstandard2.1` 编译和 Legacy 回归，Unity Mono/IL2CPP 验证按实际运行结果记录。

## 后续使用场景

| 场景 | 拟复用的公共设施 | 后续步骤处理的内容 |
| --- | --- | --- |
| async 状态机 | 泛型字段布局、原位 `MoveNext`、字段搬运和存储生存期 | builder、awaiter、continuation、挂起与恢复 |
| `ValueTask` / `ValueTask<T>` | 值布局、类型化结果和 CLR 边界 | 同步结果、`Task`、`IValueTaskSource` 与 token 的具体语义 |
| `foreach` 的 struct enumerator | 值布局、原位接收者、类型化调用 | 具体枚举器与 CLR 接口分派和适配。C# `yield return` 的 class 状态机另行考虑 |
| `Span<T>` / `ReadOnlySpan<T>` | Ref Slot、拥有者和借用生存期 | 区间、元素访问、只读传播及具体来源支持 |

闭合共享布局由所属域内的 ILType 或 CLRType 实例持有，通过 IType.NeoValueLayout 访问。对含引用的值，在复制字节和托管根之后，使用布局中展平的字段字节偏移和引用槽偏移修补目标绝对索引。

## 验证记录

- 默认配置下 Debug Neo、Release Neo 的 `NeoStep` 各通过 164 项。Legacy Debug 的 `Test05` 寄存器和栈模式各通过 32 项。Neo `netstandard2.1` 构建通过。Unity Mono 与 IL2CPP 未运行。
- 额外对测试程序集强制启用 C# 优化时，Step 10 的 `NeoStep10TestObjectDispatchForILAndCLR` 栈溢出。基线 `f986b7fb` 同样复现。
- 性能对比使用 .NET 8 和相同的 Release Neo 优化配置。每组预热后以 40 万次解释执行为一个样本，交替测量基线和当前版本并取中位数。五组测试均无额外的逐操作分配。

| 用例 | `f986b7fb` ns/op | 当前 ns/op |
| --- | ---: | ---: |
| 标量 Nullable 比较 | 47.04 | 44.13 |
| boxed CLR payload 比较 | 32.35 | 30.41 |
| 循环内原始 `unbox` 后接 `ldobj` | 65.19 | 58.57 |
| 跨帧 Nullable 复制 | 89.60 | 89.53 |
| 含引用 IL payload 搬运 | 177.54 | 121.75 |
