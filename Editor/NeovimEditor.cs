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

            // nvim is a console application and Unity is a GUI process with no console.
            // UseShellExecute = false makes nvim inherit that missing console and render a
            // black, unresponsive window, so it has to be true.
            //
            // With true the arguments go through the shell, so ArgumentList is unavailable
            // and quoting must be done by hand. Verified against nvim 0.12.7: the --cmd
            // value is wrapped in double quotes and the path inside uses \" so the whole
            // `edit "<path>"` arrives as ONE argument. Backslash-escaping the spaces instead
            // leaves the path split, and going through a shell `start` wrapper strips the
            // inner quotes entirely, which makes nvim report "E32: No file name".
            string arguments = BuildNvimArgumentsString(path, line);

            var psi = new ProcessStartInfo
            {
                FileName = nvimPath,
                Arguments = arguments,
                UseShellExecute = true,
                CreateNoWindow = false,
            };

            if (debugging)
                UnityEngine.Debug.Log($"[NvimUnity] Starting nvim: {nvimPath} {arguments}");

            Process.Start(psi);
        }

        /// <summary>
        /// Builds the nvim command line as a single string, already quoted for the shell.
        ///
        /// The file is opened with `--cmd execute 'edit' fnameescape('&lt;path&gt;')`. Two
        /// alternatives were tried and rejected against nvim 0.12.7 on a path containing
        /// spaces:
        ///
        ///  * a plain positional argument -- works only when the path is quoted, and the
        ///    quoting then has to survive the shell;
        ///  * `--cmd "edit &lt;path&gt;"` -- never opened the file at all, with or without
        ///    inner quotes, which is what produced "E32: No file name".
        ///
        /// fnameescape() lets nvim do its own escaping, so no quoting rules have to be
        /// guessed on our side, and --cmd still runs before VimEnter so a dashboard plugin
        /// cannot switch away from the file afterwards.
        ///
        /// The catch is that --cmd runs before the plugin manager has registered its
        /// FileType autocmds, so treesitter highlighting and the LSP never attach to the
        /// buffer. A second --cmd therefore registers a VimEnter autocmd that re-runs
        /// filetype detection once plugins are loaded. Without it the file opens with no
        /// highlighting and no completion until :filetype detect is run by hand.
        /// </summary>
        private static string BuildNvimArgumentsString(string path, int line)
        {
            var parts = new List<string> { "--listen", Socket };

            if (!string.IsNullOrWhiteSpace(path) && path != RootFolder)
            {
                parts.Add("--cmd");
                parts.Add($"\"execute 'edit' fnameescape('{path}')\"");

                // Re-trigger filetype detection after plugins have loaded, so treesitter
                // and the language server attach to the buffer we opened early.
                parts.Add("--cmd");
                parts.Add("\"autocmd VimEnter * ++once lua vim.schedule(function() vim.cmd('filetype detect') end)\"");
            }

            parts.Add($"+{line}");
            return string.Join(" ", parts);
        }

        public bool OpenFile(string filePath, int line)
        {
            try
            {
                // Let nvim do its own escaping via fnameescape() rather than guessing the
                // quoting rules: a path containing spaces ("Test project 2") previously
                // reached the remote instance split into several filenames.
                //
                // filetype detect is re-run afterwards so treesitter and the language
                // server attach to the new buffer. When nvim was started by the launcher
                // the plugin manager may still be loading, and the FileType autocmds that
                // drive highlighting and completion are not registered yet.
                string cmd =
                    $"<CMD>execute 'edit' fnameescape('{filePath}') | filetype detect | {line}<CR>";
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

