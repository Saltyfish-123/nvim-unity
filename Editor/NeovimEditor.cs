using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.CodeEditor;

namespace NvimUnity
{
    [InitializeOnLoad]
    public class NeovimEditor : IExternalCodeEditor
    {
        public static string DefaultApp => EditorPrefs.GetString("kScriptsDefaultApp");
        public static string OS = Utils.GetCurrentOS();
        public static string RootFolder = Utils.GetProjectRoot();

        private static Config config;
        private static bool needSaveConfig = false;

        // Set the NVIMUNITY_DEBUG environment variable to any non-empty value to log the
        // exact command lines we hand to the launcher / nvim. Invaluable when a script
        // fails to open and you need to see whether the path survived argument parsing.
        private static bool debugging =
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NVIMUNITY_DEBUG"));

        private static string EditorName = "Neovim Code Editor";
        private static string Socket => GetSocketPath();

        /// <summary>
        /// Socket / pipe address. Reads config.json first so it always matches what the
        /// launcher listens on (both sides read the same file), then falls back to the
        /// platform default.
        /// </summary>
        public static string GetSocketPath()
        {
            string configured = config?.socket ?? "";
            if (!string.IsNullOrWhiteSpace(configured))
                return configured;

            return OS == "Windows"
                ? @"\\.\pipe\unity2025"
                : $"{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}/.cache/nvimunity.sock";
        }

        static NeovimEditor()
        {
            CodeEditor.Register(new NeovimEditor());
            config = ConfigManager.LoadConfig();
            config.last_project = RootFolder;
            ConfigManager.SaveConfig(config);
        }

        public string GetDisplayName() => EditorName;

        public static bool IsNvimUnityDefaultEditor()
        {
            return string.Equals(DefaultApp, Utils.GetLauncherPath());
        }

        public static void Save()
        {
            if (needSaveConfig)
            {
                ConfigManager.SaveConfig(config);
                needSaveConfig = false;
            }
        }

        /// <summary>
        /// User-configured nvim binary path from config.json, or empty for auto-detect.
        /// </summary>
        public static string GetConfiguredNeovimPath()
        {
            return config?.neovim_path ?? "";
        }

        /// <summary>
        /// Stores a custom nvim path. Pass null or empty to go back to auto-detection.
        /// </summary>
        public static void SetConfiguredNeovimPath(string path)
        {
            if (config == null)
                config = ConfigManager.LoadConfig();

            config.neovim_path = path ?? "";
            needSaveConfig = true;
            Save();
        }

        public bool OpenProject(string path, int line, int column)
        {
            if (string.IsNullOrEmpty(path))
            {
                path = RootFolder;
            }
            else if (!Project.SupportsFile(path))
            {
                return false;
            }

            if (!IsNvimUnityDefaultEditor())
            {
                return false;
            }

            if (!Project.Exists())
                SyncAll();

            bool IsRunnigInNeovim = SocketChecker.IsSocketActive(Socket);

            if (line <= 0) line = 1;

            if (debugging)
                UnityEngine.Debug.Log(
                    $"[NvimUnity] OpenProject path='{path}' line={line} socket='{Socket}' " +
                    $"socketActive={IsRunnigInNeovim} defaultApp='{DefaultApp}' " +
                    $"launcher='{Utils.GetLauncherPath()}' isDefault={IsNvimUnityDefaultEditor()}");

            if (!IsRunnigInNeovim)
            {
                try
                {
                    if (OS == "Windows")
                    {
                        // This branch launches nvim directly. An unquoted path containing
                        // spaces ("Test project 2") is split into several arguments, so nvim
                        // opened a truncated path that does not exist. ArgumentList passes the
                        // path as one argument and avoids any re-parsing by the runtime.
                        var psi = new ProcessStartInfo
                        {
                            FileName = DefaultApp,
                            UseShellExecute = true,
                            CreateNoWindow = false,
                        };
                        psi.ArgumentList.Add(path);
                        psi.ArgumentList.Add(line.ToString());

                        if (debugging)
                            UnityEngine.Debug.Log($"[NvimUnity] Executing: {psi.FileName} \"{path}\" {line}");

                        Process.Start(psi);
                    }
                    else
                    {
                        // Original behavior for other OSes
                        ProcessStartInfo psi = Utils.BuildProcessStartInfo(DefaultApp, path, line);
                        if (debugging)
                            UnityEngine.Debug.Log($"[NvimUnity] Executing in terminal: {psi?.FileName} {psi?.Arguments}");

                        Process.Start(psi);
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"[NvimUnity] Failed to start App: {ex.Message}");
                    UnityEngine.Debug.LogError($"[NvimUnity] Trace: {ex.StackTrace}");
                    return false;
                }
            }
            else
            {
                return OpenFile(path, line);
            }
        }

