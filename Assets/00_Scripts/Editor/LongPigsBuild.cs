using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Command line build of the macOS player:
///   Unity -batchmode -quit -projectPath "/Users/florentin/Desktop/Long Pigs" -executeMethod LongPigsBuild.BuildMac -logFile -
/// Exits with code 0 on success and 1 on failure (batch mode), so scripts can check the result.
/// Run the result headless with:  LongPigs.app/Contents/MacOS/LongPigs -longpigsAutoplay -timescale 10 -logFile -
/// </summary>
public static class LongPigsBuild
{
    public const string ScenePath = "Assets/Scenes/Game.unity";
    public const string OutputPath = "/Users/florentin/Desktop/Long Pigs/Builds/LongPigs.app";

    [MenuItem("Long Pigs/Build macOS (development)")]
    public static void BuildMac()
    {
        bool ok = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = OutputPath,
                target = BuildTarget.StandaloneOSX,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development | BuildOptions.StrictMode,
            };

            Debug.Log($"[LongPigsBuild] Building {ScenePath} -> {OutputPath} (StandaloneOSX, development)");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary s = report.summary;
            ok = s.result == BuildResult.Succeeded;
            Debug.Log($"[LongPigsBuild] Result: {s.result}, errors: {s.totalErrors}, warnings: {s.totalWarnings}, " +
                      $"size: {s.totalSize / (1024 * 1024)} MB, time: {s.totalTime.TotalSeconds:0.0}s");
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            ok = false;
        }

        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }
}
