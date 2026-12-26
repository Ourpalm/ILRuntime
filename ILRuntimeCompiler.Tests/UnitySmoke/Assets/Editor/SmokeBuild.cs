using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;

public static class SmokeBuild
{
    public static void Run()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        if (!EditorSceneManager.SaveScene(scene, "Assets/Probe.unity")) throw new Exception("Scene save failed");
        foreach (var backend in new[] { ScriptingImplementation.Mono2x, ScriptingImplementation.IL2CPP })
        {
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, backend);
            var report = BuildPipeline.BuildPlayer(new[] { "Assets/Probe.unity" },
                "Players/" + backend + "/Probe.exe", BuildTarget.StandaloneWindows64, BuildOptions.None);
            if (report.summary.result != BuildResult.Succeeded) throw new Exception(backend.ToString());
        }
    }
}
