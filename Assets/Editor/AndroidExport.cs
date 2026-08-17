// KhwabAura — Editor-only batch build script for Unity Android Gradle export.
// Used exclusively in CI/batch mode:
//   Unity.exe -batchmode -quit -projectPath <path> -executeMethod KhwabAura.Editor.AndroidExport.ExportGradleProject
//
// This script must NOT be in an Editor-only assembly definition; placing it under
// Assets/Editor/ is sufficient for Unity to recognise it as editor-only.

#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace KhwabAura.Editor
{
    public static class AndroidExport
    {
        // ── Export path (relative to project root) ────────────────────────────
        private const string ExportRelativePath = "export";

        public static void ExportGradleProject()
        {
            string projectRoot   = Path.GetFullPath(
                Path.Combine(Application.dataPath, ".."));
            string exportPath    = Path.Combine(projectRoot, ExportRelativePath);

            // ── Clean any previous export ─────────────────────────────────────
            // The IL2CPP deploy directory (IL2CPP/build/deploy) contains locked
            // runtime DLLs that cannot be deleted while a previous il2cpp.exe
            // process is still running.  Delete all other content first, then
            // attempt the deploy dir, tolerating an access-denied failure there
            // (Unity will overwrite the files it needs during this export anyway).
            if (Directory.Exists(exportPath))
            {
                Debug.Log($"[AndroidExport] Removing previous export at: {exportPath}");
                DeleteDirectoryRobust(exportPath);
            }
            Directory.CreateDirectory(exportPath);

            // ── Ensure Android build target ───────────────────────────────────
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                Debug.Log("[AndroidExport] Switching build target to Android...");
                bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(
                    BuildTargetGroup.Android, BuildTarget.Android);
                if (!switched)
                {
                    Debug.LogError("[AndroidExport] Failed to switch build target to Android.");
                    EditorApplication.Exit(1);
                    return;
                }
            }

            // ── Configure export as Gradle project, not APK ───────────────────
            EditorUserBuildSettings.exportAsGoogleAndroidProject = true;

            // ── Collect scenes ────────────────────────────────────────────────
            string[] scenes = { "Assets/Scenes/KhwabAura_Main.unity" };

            // ── Build options: export Gradle project, development optional ────
            var options = BuildOptions.None;

            Debug.Log($"[AndroidExport] Exporting Gradle project to: {exportPath}");
            Debug.Log($"[AndroidExport] Scene: {scenes[0]}");
            Debug.Log($"[AndroidExport] BuildTarget: {EditorUserBuildSettings.activeBuildTarget}");
            Debug.Log($"[AndroidExport] exportAsGoogleAndroidProject: {EditorUserBuildSettings.exportAsGoogleAndroidProject}");

            var report = BuildPipeline.BuildPlayer(
                scenes,
                exportPath,
                BuildTarget.Android,
                options);

            var summary = report.summary;
            Debug.Log($"[AndroidExport] Build result: {summary.result}");
            Debug.Log($"[AndroidExport] Total errors: {summary.totalErrors}");
            Debug.Log($"[AndroidExport] Total warnings: {summary.totalWarnings}");
            Debug.Log($"[AndroidExport] Output path: {summary.outputPath}");

            if (summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                Debug.Log("[AndroidExport] SUCCESS — Gradle project exported.");
                EditorApplication.Exit(0);
            }
            else
            {
                Debug.LogError($"[AndroidExport] FAILED — result: {summary.result}");
                // Print individual steps for diagnosis
                foreach (var step in report.steps)
                {
                    foreach (var msg in step.messages)
                    {
                        if (msg.type == LogType.Error || msg.type == LogType.Exception)
                            Debug.LogError($"[AndroidExport] [{step.name}] {msg.content}");
                    }
                }
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Deletes a directory tree robustly, tolerating UnauthorizedAccessException on
        /// individual files (e.g. locked IL2CPP deploy DLLs from a prior build process).
        /// Files that cannot be deleted are skipped with a warning; their parent
        /// directories are also skipped rather than retried.
        /// </summary>
        private static void DeleteDirectoryRobust(string path)
        {
            if (!Directory.Exists(path)) return;

            // First recurse into sub-directories.
            foreach (string dir in Directory.GetDirectories(path))
            {
                DeleteDirectoryRobust(dir);
            }

            // Delete files in this directory.
            foreach (string file in Directory.GetFiles(path))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }
                catch (System.UnauthorizedAccessException)
                {
                    Debug.LogWarning($"[AndroidExport] Skipping locked file (will be overwritten by Unity): {file}");
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[AndroidExport] Could not delete {file}: {ex.Message}");
                }
            }

            // Attempt to delete the now-empty (or partially-empty) directory itself.
            try
            {
                Directory.Delete(path, false);
            }
            catch (System.Exception)
            {
                // Directory still has locked files — leave it in place.
                // Unity's export will write over the files it needs.
            }
        }
    }
}
#endif
