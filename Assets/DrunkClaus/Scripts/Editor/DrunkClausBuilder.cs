using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class DrunkClausBuilder
{
    [MenuItem("DrunkClaus/Build Windows x64")]
    public static void BuildWindows64()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string outDir = Path.Combine(projectRoot, "Build", "DrunkClaus");
        Directory.CreateDirectory(outDir);
        string exePath = Path.Combine(outDir, "DrunkClaus.exe");

        var options = new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Scenes/Main.unity" },
            locationPathName = exePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;
        Debug.Log($"[DrunkClausBuilder] Result={summary.result}, Errors={summary.totalErrors}, Warnings={summary.totalWarnings}, SizeMB={summary.totalSize / (1024.0 * 1024.0):F1}, Time={summary.totalTime.TotalSeconds:F1}s, Path={summary.outputPath}");

        if (summary.result != BuildResult.Succeeded && Application.isBatchMode)
        {
            EditorApplication.Exit(1);
        }
    }
}