        public bool OpenFile(string filePath, int line)
        {
            try
            {
                // Escape the path so spaces and other Ex-special characters survive the trip
                // to the remote nvim instance. Previously a path like "Test project 2" was
                // split into several filenames and the file never opened.
                //
                // The path is additionally wrapped in double quotes for `edit`, which nvim
                // honours as a single argument even when it contains spaces.
                string cmd = $"<CMD>edit \"{Utils.EscapeVimPath(filePath)}\" | {line}<CR>";
                string nvimPath = Utils.GetNeovimPath();

                // Build the argument string ourselves and hand it over via ProcessStartInfo.
                // Process.Start(fileName, arguments) re-parses its second parameter and can
                // mangle the embedded quotes of --remote-send, so the Ex command never arrives
                // intact. ArgumentList avoids any further parsing by the runtime.
                var psi = new ProcessStartInfo
                {
                    FileName = nvimPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add("--server");
                psi.ArgumentList.Add(Socket);
                psi.ArgumentList.Add("--remote-send");
                psi.ArgumentList.Add(cmd);

                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[NvimUnity] Failed to start App: {ex.Message}");
                return false;
            }
        }

        public void OnGUI()
        {
            GUILayout.Space(10);

            EditorGUILayout.BeginHorizontal();

            GUILayout.Label("Project Files", EditorStyles.boldLabel);

            if (GUILayout.Button("Regenerate project files"))
            {
                SyncAll();
            }

            EditorGUILayout.EndHorizontal();

            GUILayout.Space(10);
        }

        public void Initialize(string editorInstallationPath)
        {
            // Not used by NvimUnity, but required by interface
        }

        public CodeEditor.Installation[] Installations => new[]
        {
            new CodeEditor.Installation
            {
                Name = EditorName,
                // Must never be null: Unity's CodeEditor.AddIfPathExists() calls
                // Dictionary.ContainsKey(path) and throws ArgumentNullException on a null key,
                // which breaks / hangs the Preferences window (upstream issues #39 / #41).
                Path = Utils.GetLauncherPathOrFallback()
            }
        };

        public void SyncAll()
        {
            AssetDatabase.Refresh();
            Project.GenerateAll();
        }

        /// <summary>
        /// Static entry point for UI that has no NeovimEditor instance handy.
        /// </summary>
        public static void SyncAllStatic()
        {
            AssetDatabase.Refresh();
            Project.GenerateAll();
        }

        public void SyncIfNeeded(string[] addedFiles, string[] deletedFiles, string[] movedFiles, string[] movedFromFiles, string[] importedFiles)
        {
            if (!Project.Exists())
            {
                SyncAll();
                return;
            }

            if (Project.HasFilesBeenDeletedOrMoved())
            {
                Project.GenerateCompileIncludes();
                return;
            }

            var fileList = addedFiles.Concat(importedFiles);

            bool hasCsInAssets =
            fileList.Any(path =>
                    path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                    Utils.IsInAssetsFolder(path));

            if (hasCsInAssets)
            {
                if (Project.NeedRegenerateCompileIncludes(fileList.ToList()))
                    Project.GenerateCompileIncludes();
            }
        }

        public bool TryGetInstallationForPath(string path, out CodeEditor.Installation installation)
        {
            if (path == Utils.GetLauncherPath())
            {
                installation = new CodeEditor.Installation
                {
                    Name = EditorName,
                    Path = Utils.GetLauncherPathOrFallback()
                };
                return true;
            }

            installation = default;
            return false;
        }
    }
}

