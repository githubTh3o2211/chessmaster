using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ChessMaster.EditorTools
{
    /// <summary>Kommandozeilen-Builds; Aufruf ueber Tools/build-client.ps1.</summary>
    public static class BuildScript
    {
        private static string Repo { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "../../..")); } }

        public static void Windows() { Build(BuildTarget.StandaloneWindows64, BuildTargetGroup.Standalone, "Windows", "ChessMaster.exe", "windows"); }
        public static void Linux() { Build(BuildTarget.StandaloneLinux64, BuildTargetGroup.Standalone, "Linux", "ChessMaster.x86_64", "linux"); }
        public static void WebGL() { Build(BuildTarget.WebGL, BuildTargetGroup.WebGL, "WebGL", "", "web"); }

        private static void Build(BuildTarget target, BuildTargetGroup group, string folder, string file, string engine)
        {
            string output = Path.Combine(Repo, "Builds", folder), engines = Path.Combine(Repo, "AI/Stockfish/bin", engine);
            if (!Directory.Exists(engines)) throw new BuildFailedException("Stockfish fehlt. Zuerst Tools/fetch-stockfish.ps1 ausfuehren.");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ProjectSetup.ScenePath }, target = target, targetGroup = group,
                locationPathName = Path.Combine(output, file), options = BuildOptions.StrictMode
            });
            var s = report.summary;
            Debug.Log("BUILD " + folder + " " + s.result + " " + (s.totalSize / 1048576) + " MB in " + s.totalTime);
            if (s.result != BuildResult.Succeeded) { EditorApplication.Exit(1); return; }
            // Stockfish bleibt ein eigenstaendiges Programm (GPLv3) und wird mit Lizenztext beigelegt.
            string streaming = target == BuildTarget.WebGL ? Path.Combine(output, "StreamingAssets") : Path.Combine(output, "ChessMaster_Data", "StreamingAssets");
            string to = Path.Combine(streaming, "Stockfish");
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(engines)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        }
    }
}
