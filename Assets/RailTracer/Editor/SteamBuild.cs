using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace RailTracer
{
    // The Steam build: Windows 64-bit into Builds/Steam/Windows, the folder steam/app_build.vdf uploads.
    // steam/upload.ps1 runs it headless (Unity -batchmode -executeMethod RailTracer.SteamBuild.Build) and uploads.
    public static class SteamBuild
    {
        const string Folder = "Builds/Steam/Windows";

        [MenuItem("Rail Tracer/Build For Steam")]
        public static void Build() => Run(Folder, null);

        // The demo: car 1 only, then a thanks card (the DEMO define, GameFlow.cs), into Builds/Demo/Windows.
        [MenuItem("Rail Tracer/Build Demo")]
        public static void BuildDemo() => Run("Builds/Demo/Windows", new[] { "DEMO" });

        static void Run(string folder, string[] defines)
        {
            if (Directory.Exists(folder)) FileUtil.DeleteFileOrDirectory(folder); // nothing stale gets shipped
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = $"{folder}/{PlayerSettings.productName}.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
                extraScriptingDefines = defines,
            });
            var s = report.summary;
            Debug.Log($"Build: {s.result}, {s.totalSize / (1024 * 1024)} MB, {s.totalErrors} errors, into {folder}");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
