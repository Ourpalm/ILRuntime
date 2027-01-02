# ILC 运行时接入

## 部署

使用 [独立编译器](../ILRuntimeCompiler/README.md) 生成 ILRN v2。Neo 选 `Debug_Neo` 或 `Release_Neo`，预编译客户端选 `Debug_Neo_AOT` 或 `Release_Neo_AOT`。两种 AOT 配置定义 `ENABLE_NEO_MODE` 和 `ILRUNTIME_PRECOMPILED_ONLY`，执行原 IL 时会抛出异常。

Legacy 选 `Debug` 或 `Release`。默认生成 StackVM 文件，传入 `--register` 生成 RegisterVM 文件。两者都可以独立加载执行，调试符号可选。当前格式沿用 ILRN v2 版本号，旧产物不兼容。同步更新运行时、编译器、CLI 和 PatchTool，重新生成 ILC 和补丁。

非加固构建可使用 [内嵌调试符号](../ILRuntimeCompiler/README.md#内嵌调试符号)。运行时只需加载生成的 `.ilc`，无需提供 PDB 或原始 DLL。使用断点、单步和变量查看时，运行时需定义 `DEBUG` 且未定义 `DISABLE_ILRUNTIME_DEBUG`。

Unity 源码工程需设置相同宏，加固另加 `ILRUNTIME_HARDENED` 并包含匹配的生成源码。使用项目文件构建时对应 `-p:ILRuntimeHardened=true`。仓库中的私有 Cecil 增加了外部元数据堆和特性枚举读取接口。统一使用 `Dependencies/netstandard2.0/ILRuntime.Mono.Cecil.dll`，避免 Unity 工程、宿主或插件加载旧副本。修改私有 Cecil 后运行以下命令。

```powershell
dotnet build Mono.Cecil/Mono.Cecil.csproj -c Release
Copy-Item Mono.Cecil/bin/Release/netstandard2.0/ILRuntime.Mono.Cecil.dll Dependencies/netstandard2.0/ILRuntime.Mono.Cecil.dll
```

Unity 2022.3 的 IL2CPP 构建若使用预先生成的 ILRuntime.dll，构建运行时项目时还要加 `-p:ILRuntimeUnityIL2CPP=true`。该选项在编译 DLL 时定义 `ENABLE_IL2CPP`。直接将源码放入 Unity 工程时由 Unity 设置该宏。独立编译器和 PatchTool 仍按构建机配置生成。

IL2CPP 会裁掉 netstandard 转发程序集。播放器按程序集身份解析业务类型，框架转发引用由 Unity 配置中的框架实现程序集解析。仅通过 ILC 反射或调用的宿主成员需显式保留，示例见 [link.xml](../ILRuntimeCompiler.Tests/UnitySmoke/Assets/link.xml)。示例对运行时和测试宿主使用全量保留，生产项目需要按实际裁剪设置重新验证。

Unity 2022.3.62f3 的 C++ 生成器将矩形数组索引依次命名为 i 到 z，第 19 个索引生成非法标识符。启用 `ENABLE_IL2CPP` 后，Neo 对 19 至 32 维矩形数组的元素取引用会抛出 `NotSupportedException`。普通构建保持 CLR 原有的 32 维上限。

## 运行

```csharp
var domain = new ILRuntime.Runtime.Enviorment.AppDomain();
try
{
    // 按宿主实际情况注册 CLR 程序集、适配器、重定向和委托。
    using (var library = File.OpenRead("Shared.ilc"))
        domain.LoadAssembly(library, precompiledAsm: true);
    using (var business = File.OpenRead("Game.ilc"))
        domain.LoadAssembly(business, precompiledAsm: true);
    var result = domain.Invoke("Game.Math", "Sum", null, 17, 25);
}
finally { domain.Dispose(); }
```

加固运行时未设置密钥时只接受操作码混淆且元数据明文的 ILC。此类文件没有整包认证，仅加载可信来源的文件。加载加密 ILC 前调用一次 `domain.SetAssemblyMetadataKey(metadataKey)`，传入宿主管理的 32 字节密钥。域持有独立副本，重复设置会抛出异常。设置后只接受加密文件。每个流提供一个完整文件。业务依赖应先加载，外部 CLR 依赖可用 `AddReferenceAssembly` 登记。程序集身份包含版本、区域性及公钥标记。更新完整 ILC 时使用新运行域。已加载的 ILC 不接收增量补丁。Neo 可以在同一域内对已注入的宿主程序集使用 [HybridPatch](../PatchTool/README.md)。

定义段保存自定义声明记录，包括泛型约束、布局、常量、字段初值、属性、事件和特性。加载器先分配 Cecil 类型和方法定义，再按所属类型和方法解析签名。完整 ILC 不包含 PE 镜像或占位 IL。加载时检查引用索引，首次绑定方法时构建指令引用、约束调用类型和异常捕获类型。泛型实例共享定义上下文中的模板。闭合方法分别缓存执行帧，异常区间的右端由绑定器从排他位置转为包含位置。Neo 静态构造沿用原有静态字段访问时机，单独调用不访问静态字段的方法可能不会触发初始化。

## 加固格式与诊断

独立编译器和 PatchTool 在写出前执行完整的 `Validate()`，加固时也需要保留写入能力。同时定义 `ILRUNTIME_HARDENED` 和 `ILRUNTIME_PRECOMPILED_ONLY` 的客户端剥离 `AssemblyCompiler`、`PatchGenerator`、`PrecompiledAssembly` 写入和完整验证方法，包括 Debug AOT。其他构建在反序列化后检查类型布局、指令、重定位和异常区间。加固 AOT 客户端在绑定前检查重定位索引。所有构建都检查版本、目标、段边界和解码条件。普通文件没有整包认证，只应加载可信产物。加固构建继续在解密前校验 HMAC。

所有整数以小端写入。文件头偏移 8 的指令集字段中，`0x80000000` 表示操作码混淆及元数据加密，`0x40000000` 表示仅操作码混淆，两者互斥。偏移 12 为段数。普通目录从偏移 16 开始，两种加固目录前均多 16 字节编号表标识。每项 20 字节，依次为段号、偏移、存储长度、解码长度和保护方式。0 表示原始数据，1 表示结构密文，2 表示逐记录密文。寄存器指令直接使用生成编号，补丁指令也使用相同编号。

按 [RFC 5869](https://www.rfc-editor.org/rfc/rfc5869) 使用 HKDF-SHA256，盐为 ASCII `ILRN-v2`，两个 info 分别为 `AES-256-CBC`、`HMAC-SHA256`，各派生 32 字节。文件尾是前面全部字节的 32 字节 HMAC。遵循 [Microsoft CBC 认证建议](https://learn.microsoft.com/en-us/dotnet/standard/security/vulnerabilities-cbc-mode)，先验证标签，再解密。每条密文前置独立随机 16 字节 IV，使用 PKCS7 填充。字符串采用 UTF-8，名称和字面量按原始字节去重，记录头使用 7 位变长整数。偶数表示含 IV 的密文块数乘 2（每块 16 字节），奇数表示已有记录索引乘 2 加 1。补充声明块整体加密，加载时解密并构建特性和约束，随后清零临时明文。

每个加密文件共用一个记录池，解析期间将密文连续存放，记录表保存偏移、长度及独立的字符串和 Blob 缓存。两种表示共享同一条记录时，通过严格 UTF-8 编解码复用已缓存的结果。只读取字符串时不会缓存解密后的字节数组。注册和绑定使用的名称可能在加载时解密，与名称共享记录的字面量也会复用该字符串。

加密字面量的负 token 高 32 位为域内池编号的按位取反值，低 32 位为记录索引。`ldstr` 直接按索引读取，缓存命中不进字典也不加锁。每个池复用一个 CBC 解密器。记录缓存未命中时，通过池内的 `SpinLock` 串行使用解密器和临时缓冲区，进入后再次检查缓存。临时缓冲区按需扩容，使用后清零。Blob 返回独立的缓存数组。文件段由解析器在发布记录池之前解密，各段保留独立的输出以支持同时读取。

工具若显式访问 `PrecompiledAssembly.StringReferences` 会物化全部字面量。密钥、已解密内容和指令语义仍可能从客户端内存或发布产物中观察到。

- `NotSupportedException` 时核对版本、文件种类、VM、加固宏和编号表。
- `CryptographicException` 时核对元数据密钥、文件完整性及流边界。
- `InvalidDataException` 或 `EndOfStreamException` 时检查目录、引用、操作数、重定位和文件截断。
- `TypeLoadException` 或 `MissingMethodException` 时检查业务依赖、CLR 程序集身份、宿主绑定及裁剪设置。
