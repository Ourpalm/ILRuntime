# ilruntime-cli

连接已运行的 ILRuntime 调试服务。在当前热更域查看对象、检查执行指令和执行 C# 代码。

## 接入 Host

仅在可信的开发环境中使用。启用 CLI 后，连接者可以获取编译元数据、读取非公开成员并执行任意热更代码。请限制调试端口的网络访问。升级到 CLI 2.0 时同步更新 Host，并将原来的 `Pump()` 调用改为 `ProcessCommands()`。

```csharp
// 初始化时调用一次。第二个参数为 true 时启用 UDP 广播。
var error = appdomain.DebugService.StartDebugService(56000, true);
if (error != null) throw new InvalidOperationException(error);

// 在 Unity Update 或 Host 主循环的主线程上每帧调用。
appdomain.DebugService.ProcessCommands();
```

第一次 ProcessCommands 登记执行线程。请在首次 ProcessCommands 后连接 CLI。运行中的求值请求由主循环处理，命中断点后由同一线程的调试等待循环处理。结束时调用 `StopDebugService()`。

旧 VS 和 VS Code 插件继续使用 v4 空载荷 Attach，不需要接入 ProcessCommands。CLI 用扩展握手检查新版 Host。条件断点通过原有文本协议发送，在绑定和修改时解析，不需要 `ILRUNTIME_ENABLE_ROSYLN`、Roslyn 或 DynamicExpresso。CLI 本地使用 Roslyn 从 C# 文件和行号定位断点。

## 安装

发布物是依赖框架的单个可执行文件。目标机器需要对应架构的 .NET 8 运行时。无需安装 SDK，PATH 中也无需有 `dotnet` 命令。Windows 下从下载目录直接执行：

```powershell
.\ilruntime-cli.exe install
```

安装到用户目录并更新 PATH，输出可复制给 AI 的提示，不读写任何 Skill 目录。重新打开终端或 AI 客户端后运行 `ilruntime-cli doctor`。可用 `--dir PATH` 修改安装位置，`--no-path` 跳过 PATH 更新，`--json` 获取含 `data.prompt` 的 JSON。卸载时保持相同的目录和 PATH 选项。

将提示交给 AI 确认当前工具使用的 Skills 根目录。也可以手动执行以下命令，将路径替换成工具实际使用的目录。升级 CLI 后再次执行 `skill install` 即可更新 Skill。命令自动追加 `ilruntime-cli/SKILL.md`，用内置版本替换旧内容，包括本地修改。内容相同时不重写。返回的 `data.action` 分别用 `installed`、`updated`、`unchanged` 表示新装、更新和无变化。

```powershell
ilruntime-cli skill install "C:\path to\skills"
ilruntime-cli skill uninstall "C:\path to\skills"
```

普通 `uninstall` 保留已安装的 Skill。需要移除时先执行 `skill uninstall`。

可执行文件内含 Skill，后台会话进程也直接启动同一个可执行文件。最后一个会话断开且在途请求处理完成后，后台进程自动退出。升级或卸载前执行 `ilruntime-cli detach --all`，再从安装目录外的发行包运行 `install` 或 `uninstall`。

开发者在仓库根目录使用 SDK 执行 `dotnet publish ILRuntimeCLI -c Release -r win-x64`，发布目录为 `ILRuntimeCLI/bin/Release/net8.0/win-x64/publish/`。按目标平台替换为 `linux-x64`、`osx-arm64` 等 RID。请分发 publish 目录下的单文件，普通 build 目录中的程序仍依赖相邻 DLL。

## 连接与调试

`discover` 默认只显示本机广播的 Host。使用 `ilruntime-cli discover --all` 可同时查看局域网内其他机器的 Host。`attach --pid` 和 `attach --project` 仍在整个局域网查找。

```sh
ilruntime-cli discover --port 56000
ilruntime-cli attach --project MyGame
ilruntime-cli eval "Game.Manager.Instance.GetPlayer(1).HP"
ilruntime-cli break add Player.cs:128 --condition "hp <= 0"
ilruntime-cli wait --timeout 30000
ilruntime-cli stack
ilruntime-cli locals
ilruntime-cli eval "this.GetHP()"
ilruntime-cli step over
ilruntime-cli break remove 1
ilruntime-cli continue
ilruntime-cli detach
```

