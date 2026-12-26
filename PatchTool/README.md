# Neo AOT 补丁

先用 [编译器构建说明](../ILRuntimeCompiler/README.md) 准备相同版本的编号表。以下为加固模式示例。

```powershell
dotnet build PatchTool -c Release_Neo -f net8.0 -p:ILRuntimeHardened=true
$tool = 'PatchTool/bin/Release_Neo/net8.0/PatchTool.exe'
& $tool -i -h build/Game.hash -o build/Game.dll original/Game.dll
& $tool -p -o build/Game.patch build/Game.hash updated/Game.dll --metadata-key $env:ILR_METADATA_KEY_FILE
```

目录须已存在。将注入后的 DLL 编入宿主，保留与该版本对应的 hash 文件。普通模式去掉构建属性和密钥参数。生成补丁时使用发布客户端原有的编号表。v1 补丁必须重新生成。Legacy RegisterVM 不提供增量补丁。

```csharp
ILRuntime.Hybrid.AssemblyPatch patch;
using (var input = File.OpenRead("build/Game.patch"))
    patch = ILRuntime.Hybrid.AssemblyPatch.LoadFromStream(input, metadataKey);
patch.PatchAssembly(typeof(Game.Entry).Assembly, domain);
```

普通模式调用 `AssemblyPatch.LoadFromStream(input)`。应用阶段检查目标程序集、注入标记和基包哈希。基包不匹配时应重新选择对应发布版本的 hash 文件。宿主传入元数据密钥，Opcode PSK 仅在生成构建源码时使用。详见 [运行时接入](../ILRuntime/ILC.md)。
