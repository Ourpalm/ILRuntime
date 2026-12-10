# Step 18.1 · Neo Nullable<T>

## 目标和范围

让 `T?` 在 Neo 中作为解释器内部的值类型运行。Nullable 自身的方法复用 Neo CLR Redirection，IL 指令与这些重定向共用内部值操作。执行纯 Neo 代码时无需闭合 CLR `Nullable<T>`。真实 CLR 类型和值只在 CLR 边界按签名解析和转换。

现有 `NullableTest` 中，`int? val = 123` 生成 `ldloca` 和 `call .ctor(int)`，目前在反射调用构造函数时抛出 `NullReferenceException`。因此验收同时覆盖 `call .ctor` 与 `newobj`。通用 CLR 泛型解析目前通过 `T.TypeForCLR` 调用 `MakeGenericType`，普通解释执行的 IL struct 映射成 `ILTypeInstance`，无法作为宿主 `Nullable<T>` 的值类型参数。

本步支持 Neo 局部变量、IL 方法按值传参与返回、帧内 `ref`/`out`、Nullable 自身的 API，以及可映射到 CLR 的 `T?` 直接按值参数、返回值和宿主 `AppDomain.Invoke` 入口。底层 `T` 可以是 primitive、枚举、IL struct，或 Neo 已支持的 inline / boxed CLR struct。Nullable 字段与数组元素、`List<T?>` 等复合 CLR 签名、CLR 侧 `ref T?` / `out T?` / ref return、CLR 反射枚举逻辑 Nullable 成员留待后续。现阶段遇到这些签名或存储位置时，报告具体类型和场景的 `NotSupportedException`。Legacy 保留原有路径。

## 类型身份和存储

- 以核心库 `System.Nullable<>` 的定义身份识别闭合类型，校验底层 `T` 后创建带 Neo 布局的 `CLRType`。`AppDomain` 按底层 `IType` 身份缓存 Nullable 及其 byref 类型。Cecil token、已实例化的 IL 泛型和来自 CLR 签名的 `Nullable<T>` 都指向同一 `CLRType`。`typeof` 复用 `ILRuntimeWrapperType` 表示逻辑类型，纯 Neo 代码无需构造闭合 CLR `Nullable<T>`。
- 布局包含一字节 `HasValue` 和按 `T` 对齐的 payload，末尾按 payload 对齐要求补齐。payload 复用 `T` 的 primitive 区和托管引用区，`HasValue` 不占引用槽。编译器在类型实例化后计算布局，供局部变量、参数、返回值及 Ref Slot 地址解析统一使用。`Nullable<ILStruct>` 以其 IL 类型身份和布局为准。
- `default` 和 `initobj` 清零标志、payload 字节和引用槽。清空后，boxed `T` 的内部占位可以为空；`GetValueOrDefault()` 或对 payload 取址时按 `T` 的零值规则提供真实默认值，避免运行 `T` 的显式无参构造。赋值、传参与返回复制 payload 和引用槽，重建需要更新的绝对引用索引。boxed `T` 走按值复制，避免写入一个 Nullable 副本时修改另一个副本。
- Nullable 支持 Step 17 的 8 字节 Ref Slot。帧内地址可跨 IL 调用转发，并受既有帧生存期检查约束。Nullable 内部布局仅供 Neo 使用，CLR 的实际布局由宿主侧编译后的代码管理。

## CLR Redirection

`RegisterCLRMethodRedirectionNeo` 按 `MethodBase` 注册，`CLRRedirectionDelegateNeo` 接收 `CLRMethod`。逻辑 Nullable 方法复用 `CLRMethod`，保留核心库开放成员身份，并在解析时绑定对应的 Neo 委托。每个 Nullable API 在 `CLRRedirections` 中有自己的入口，参数布局与比较器在绑定时确定。基本类型和枚举的比较直接读取帧内 payload。现有 CLR 注册接口继续使用同一调用 ABI，`Nullable<ILStruct>` 的调用无需构造闭合 CLR 方法。

普通调用在进入 `CLRMethod.Invoke` 前选用绑定的 Nullable 处理器。`newobj` 在现有值类型构造分派中优先识别逻辑 Nullable 构造方法，将临时结果地址和绝对引用区基址传给处理器。直接 `call .ctor` 沿用值类型 `this` ABI，参数区首项是 Ref Slot。普通成员沿用现有 `retDst` / `retRefBase` 约定，包括结果被丢弃时的空目标。

比较重定向在绑定时选择具体入口。CLR 值可从现有箱值读取为强类型副本，无引用的内联值直接从帧读取。IL 比较器在当前解释器内调用，`this` 使用调用者帧中的临时副本。需要 `object` 参数或经 CLR 反射重建的值使用相应的装箱路径。