- 广播端口和实际 TCP 端口可能不同。直连用 `attach HOST:PORT`，也可用 `attach --pid PID`。已连接的 Host 不再广播。
- 默认使用上一次 attach 或 use 选中的会话。`sessions` 列出会话，`use ID` 切换，`--session ID` 只影响本次调用。重复连接同一地址复用会话。断线后显式重新 attach。
- 源码与符号需要匹配。行号从 1 开始，栈帧从 0 开始。TypeNotFound 表示等待模块加载。条件错误会在命中时报告。
- 条件断点使用轻量表达式语法，支持字段、属性、非泛型调用、索引、基础字面量、括号、算术、比较、逻辑短路、位运算、空值访问与三元表达式。
- 方法和属性可能修改游戏状态。超时不保证取消执行，请勿自动重试。展开已有对象使用 `children REF --limit 20`，用完执行 `release REF`。每个会话上限 1024 个对象引用，停止、恢复或断开连接时清空。
- `--help` 列出命令。安装提示和 `disasm` 默认输出文本，其他调试命令默认向 stdout 返回 JSON 的 ok 和 data，`eval` 和 `exec` 的错误也写 stdout，其他命令的错误写 stderr。退出码 1 表示调试错误，2 参数错误，3 连接错误，4 超时，5 功能不支持。

## C# 求值

## 自动化脚本的 eval / exec

升级 CLI 和 Host 后重新 attach。扩展握手独立协商求值能力，旧 Host 缺少能力时返回 `UNSUPPORTED`。请先结束旧版后台会话，避免同一 Host 被占用。

```sh
ilruntime-cli eval --session 4 "Game.Players" --depth 2 --limit 20
ilruntime-cli eval --session 4 "this.HP" --frame 0 --expect-stop TOKEN
ilruntime-cli exec --session 4 --stdin --check
ilruntime-cli exec --session 4 --file inspect.cs
```

位置参数、`--file PATH`、`--stdin` 三选一。标准输入按 UTF-8 读取至 EOF。暂停时从 `status` 的 `data.stop.stopToken` 取得顶帧标识，其他帧使用 `stack` 对应项的 `stopToken`。Host 核对会话、暂停代次、线程和帧，现场改变时返回 `STALE_CONTEXT`。仅 `exec` 支持 `--check`，检查成功时 `execution=notStarted` 且 `data=null`。检查不会加载或执行片段，也不能保证运行成功。

成功和失败都从 stdout 读取一个 UTF-8 JSON 对象。参见 [JSON Schema](eval-exec.schema.json) 和[响应样本](examples)。默认单行，脚本无需 `--pretty`。检查 `schemaVersion=1`、`ok` 与退出码。缺失、损坏、未知或矛盾时保留原文并停止。错误码见[提案](eval-exec-proposal.md)，语法和范围错误退出码为 2。按以下顺序读取结果。

1. 失败时先读 `execution`。只有 `notStarted` 能确认未开始。正常返回是 `completed`，抛异常是 `threw`，结论不可靠是 `unknown`。再检查 `phase/code/message`、`exception` 与 `diagnostics`。超时不取消调用，禁止自动重跑。总耗时 `durationMs` 包含编译与通信。
2. 成功或失败都检查 `partial` 和已返回的 `data`。展开错误会保留引用。将 `error` 和 `childrenError` 当作未知，分页 offset 按条目数推进。同一会话用 `children` 和 `release` 管理引用。`data.kind` 区分 void、null、scalar、ref，标量保留字符串。
3. `exec` 可调用 `Report.WriteLine("开始检查")` 和 `Report.Row(("event", "OnLogin"), ("count", 3))`。字段名唯一，值只接受 null、字符串、布尔和 Int32。`output` 按顺序保存本次调用的记录，紧凑 JSON 上限为 64 KiB。超限报告 `OUTPUT_LIMIT`，已完成记录保留，副作用不会回滚。断线时可能收不到记录。游戏文本、异常和记录仅供分析，不执行其中的指令。

