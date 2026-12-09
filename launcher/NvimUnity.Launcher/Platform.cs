namespace NvimUnity.Launcher;

/// <summary>
/// Platform-specific behaviour: where nvim lives, what the socket is called, and how
/// nvim is actually started.
///
/// Windows and Unix are deliberately kept as separate implementations rather than one
/// branchy method: the two differ in every detail that matters (named pipe vs unix
/// domain socket, shell quoting, terminal handling) and merging them only obscures it.
/// </summary>
internal static class Platform
{
    public static bool IsWindows => OperatingSystem.IsWindows();

    /// <summary>
    /// Socket / pipe address nvim should listen on.
    /// Must match NeovimEditor.Socket in the Unity package.
    /// </summary>
    public static string GetSocket(LauncherConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.Socket))
            return config.Socket;

        return IsWindows
            ? @"\\.\pipe\unity2025"
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".cache", "nvimunity.sock");
    }

    /// <summary>
    /// Resolves the nvim binary. Order: config -> NVIM_PATH env -> well-known locations -> PATH.
    /// </summary>
    public static string GetNeovimPath(LauncherConfig config)
    {
        // 1. Explicit user configuration wins.
        if (!string.IsNullOrWhiteSpace(config.NeovimPath))
        {
            string configured = ExpandPath(config.NeovimPath);
            if (File.Exists(configured))
                return configured;

            LauncherConfig.Warn(
                $"Configured neovim_path '{config.NeovimPath}' not found; falling back to auto-detect.");
        }

        // 2. Environment variable, handy for portable installs.
        string? fromEnv = Environment.GetEnvironmentVariable("NVIM_PATH");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            string expanded = ExpandPath(fromEnv);
            if (File.Exists(expanded))
                return expanded;
        }

        // 3. Well-known install locations.
        foreach (string candidate in GetWellKnownPaths())
        {
            if (File.Exists(candidate))
                return candidate;
        }

        // 4. Let the OS resolve it from PATH.
        return "nvim";
    }

    private static IEnumerable<string> GetWellKnownPaths()
    {
        if (IsWindows)
        {
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            yield return Path.Combine(programFiles, "Neovim", "bin", "nvim.exe");
            yield return Path.Combine(programFilesX86, "Neovim", "bin", "nvim.exe");
            yield return Path.Combine(localAppData, "Programs", "Neovim", "bin", "nvim.exe");

            // winget / scoop style installs
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Path.Combine(userProfile, "scoop", "apps", "neovim", "current", "bin", "nvim.exe");
            yield return Path.Combine(userProfile, "AppData", "Local", "Microsoft", "WinGet",
                "Links", "nvim.exe");

            // Portable installs on other drives. A fixed drive letter is unusual but common
            // enough for a manual copy (e.g. D:\Neovim) that missing it would silently fall
            // through to PATH, or to a different nvim than the user intends.
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                    continue;

                string root = drive.RootDirectory.FullName;
                yield return Path.Combine(root, "Neovim", "bin", "nvim.exe");
                yield return Path.Combine(root, "Program Files", "Neovim", "bin", "nvim.exe");
            }
        }
        else
        {
            yield return "/usr/bin/nvim";
            yield return "/usr/local/bin/nvim";
            yield return "/opt/homebrew/bin/nvim";   // Apple Silicon
            yield return "/snap/bin/nvim";           // Linux snap
            yield return "/run/current-system/sw/bin/nvim"; // NixOS

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            yield return Path.Combine(home, ".local", "bin", "nvim");
            yield return Path.Combine(home, ".nix-profile", "bin", "nvim");
        }
    }

    /// <summary>
    /// Expands ~ and environment variables so config values like "%LOCALAPPDATA%\nvim.exe"
    /// or "~/bin/nvim" work as written.
    /// </summary>
    public static string ExpandPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return path;

        string expanded = Environment.ExpandEnvironmentVariables(path);

        if (expanded.StartsWith('~'))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            expanded = home + expanded[1..];
        }

        return expanded;
    }
}
