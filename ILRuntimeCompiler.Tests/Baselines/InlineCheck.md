# NEO 同模块内联复测

使用 40c23e2f 基线归档的 TestCases.dll、宿主和驱动。Release_Neo，无符号、无保护。固定旧运行时，仅替换输入，三组轮换起始顺序，每组五个独立进程。按基线 cold 流程，首次调用后额外运行 10 次，再计时 10 次 InstanceCall，共 500 万次 Increment。

| 旧运行时输入 | 稳态原始样本 ms | 中位数 ms |
|---|---|---:|
| DLL | 143.7636, 103.4626, 95.3213, 90.3704, 85.5270 | 95.3213 |
| 旧编译器 ILC | 233.1419, 205.6277, 196.5868, 197.6912, 188.6853 | 197.6912 |
| 新编译器 ILC | 105.6756, 100.0681, 102.0571, 96.1551, 87.7886 | 100.0681 |

旧驱动 --code 比较 InstanceCall，旧 ILC 循环内有 Call Counter.Increment，新 ILC 与 DLL 的指令对照为 0 项差异。换用新运行时后，DLL 与新 ILC 的稳态中位数分别为 97.5296 和 96.4090 ms（cold）、94.3268 和 96.4589 ms（prewarm）。本机原始数据见 ILRuntimeCompiler.Tests/bin/InlineCheck 下的 control.json 和 results.jsonl。

## ILRuntimePerf 阶段性检查

独立副本位于 F:/SVN/ILRuntimePerf-InlineCheck-40c23e2f。原版 Run.ps1 四组各 10 次结果均与 CLR 一致。另在副本的 Neo 宿主加入 NeoILC 模式，仅切换文件扩展名和 LoadAssembly 的 precompiledAsm 参数。用同一 BattleHotfix.dll 和 battle.data，关闭分层编译，预热 3 次再计时 10 次。结果见副本 BattleResults.csv、BattleSummary.csv、Neo.log 和 NeoILC.log。

| 同一补测宿主 | 10 次总耗时 ms | 每次分配 B | 持有 10 份结果的保留量 B | 峰值工作集 B | 私有字节 B |
|---|---:|---:|---:|---:|---:|
| Neo DLL | 392.528 | 10414640 | 99949360 | 80744448 | 54312960 |
| Neo ILC | 377.253 | 10414640 | 99949360 | 94343168 | 60329984 |

新旧编译器生成的 BattleHotfix.ilc 均为 917614 B，逐字节相同。战斗解析数据不能用来量化本次内联优化收益。完整开发结束后需在最终版本重跑。