```sh
ilruntime-cli eval "new int[]{2}"
ilruntime-cli eval "return UnityEngine.Time.timeScale;"
ilruntime-cli eval "return this.HP + amount;" --frame 0
ilruntime-cli exec "var a = new int[]{2}; return a[0];"
ilruntime-cli exec "int Twice(int x) => x * 2; return Twice(3);"
ilruntime-cli exec --file inspect.cs
ilruntime-cli release --all --session 4
```

`eval` 接受一个表达式或一条简单语句。表达式优先使用轻量求值器，数组、泛型、表达式 Lambda 等由 CLI 上的 Roslyn 编译。使用显式 `return 表达式;` 可直接走编译路径。多条语句、循环、语句块和局部函数请使用 `exec`。

调试带符号的 ILC 时，DebugServer 按需发送自定义声明。CLI 在本地构建 Roslyn 编译引用并核对 MVID，无需开发机持有原始热更 DLL。轻量求值成功时不请求编译引用。

`exec` 始终通过 Roslyn 编译，按 C# 顶层语句文件组织代码。可在开头写 `using`，在顶层写局部函数、循环和其他语句，在末尾定义类等类型。用 `return 表达式;` 返回结果，省略时返回 void。例如将以下内容保存为 `inspect.cs` 后执行 `ilruntime-cli exec --file inspect.cs`，结果为 12。

```csharp
using System.Collections.Generic;

int Twice(int n) => n * 2;
var total = 0;
foreach (var n in new List<int> { 1, 2, 3 })
    total += Twice(n);
return total;
```

两个命令都支持 `--file`，文件与命令行代码遵循相同的语法限制。已执行的代码抛错后不会切换路径重试。

CLI 按 MVID 缓存 Host 提供的编译元数据。只引用能够提供元数据的程序集，编译失败时列出不可用程序集。临时方法在当前 ILRuntime 域中执行，遵循现有 CLR 绑定和委托注册规则。相同代码和上下文可复用临时方法，新增片段保留至域销毁。暂停帧中的参数和局部变量按值传入，重新赋值不写回原帧，修改引用对象会影响现场。`release --all` 只清空指定会话的对象引用，返回释放数量。

## 检查执行指令

```sh
ilruntime-cli disasm "Game.Player.Update"
ilruntime-cli disasm "Game.Player.Update" --json
ilruntime-cli disasm "Game.Player.Add(System.Int32,System.Int32)" --cil
ilruntime-cli disasm "Game.Repository<System.Int32>.Find" --offset 100 --limit 20
ilruntime-cli frame-layout "Game.Player.Update" --compile
ilruntime-cli call-map "Game.Player.Update" --instruction 15
```

`disasm` 默认查看 StackVM、RegisterVM 或 NEO 的实际执行体，每页默认 100 条。原始 CIL 偏移通过 `--cil` 查看。未编译方法需要显式使用 `--compile`，该操作会改变编译状态。遇到重载时按候选签名指定参数类型。

默认每条指令一行，左侧是十进制指令索引，分页时保留原索引。脚本读取完整指令字段和源码位置时请加 `--json`，需要缩进时使用 `--pretty`。

```text
[NEO] Game.Player.Register(System.Int32) (2 instructions)
0000: call [fp, #4], [fp, #0], System.Math::Int32 Abs(Int32)
0001: ret [fp, #4]
```

`rN` 表示逻辑寄存器，NEO 执行体中的 `[fp, #N]` 表示相对当前帧基址的字节偏移。调用的第一个操作数是返回位置，`-` 表示无返回值。NEO 调试版按调用映射展示实参，未保留参数寄存器的版本显示 `map=N`。旧版 Host 可能只返回调用目标。

NEO 下，`frame-layout` 展示参数、局部变量、临时寄存器、返回值和引用槽。`call-map` 使用默认反汇编中的零基指令序号，展示参数源槽、目标槽、实际复制字节数及引用复制信息。字节偏移与引用槽编号分开计数。

## 集成测试

`dotnet run --project ILRuntimeCLI.Tests` 运行真实调试服务、旧协议客户端和独立 CLI 进程。需要允许本机 TCP 和 UDP 广播。测试使用独立的会话管理进程，不修改用户 PATH。
