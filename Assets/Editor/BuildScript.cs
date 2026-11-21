using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace NukeCity.Editor
{
    /// <summary>
    /// The Windows build: the title screen and the race scene, into
    /// Builds/Windows (outside Assets, ignored by git). Run from the menu, or
    /// unattended through the Unity CLI (script run, BuildScript.BuildWindows).
    /// </summary>
    public static class BuildScript
    {
        public const string OutputDir = "Builds/Windows";
        public const string ExeName = "WelcomeToNukeCity.exe";

        static readonly string[] Scenes = { SceneBuilder.MenuScene, SceneBuilder.LagosScene };

        [MenuItem("Nuke City/Build Windows Player")]
        public static string BuildWindows()
        {
            Directory.CreateDirectory(OutputDir);
            var options = new BuildPlayerOptions
            {
                scenes = Scenes,
                locationPathName = Path.Combine(OutputDir, ExeName),
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary s = report.summary;
            string result = $"{s.result}: {s.totalErrors} errors, {s.totalWarnings} warnings, " +
                            $"{s.totalSize / (1024f * 1024f):F0} MB, {s.totalTime.TotalSeconds:F0} s -> {Path.GetFullPath(options.locationPathName)}";
            if (s.result == BuildResult.Succeeded)
                Debug.Log("[BuildScript] " + result);
            else
                Debug.LogError("[BuildScript] " + result);
            return result;
        }
    }
}
