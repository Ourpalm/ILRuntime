# NEO 在 Unity Mono 下的线程栈开销（2026-12-16）

## 下一会话的目标

降低 `ExecuteNeo` 每次调用占用的原生线程栈，在 KNKProject 原场景验证 UI 和角色均能加载完成。当前提交包含此前的 Nullable、异步、绑定生成和条件访问修复及测试，**尚未优化 ExecuteNeo**。先读仓库 AGENTS.md，用 apply_patch 编辑，保留 fail-fast 行为。

仓库为 F:\SVN\ILRuntime，分支为 features/object-model-overhaul。Unity 工程为 F:\SVN\KNK_Trunk\client\KNKProject，实际使用 Packages\com.ourpalm.ilruntime。修改后核对并同步对应文件，保留工程侧独立改动，确认 Unity 已重编译再测。此 Git 提交只覆盖 ILRuntime 仓库。

## 现场与证据边界

用户反馈相同业务在 Legacy 正常。Unity CLI 会话 1dfc0ddb3a53418ebfccc54a2d7fa5e8 中，8704–8725 和 9964–9985 两轮各有 9 条 InsufficientExecutionStackException 和 1 条 Missing Profiler.EndSample。后一轮约为北京时间 20:11:54。复查命令为 `& D:/unity_cli/unity_pipeline_cli.exe command console --level error --tail 20`。历史序号只在原会话有效。

- 首条 9964 从 ResourceManager.Update 经资源回调、STTaskCompletionSource.SetResult、同步 continuation、ILAsyncStateMachine.MoveNext、Entity.Load、OnPostLoad、热更委托到 GameUIContainer.AddChild，最终在 loveui@7.0.167 的 UIContainer.cs:690 克隆模板时抛出。Profiler 提示关联 Instantiate Cell:Template。
- 后续异常在 GameCharacterRendererComponent.cs:144 应用材质效果，进入 lovescene@7.0.173 的 EntityGameObject.cs:508 克隆材质。Entity.CompleteResourceLoad 为 async void，OnPostLoad 抛出时后面的 loadingTCS.SetResult 未执行。检查加载完成状态，不能只看 Console。
- 两处都在 UnityEngine.Object.Instantiate 报错。日志包含重抛、记录异常和异步派发的不同栈段，不能把全部 ExecuteNeo 出现次数当作同时存活的帧数。没有证实无限递归，也未排除重复推进。未测得异常瞬间的实际剩余栈空间。

## Unity Editor x64 Mono 实测

在同一 Editor 进程读取 JIT 方法入口的固定栈分配指令。下表只计 sub rsp 的立即数，不含返回地址、其他函数或动态开销。Legacy 两个方法取自同一 DLL，未在 Legacy 场景做调用链对照。

| 方法 | sub rsp | 字节 |
| --- | ---: | ---: |
| Execute | 0x48C0 | 18624 |
| ExecuteR | 0x3080 | 12416 |
| ExecuteNeo | 0x97B0 | 38832 |
| InvokeNeoPreparedCall | 0x240 | 576 |
| InvokeNeoCallTarget | 0x80 | 128 |

ExecuteNeo 固定分配约为 ExecuteR 的 3.13 倍。若同时有 20 层，仅该项就占 758.4 KiB。三种执行方法的编译 IL 均未见 localloc，局部变量数依次为 273、237、146。IL 大小、MaxStack、局部变量个数都不足以预测 Mono 原生栈帧。RuntimeStack 的非托管数据区另行分配，扩大它无法减少这里的开销。

在 PowerShell 中复测，保持 Unity 版本、架构、调试及 Profiler 设置一致。

```powershell
$code = @'
var s = "";
foreach (var m in typeof(ILRuntime.Runtime.Intepreter.ILIntepreter).GetMethods(
    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance |
    System.Reflection.BindingFlags.Static)) {
    if (new[]{"Execute","ExecuteR","ExecuteNeo","InvokeNeoPreparedCall","InvokeNeoCallTarget"}.Contains(m.Name)) {
        var a = new byte[60];
        System.Runtime.InteropServices.Marshal.Copy(m.MethodHandle.GetFunctionPointer(), a, 0, a.Length);
        s += m.Name + " " + System.BitConverter.ToString(a) + "\n";
    }
}
return s;
'@
& D:/unity_cli/unity_pipeline_cli.exe command eval --code $code
```

本次 ExecuteNeo 序言先探栈，随后出现 `48-81-EC-B0-97-00-00`，末四字节按小端读取。重新编译后按实际指令解码，避免硬编码偏移。其他架构或后端需重新测量。

## 修复与验收建议

1. 从 ILRuntime/Runtime/Intepreter/RegisterVM/ILIntepreter.Neo.cs 的 ExecuteNeo（约 1106 行）开始。约 3277 行有直接递归调用，另有 InvokeNeoPreparedCall → InvokeNeoCallTarget 和委托调用路径。在相同热更样例中比较 Legacy 与 NEO 的同时存活深度、ILMethod 名称和状态机推进次数，分别覆盖普通调用、同步完成和真正挂起后恢复。
2. 按 opcode 组逐步抽出复杂分支，每次复测主方法及新增辅助方法。优先让辅助方法在递归进入下层之前返回，避免把同样的开销留在调用链上。保留高频算术和分派路径，比较吞吐和 GC 分配。约 12 KiB 是参考值，尚未确定硬性预算。
3. 原场景重复触发资源加载、UI 模板创建和角色材质初始化，核对任务完成、异常和 Profiler 配对。若栈帧下降仍复现，检查 Runtime/Async/ILAsyncStateMachine.cs、InvocationFrame 及 STTask 同步回调重入。不要吞异常或人为插入跨帧等待来掩盖问题。

## 提交前回归记录

本次使用已有构建产物，从仓库根目录运行。修复后需先重新构建对应配置及测试程序集。

```powershell
foreach ($cfg in 'Release_Neo','Debug_Neo') {
    & "./ILRuntimeTestCLI/bin/$cfg/net8.0/ILRuntimeTestCLI.exe" TestCases/bin/Release/netstandard2.1/TestCases.dll HotfixAOT/Patched_Neo/HotfixAOT.patch true
    if ($LASTEXITCODE -ne 0) { throw "$cfg failed with $LASTEXITCODE" }
}
```

两种运行器配合同一 Release 测试程序集均报告 813 项、0 失败、47 ignored、6 todos。另用 Debug_Neo 运行器搭配 TestCases/bin/Debug/netstandard2.1/TestCases.dll 时，线程池抛出 InvalidOperationException（已完成的 Task 再次进入终态），退出码 -532462766。该组合使用现有产物，需先重建确认版本匹配，再单独定位。尚无证据表明它与 Unity 现场同源。
