# NEO ILC 第四阶段验证记录

本轮在 Windows 的 .NET 8 x64 和 x86 宿主上验证。ILRN v2 要求紧凑元数据标志。部署时须用配套工具重建 Legacy 和 NEO 的全部 ILC 与补丁。两种 HotfixAOT 回归补丁已用原有宿主 Hash 重建。

## 复现

从仓库根目录运行以下脚本。TestCases 的 NEO 编译参数见 `ILRuntimeCompiler.Tests/TestBinders.ps1`，与 `ILRuntimeTestBase/Adapters/helper.cs` 注册的值类型对应。

```powershell
pwsh -NoProfile -File ILRuntimeCompiler.Tests/Test.ps1
pwsh -NoProfile -File ILRuntimeCompiler.Tests/Symbols.ps1
pwsh -NoProfile -File ILRuntimeCompiler.Tests/Integration.ps1
pwsh -NoProfile -File ILRuntimeCompiler.Tests/Regression.ps1
pwsh -NoProfile -File ILRuntimeCompiler.Tests/NativeSlots.ps1
```

| 入口 | 验证结果 |
| --- | --- |
| Test | Debug、Release 下的 Legacy StackVM、RegisterVM 和 NEO 均通过。相同夹具分别带和不带 `--debug` 编译，两种模式各自的 Debug_Neo、Release_Neo 产物逐字节一致。两个域独立恢复静态方法，晚注册不重写已发布的 Opcode，普通调用仍按执行器规则查询绑定。 |
| Symbols | 普通 PDB、显式 PDB、内嵌 PDB、双域隔离、内联栈、断点、单步、局部变量和异常行号通过。消费目录仅提供 ILC。Release_Neo 编译器生成的带符号文件可供 Debug_Neo 和 Debug_Neo_AOT 客户端使用。 |
| Integration | 普通、Opcode 混淆、元数据保护、密钥错误、损坏输入、字面量缓存、双域启动和现有补丁用例通过。5 个内联样例的执行指令一致，72 项反射与委托对照及 5 项异常过滤测试通过。 |
| Regression | Legacy 每组 516 项，0 失败、47 忽略、7 待办。NEO DLL、普通和保护 ILC 在适用的 Release_Neo、Release_Neo_AOT 配置下逐项结果一致，每组 833 项，0 失败、47 忽略、4 待办。含既有补丁的 Legacy 和 NEO 分别为 595、912 项，0 失败。 |
| NativeSlots | 两种进程分别生成的 ILC 字节一致。两个宿主分别执行 DLL、x64 产物、x86 产物，六组各 833 项且 OUTCOME 一致。原生整数算术和原生指针访问中依赖进程宽度的方法在消费端绑定。 |

## P0 文件尺寸

下表单位为字节。前三行使用同一份 Release 输入（DLL 289,792，PDB 112,396），末行使用含异常过滤和 Unsafe 用例的 Release_Neo 输入（DLL 327,168，PDB 163,856）。两个配置的 bin 路径相同，可从各自的 `TestCases/obj/<配置>/netstandard2.1` 取 DLL 和 PDB。普通版、带符号版和两种保护版分别生成。

| 模式 | 优化前普通 | 优化后普通 | 带符号 | 仅 Opcode 混淆 | 完整保护 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Legacy StackVM | 431,411 | 281,243 | 347,450 | 不支持 | 不支持 |
| Legacy RegisterVM | 579,869 | 347,041 | 435,477 | 347,057 | 446,905 |
| NEO | 856,623 | 665,218 | 850,271 | 665,234 | 765,580 |
| NEO 完整测试集 | 917,312 | 712,850 | 919,575 | 712,866 | 819,298 |

NEO 完整测试集的普通文件按段目录统计如下。非方法体数据从 411,031 降至 212,392 字节，减少 48.3%。其中定义段包含方法体目录和扩展声明，两者不重复计入合计。

| 区域 | P0 前 | P0 后 |
| --- | ---: | ---: |
| 文件头、段目录、程序集名 | 242 | 242 |
| 类型、方法和字段引用 | 87,170 | 53,378 |
| 字符串与模块跳转表 | 20,422 | 20,417 |
| 定义段 | 303,197 | 138,355 |
| 方法体段 | 506,281 | 500,458 |
| 合计 | 917,312 | 712,850 |

方法体目录由 43,530 降至 10,360 字节。2,286 个有方法体的记录中仅 76 个需要额外写入符号长度。扩展声明净载荷由 97,627 降至 32,952 字节。读写往返逐字节比较，另检查旧标志、变长整数溢出和非最短编码均被拒绝。

## 加载与首次使用

本轮普通 TestCases.ilc 为 712,850 字节。572 个类型中共有 96 个无方法体声明、2,099 个静态方法和 187 个动态模板。独立方法体缓冲区共 500,458 字节，其中静态记录占 488,948 字节，模板占 11,510 字节。静态方法的跳转表只写入最终执行帧，模块级跳转表从 7 张降为 0 张。另用同时含静态和动态 switch 的夹具验证动态模板的表索引重排。

- 加载保留模块声明、索引、字符串或密文池、方法目录和连续方法体缓冲区。普通无符号程序集链接后释放临时声明记录和类型元数据数组。带符号的程序集另保留调试导出所需声明、名字表、记录目录和调用方提供的流。流由调用方在域销毁后释放。
- `OfflineTests.CheckImage` 检查目录区间连续、加载时没有展开指令和 relocation 数组。两个域加载后清零原始输入，首次预热和调用仍成功。
- 静态方法直接恢复执行指令、布局、调用映射、异常和跳转表。动态模板首次使用时解析引用，封闭实例各自完成剩余编译。虚分派修正保留接收者偏移，CLRBinding 特化只改候选 Opcode。
- `OfflineTests.CheckSharing` 检查同一域内不同封闭类型和泛型方法共享与泛型参数无关的指令数组。封闭类型的静态字段、方法调试身份保持独立，依赖泛型参数的模板和不同域的执行数据分别初始化。
- 方法目录通过引用保存执行帧，未初始化的方法无需内联预留整个帧。声明链接后释放重复签名，动态模板在绑定校验完成后释放相应签名。带符号时保留局部变量签名。静态方法完成虚分派修正和 CLRBinding 特化后不保留候选位置数组。
- Harden 校验使用 16 KiB 分块缓冲区。校验成功后回到输入起点，逐段解密读取元数据。方法体段仅混淆 Opcode，字面量首次访问才解密。

在普通 Release_Neo 测试客户端下运行以下命令，本次单次采样的加载分配为 7,938,984 字节，GC 后保留增量为 4,741,536 字节。该值包含域加载产生的运行时对象，仅供核对内存组成。阶段六的完整性能矩阵另行执行。

```powershell
$env:ILR_MEASURE_LOAD = '1'
ILRuntimeCompiler.Tests/bin/Release_Neo/net8.0/ILRuntimeCompiler.Tests.exe --compare ILRuntimeTestBase/bin/Release_Neo/netstandard2.1 ILRuntimeCompiler.Tests/bin/NativeSlots/x64.ilc
```
