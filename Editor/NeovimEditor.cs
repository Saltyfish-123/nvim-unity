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

        /// <summary>
        /// True when Unity has Neovim selected as its external script editor.
        ///
        /// Unity stores the chosen editor's path in kScriptsDefaultApp. We accept either
        /// the installed launcher or a bare nvim binary, so the package works without any
        /// external launcher executable being installed at all.
        /// </summary>
        public static bool IsNvimUnityDefaultEditor()
        {
            string app = DefaultApp;
            if (string.IsNullOrWhiteSpace(app))
                return false;

            if (string.Equals(app, Utils.GetLauncherPath(), StringComparison.OrdinalIgnoreCase))
                return true;

            // Selecting nvim.exe directly must also count.
            string fileName = System.IO.Path.GetFileNameWithoutExtension(app);
            if (fileName.Equals("nvim", StringComparison.OrdinalIgnoreCase))
                return true;

            // Or anything inside an NvimUnity folder, which covers the launcher being
            // installed under a different name or drive.
            return app.IndexOf("NvimUnity", StringComparison.OrdinalIgnoreCase) >= 0;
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
                        // Start nvim directly instead of going through an external launcher
                        // executable. The launcher was a second place where the path could be
                        // mangled, and it had to be installed by hand; launching nvim here
                        // removes that whole class of problem.
                        StartNeovimDirectly(path, line);
                    }
                    else
                    {
                        // Unix still needs a terminal to host nvim, so it keeps using the
                        // shell launcher.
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

        /// <summary>
        /// Launches nvim itself, listening on the socket, and opens the requested file.
        ///
        /// Two details matter and were both learned the hard way:
        ///
        ///  1. The file is opened with `--cmd edit "<path>"` rather than as a bare
        ///     positional argument. nvim splits a positional path on whitespace, so
        ///     "D:\Unity\PROGRAM\Test project 2\Assets\A.cs" opened as
        ///     "D:\Unity\PROGRAM\Test" and the file was never found.
        ///  2. --cmd runs before VimEnter, so a dashboard plugin that shows itself on
        ///     VimEnter cannot switch away from the file we just opened.
        /// </summary>
        private static void StartNeovimDirectly(string path, int line)
        {
            string nvimPath = Utils.GetNeovimPath();

            // nvim is a console application, and Unity is a GUI process with no console.
            // Launching nvim with UseShellExecute = false makes it inherit that missing
            // console and render a black, unresponsive window.
            //
            // UseShellExecute = true would allocate a console, but Windows then parses the
            // arguments through the shell again, which is what split paths containing
            // spaces in the first place. So we keep UseShellExecute = false (arguments stay
            // exactly as we built them) and ask for a console explicitly via
            // "cmd /c start", which spawns nvim in its own console window.
            List<string> inner = BuildNvimArguments(path, line);

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add("start");
            psi.ArgumentList.Add("\"NvimUnity\"");
            psi.ArgumentList.Add(nvimPath);
            foreach (string arg in inner)
                psi.ArgumentList.Add(arg);

            if (debugging)
                UnityEngine.Debug.Log(
                    $"[NvimUnity] Starting nvim: {nvimPath} {string.Join(" ", inner)}");

            Process.Start(psi);
        }

        /// <summary>
        /// Builds the nvim argument list. The file is opened with `--cmd edit "&lt;path&gt;"`
        /// rather than as a positional argument, for two reasons verified against
        /// nvim 0.12.7: nvim splits a positional path on whitespace, so
        /// "D:\Unity\PROGRAM\Test project 2\Assets\A.cs" opened as "D:\Unity\PROGRAM\Test";
        /// and --cmd runs before VimEnter, so a dashboard plugin cannot switch away from
        /// the file afterwards.
        /// </summary>
        private static List<string> BuildNvimArguments(string path, int line)
        {
            var args = new List<string> { "--listen", Socket };

            if (!string.IsNullOrWhiteSpace(path) && path != RootFolder)
            {
                args.Add("--cmd");
                args.Add("edit \"" + path + "\"");
            }

            args.Add($"+{line}");
            return args;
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

        /// <summary>
        /// Editor entries offered in Preferences > External Tools.
        ///
        /// Offers nvim.exe directly as well as the optional launcher, so the package is
        /// usable with nothing installed beyond Neovim itself. Paths are never null:
        /// Unity's CodeEditor.AddIfPathExists() calls Dictionary.ContainsKey(path) and
        /// throws ArgumentNullException on a null key, which breaks or hangs the
        /// Preferences window (upstream issues #39 / #41).
        /// </summary>
        public CodeEditor.Installation[] Installations
        {
            get
            {
                var list = new System.Collections.Generic.List<CodeEditor.Installation>();

                string nvim = Utils.GetNeovimPath();
                if (!string.IsNullOrWhiteSpace(nvim))
                {
                    list.Add(new CodeEditor.Installation
                    {
                        Name = EditorName,
                        Path = nvim
                    });
                }

                string launcher = Utils.GetLauncherPath();
                if (!string.IsNullOrWhiteSpace(launcher)
                    && !string.Equals(launcher, nvim, StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(new CodeEditor.Installation
                    {
                        Name = EditorName + " (launcher)",
                        Path = launcher
                    });
                }

                // Guarantee at least one non-null entry so Unity never sees an empty/null path.
                if (list.Count == 0)
                {
                    list.Add(new CodeEditor.Installation
                    {
                        Name = EditorName,
                        Path = Utils.GetLauncherPathOrFallback()
                    });
                }

                return list.ToArray();
            }
        }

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
            foreach (var candidate in Installations)
            {
                if (string.Equals(candidate.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    installation = candidate;
                    return true;
                }
            }

            installation = default;
            return false;
        }
    }
}