| API | 内部行为 |
| --- | --- |
| `.ctor(T)`、`op_Implicit(T)` | 复制 `T` 到 payload，提交后置 `HasValue = true`。`newobj` 使用 Step 18 的构造结果槽和提交顺序，`call .ctor` 写入 `this` Ref Slot，隐式转换写入返回槽。 |
| `get_HasValue`、`get_Value`、`op_Explicit` | 读取标志或按值复制 payload。无值时 `Value` 与显式转换抛 `InvalidOperationException`。 |
| `GetValueOrDefault()`、`GetValueOrDefault(T)` | 有值时复制 payload；无值时分别返回 `default(T)` 与传入的备用值。 |
| `Equals(object)`、`GetHashCode()`、`ToString()` | 有值时按真实 `T` 的语义执行，并复用现有值类型调用分派。无值时分别判断参数是否为 `null`、返回 `0`、返回空字符串。`constrained.` 调用这些重写时分派到同一组处理器。 |
| `Nullable.Compare<T>`、`Nullable.Equals<T>` | 先判定有无值。两者有值时分别按 `Comparer<T>.Default`、`EqualityComparer<T>.Default` 的语义处理底层 `T`，包括 IL struct 的 `IComparable<T>` / `IComparable` 和 `IEquatable<T>` 分派。 |
| `Nullable.GetUnderlyingType(Type)` | 逻辑 Nullable 类型返回底层类型的反射表示。非 Nullable 类型和开放 Nullable 定义返回 `null`，`null` 实参抛 `ArgumentNullException`。 |
| `Nullable.GetValueRefOrDefaultRef<T>` | 在宿主 API 配置包含此成员时，返回指向传入 Ref Slot 所属 payload 的只读引用。地址沿用原拥有者和生存期检查，空值时也能读取 `default(T)`。 |

## IL 指令

CLR Redirection 负责方法入口。解释器的指令 handler 通过类型描述调用同一套值读写、复制、清零和类型匹配操作。

| 指令 | Nullable 行为 |
| --- | --- |
| `initobj`、`ldobj`、`stobj`、`cpobj` | 按内部布局清零、读取或复制整个值。用 Ref Slot 定位实际拥有者和其托管引用区。 |
| `box` | 无值返回 `null`；有值按 `T` 的现有语义装箱并保留实际类型身份。 |
| `unbox.any` | `null` 产生空 Nullable，合法的底层 `T` 箱值产生有值 Nullable，其余类型抛 `InvalidCastException`。 |
| `unbox` | 与 `unbox.any` 共用类型匹配，返回指向独立 Nullable 存储的 Ref Slot。单次执行的拆箱和地址立即消耗的循环拆箱可使用帧内槽。帧内地址实际作为返回值离开拥有者帧时，才转入 mStack 锚点。可能跨循环迭代存活的地址使用独立锚点，写入拆箱结果不影响原箱值。 |
| `isinst`、`castclass` | 按底层 `T` 的装箱类型做检查。匹配时保留原对象，`null` 保持 `null`，类型不匹配时分别返回 `null` 或抛 `InvalidCastException`。 |

`FoldBoxTypeTests` 等优化用逻辑类型描述识别 Nullable，保留会影响空值、装箱类型或引用身份的操作。以泛型参数为操作数时，在 IL 泛型实例化后选择布局和指令行为。CIL 行为依据 [ECMA-335 第六版 I.8.2.4、III.4.1、III.4.3、III.4.6、III.4.32–33](https://www.ecma-international.org/wp-content/uploads/ECMA-335_6th_edition_june_2012.pdf)。

## CLR 边界

- 实际 CLR 方法的签名提供宿主 `Nullable<T>` 类型。反射按值封送使用 CLR 的公开装箱形式，空值传 `null`，有值传装箱的 `T`。从 CLR 读回参数或返回值时，依据声明的签名和实际装箱值还原 Neo 的标志与 payload。
- 生成的 CLR 绑定需要真正的 `T?` 值时，在调用点用已有的静态类型构造 `default(T?)` 或 `new T?(value)`。回到 Neo 后只保留内部表示。按 `object` 传递时采用普通 Nullable 装箱语义。
- 真实 CLR 签名要求的 `T` 必须有可用的 CLR 值类型身份。普通解释执行的 IL struct 可以在 Neo 中用作 `T?`，其 CLR 签名桥接需独立支持。运行时不得用 `Nullable<ILTypeInstance>` 代替。Unity IL2CPP 下真实 CLR 泛型实例仍受该目标的 AOT 和裁剪约束。 [Unity IL2CPP 限制](https://docs.unity3d.com/6000.0/Documentation/Manual/scripting-restrictions.html)

## 验收

- 使用带断言的 Neo 用例验证 `.ctor` 两种入口、转换、空值与有值 `0`、`??`、`Value` 抛异常、比较、相等、哈希和文本。保留 Legacy 的 TODO 记录，新的 Neo 测试按普通失败计数。
- 覆盖 enum `T`、带引用字段的 IL struct `T`、inline 及 boxed CLR struct `T`。验证跨帧值复制、`ref` 写回和清空、空 payload 的默认值、重用槽位及连续拆箱的地址独立性。
- 检查空值及有值装箱、`unbox.any`、`isinst`、`castclass` 和错误类型。纯 Neo 用例验证逻辑 Nullable 不进入闭合 CLR 泛型类型构造或真实 Nullable 方法反射调用。
- 优先用 C# 编译器生成 IL。复用 `ILRuntimeTestBase` 的宿主方法和测试工程，验证 `int?` 和 CLR struct `T?` 的直接参数、返回和 `AppDomain.Invoke`，覆盖反射及生成绑定的空值和有值路径，并核对超出范围的 CLR 签名有明确诊断。运行 Debug/Release Neo 全量、Neo `netstandard2.1` 编译和 Legacy 回归。Unity Mono/IL2CPP 运行验证分别记录实际结果。
