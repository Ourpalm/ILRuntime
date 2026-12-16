# ilruntime-cli

连接已运行的 ILRuntime 调试服务。CLI 不加载热更程序集，也不启动游戏。

## 接入 Host

在可信的开发环境中使用启用了调试服务的 ILRuntime 构建。调试服务允许读取非公开成员、执行 getter 和调用方法，请限制调试端口的网络访问。

```csharp
// 初始化时调用一次。第二个参数为 true 时启用 UDP 广播。
var error = appdomain.DebugService.StartDebugService(56000, true);
if (error != null) throw new InvalidOperationException(error);

// 在 Unity Update 或 Host 主循环的主线程上每帧调用。
appdomain.DebugService.Pump();
```

第一次 Pump 登记执行线程。请在首次 Pump 后连接 CLI。运行中的求值请求由主循环处理，命中断点后由同一线程的调试等待循环处理。结束时调用 `StopDebugService()`。

旧 VS 和 VS Code 插件继续使用 v4 空载荷 Attach，不需要接入 Pump。CLI 用扩展握手检查新版 Host。条件断点通过原有文本协议发送，在绑定和修改时解析，不需要 `ILRUNTIME_ENABLE_ROSYLN`、Roslyn 或 DynamicExpresso。CLI 本地使用 Roslyn 从 C# 文件和行号定位断点。

## 安装

发布物是依赖框架的单个可执行文件。目标机器需要对应架构的 .NET 8 运行时。无需安装 SDK，PATH 中也无需有 `dotnet` 命令。Windows 下从下载目录直接执行：

```powershell
.\ilruntime-cli.exe install
```

安装到用户目录并更新 PATH，输出可复制给 AI 的提示，不读写任何 Skill 目录。重新打开终端或 AI 客户端后运行 `ilruntime-cli doctor`。可用 `--dir PATH` 修改安装位置，`--no-path` 跳过 PATH 更新，`--json` 获取含 `data.prompt` 的 JSON。卸载时保持相同的目录和 PATH 选项。

将提示交给 AI 确认当前工具使用的 Skills 根目录。也可以手动执行以下命令，将路径替换成工具实际使用的目录。命令自动追加 `ilruntime-cli/SKILL.md`，不会覆盖内容不同的文件。

```powershell
ilruntime-cli skill install "C:\path to\skills"
ilruntime-cli skill uninstall "C:\path to\skills"
```

普通 `uninstall` 保留已安装的 Skill。需要移除时先执行 `skill uninstall`。

可执行文件内含 Skill，后台会话进程也直接启动同一个可执行文件。升级或卸载前先断开会话，执行 `ilruntime-cli shutdown`，从安装目录外的发行包运行 `install` 或 `uninstall`。

开发者在仓库根目录使用 SDK 执行 `dotnet publish ILRuntimeCLI -c Release -r win-x64`，发布目录为 `ILRuntimeCLI/bin/Release/net8.0/win-x64/publish/`。按目标平台替换为 `linux-x64`、`osx-arm64` 等 RID。请分发 publish 目录下的单文件，普通 build 目录中的程序仍依赖相邻 DLL。

## 连接与调试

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
- 运行中从完整类型名访问静态成员，可继续访问实例、调用非泛型方法、使用单个索引。暂停时可用局部变量、参数和 this。支持基础字面量、括号、算术、比较、逻辑短路、位运算、空值访问与三元表达式。方法参数按类型匹配。赋值、递增、递减、泛型调用和任意 C# 语句不在表达式语法内。
- 方法和属性可能修改游戏状态。超时不保证取消执行，请勿自动重试。展开已有对象使用 `children REF --limit 20`，用完执行 `release REF`。每个会话上限 1024 个对象引用，停止、恢复或断开连接时清空。
- `--help` 列出命令。除安装提示外，调试命令默认向 stdout 返回 JSON 的 ok 和 data，错误写 stderr。退出码 1 表示调试错误，2 参数错误，3 连接错误，4 超时，5 功能不支持。

## 集成测试

`dotnet run --project ILRuntimeCLI.Tests` 运行真实调试服务、旧协议客户端和独立 CLI 进程。需要允许本机 TCP 和 UDP 广播。测试使用独立的会话管理进程，不修改用户 PATH。
