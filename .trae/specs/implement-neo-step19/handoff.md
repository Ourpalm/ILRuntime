# ILRuntime Neo Step 19 委托与反射调用

## 实现

- `ldftn` 和 `ldvirtftn` 将 `IMethod` 写入 Neo 托管引用槽。虚方法指针加载检查空接收者，并优先查找显式接口实现。委托 `newobj` 在绑定成功后提交结果，Legacy 和 Neo 共用 `DelegateManager` 的目标绑定。
- Neo 从现有 `next` 链逐个调用 IL 适配器目标。各目标通过 `InvocationFrame` 接收原有参数，`ref` 槽保留同一地址，返回值由末项提交。CLR 回调沿用已注册的强类型适配器。混合调用链通过现有的 CLR 委托转换和 CLR 多播操作保留顺序。
- 两种模式共用合并、移除和相等判断。合并和移除保留操作数的原调用链。移除查找最后一个连续匹配子链，相等按顺序比较每项的目标和方法。Neo 字段式事件直接更新后备字段，与 Legacy 共用合并和移除。参见 [ECMA-334 §11.9.6](https://www.ecma-international.org/wp-content/uploads/ECMA-334_6th_edition_june_2022.pdf#page=241) 和 [§11.11.9](https://www.ecma-international.org/wp-content/uploads/ECMA-334_6th_edition_june_2022.pdf#page=251)。
- 方法 `ldtoken` 使用现有 IL 反射包装或 CLR 反射对象。`MethodBase.GetMethodFromHandle` 消费方法令牌，泛型声明类型用双句柄重载。`MethodInfo.Invoke` 继续使用 Step 13c 的调用入口。反射创建和普通构造共用目标绑定。
- 保留 Legacy 的缓存机制。实例按 `ILMethod` 缓存，静态方法缓存单个适配器。同签名的自定义委托复用现有 `Action` 或 `Func` 适配器及注册机制。委托构造沿用编译期签名检查。

## 验证

| 验证项 | 结果 |
| --- | --- |
| .NET 8 Debug Neo 全量 `NeoStep` | 174/174 |
| .NET 8 Release Neo 全量 `NeoStep` | 174/174 |
| .NET 8 Legacy Debug 寄存器模式 | `Test05` 32/32，Step 19 共享用例 4/4，`DelegateInnerTest` 1/1 |
| .NET 8 Legacy Debug 栈模式 | `Test05` 32/32，Step 19 共享用例 4/4，`DelegateInnerTest` 1/1 |
| Neo `netstandard2.1` | 构建通过 |

新增 10 个 Step 19 用例，覆盖事件订阅和退订、原多播链复用、多播移除和等价性、混合 IL / CLR 调用顺序、双向回调、实例和虚方法、显式接口实现、签名方差、空接收者、按引用传参、含引用值类型、异常传播和反射令牌。Step 14 的解释器重用用例改用 Cecil 生成的字段 `ldtoken` 验证执行失败后的退帧和引用清理。

## 适用范围

跨 CLR 的自定义委托沿用已有转换器注册。独立用例在 IL 程序集中声明 `delegate int D(int x)` 并执行 `new D(Math.Abs)`。原生 CLR 返回预期值，Legacy 抛 `NotImplementedException`，Neo 在 CLR 构造处报告 `Type must derive from Delegate`。支持这一绑定需要确认对共享适配器的扩展。异步委托入口和 Unity Player 实测留待后续验证。
