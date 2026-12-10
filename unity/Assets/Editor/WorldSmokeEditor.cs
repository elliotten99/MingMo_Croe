using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace MingMo.UnityHost
{
    public static class WorldSmokeEditor
    {
        [MenuItem("MingMo/Run World Replay Smoke")]
        public static void Run()
        {
            WorldSmoke.Run(Path.Combine("SmokeOutput", "editor"), null, "Editor", Application.unityVersion);
        }

        // Invoked through -executeMethod after Unity imports the prepared core.
        public static void Build()
        {
            var args = Environment.GetCommandLineArgs();
            var output = SmokeArguments.Get(args, "-mingmoBuild");
            var backend = SmokeArguments.Get(args, "-mingmoBackend");
            var target = EditorUserBuildSettings.activeBuildTarget;
            if (target != BuildTarget.StandaloneWindows64 && target != BuildTarget.StandaloneLinux64)
                throw new InvalidOperationException("World smoke requires a Windows or Linux standalone build target.");
            if (backend != "Mono" && backend != "IL2CPP")
                throw new ArgumentException("Choose -mingmoBackend Mono or IL2CPP.");
            if (Application.unityVersion != "6000.0.85f2")
                throw new InvalidOperationException("Use Unity 6000.0.85f2 for this smoke check.");

            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Standalone, ApiCompatibilityLevel.NET_Standard);
            var requestedBackend = backend == "IL2CPP" ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, requestedBackend);
            var actualBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);
            var actualApi = PlayerSettings.GetApiCompatibilityLevel(NamedBuildTarget.Standalone);
            if (actualBackend != requestedBackend || actualApi != ApiCompatibilityLevel.NET_Standard)
                throw new BuildFailedException("The active backend or API compatibility level differs from the request.");

            if (string.IsNullOrEmpty(output)) throw new ArgumentException("Missing -mingmoBuild output path.");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/WorldSmoke.unity" },
                locationPathName = Path.GetFullPath(output),
                target = target,
                options = BuildOptions.StrictMode,
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"World smoke build: {report.summary.result}");

            string directory = Path.GetDirectoryName(Path.GetFullPath(output));
            File.WriteAllLines(Path.Combine(directory, "editor-receipt.txt"), new[]
            {
                "unity=" + Application.unityVersion,
                "backend=" + actualBackend,
                "api_compatibility=NET_Standard",
                "target=" + target,
            });
        }
    }
}
