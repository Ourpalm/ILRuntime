# ILRuntime Neo Step 18

## 实现

- IL 值类型 `newobj` 在调用者帧预留带类型布局的临时槽。每次构造前清零字节和托管引用，把临时槽的地址作为 8 字节 `this` Ref Slot 传给构造函数。构造成功后复制到结果槽，并更新需要引用结果槽的索引。抛异常时清理临时槽并传播原异常。
- CLR 值类型 `newobj` 优先执行已注册的 Neo 构造重定向，否则通过 `ConstructorInfo.Invoke` 构造。结果按 `StructStorage` 写入内联槽或 boxed 引用槽。值类型构造绑定支持读取 CLR 结构体参数、传递 `ref`/`out` 和写入构造结果。`TestVector3`、`Fixed64`、`Fixed64Vector2` 的现有构造绑定已同步。
- Neo JIT 保留构造指令及其参数布局，由 Neo 解释器选择构造路径。boxed CLR 值类型从 IL 方法返回时，引用索引更新为调用者的返回槽。委托构造仍由 Step 19 负责。
- Neo `initobj` 和内联 CLR 参数封送复用 `CLRType` 的默认值分配。存在显式无参构造时，从缓存的零值数组模板取出新的装箱值，避免执行构造函数。这个路径复用现有 CLR 数组工厂，兼容性验证覆盖 `netstandard2.1` 编译，Unity Player 尚未实测。

## 验证

| 项目 | 结果 |
| --- | --- |
| Debug Neo 全量 `NeoStep` | 152/152 通过 |
| Release Neo 全量 `NeoStep` | 152/152 通过 |
| Legacy Debug `Test05` 寄存器模式 | 23/23 通过 |
| Legacy Debug `Test05` 栈模式 | 23/23 通过 |
| Neo `netstandard2.1` 构建 | 0 错误 |
| 独立生成并编译 `NeoStep18ClrValue` 和 `TestVector3` 绑定 | 2/2 通过 |
| 独立验证显式无参 CLR 构造 | `initobj` 得到零值，`newobj` 只调用一次构造函数 |

新增的 5 个用例覆盖 IL 嵌套字段和跨帧 `ref` 参数、IL 构造异常及重试、boxed `DateTime`、内联 CLR 参数及结果、生成绑定和重定向异常回滚。清零用例用 Cecil 在同一个 `newobj` 指令执行两次，第二次构造立即返回。在隔离构建中移除构造前的字节清零后，该用例单独失败。Step 14 的解释器重用测试使用普通 C# 方法组转换生成尚未支持的 `ldftn`，继续验证退帧、引用清理和后续执行。
