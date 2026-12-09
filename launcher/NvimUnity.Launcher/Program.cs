using System.Diagnostics;

namespace NvimUnity.Launcher;

/// <summary>
/// Replacement for the old C++ NvimUnity.exe.
///
/// The C++ launcher built a single shell string:
///     cmd /c ""nvim.exe" --listen \\.\pipe\unity2025 "+1" D:\path with spaces\File.cs"
/// which cmd.exe splits on whitespace, so any path containing a space reached nvim
/// truncated ("D:\Unity\PROGRAM\Test") and the file never opened.
///
/// Here every argument is passed as its own element of ProcessStartInfo.ArgumentList,
/// so the runtime quotes them correctly and no shell re-parsing happens at all.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        bool debug = Environment.GetEnvironmentVariable("NVIMUNITY_DEBUG") is { Length: > 0 };

        try
        {
            LauncherConfig.EnsureExists();
            LauncherConfig config = LauncherConfig.Load();

            string file = args.Length > 0 ? args[0] : "";
            string line = args.Length > 1 ? args[1] : "1";

            if (!int.TryParse(line, out int parsedLine) || parsedLine < 1)
                parsedLine = 1;

            string nvim = Platform.GetNeovimPath(config);
            string socket = Platform.GetSocket(config);

            if (debug)
            {
                Console.Error.WriteLine($"[NvimUnity] file   = '{file}'");
                Console.Error.WriteLine($"[NvimUnity] line   = {parsedLine}");
                Console.Error.WriteLine($"[NvimUnity] nvim   = '{nvim}'");
                Console.Error.WriteLine($"[NvimUnity] socket = '{socket}'");
                Console.Error.WriteLine($"[NvimUnity] project= '{config.LastProject}'");
            }

            // Without a file we have nothing to open; still start nvim so the socket
            // comes up and Unity's later --remote-send calls have somewhere to land.
            var psi = new ProcessStartInfo
            {
                FileName = nvim,
                UseShellExecute = false,
            };

            // Let nvim own the console / terminal it was started from.
            psi.ArgumentList.Add("--listen");
            psi.ArgumentList.Add(socket);

            // Open the file via --cmd "edit <path>" rather than as a bare positional
            // argument. Two reasons, both verified against nvim 0.12.7:
            //
            //  1. nvim splits a bare positional path on whitespace, so
            //     "D:\Unity\PROGRAM\Test project 2\Assets\A.cs" opened as
            //     "D:\Unity\PROGRAM\Test" and the file was never found.
            //     `edit` with an explicitly quoted path keeps it in one piece.
            //  2. --cmd runs before VimEnter, so a dashboard plugin that shows itself
            //     on VimEnter can no longer switch away from the file we just opened.
            if (!string.IsNullOrWhiteSpace(file))
            {
                psi.ArgumentList.Add("--cmd");
                psi.ArgumentList.Add($"edit \"{file}\"");
                psi.ArgumentList.Add($"+{parsedLine}");
            }
            else
            {
                psi.ArgumentList.Add($"+{parsedLine}");
            }

            // Shift held -> also cd into the last Unity project, matching the old
            // launcher's "open the project, not just the file" behaviour.
            if (IsShiftPressed() && !string.IsNullOrWhiteSpace(config.LastProject))
            {
                if (debug)
                    Console.Error.WriteLine($"[NvimUnity] shift held -> +cd '{config.LastProject}'");
                psi.ArgumentList.Add("--cmd");
                psi.ArgumentList.Add($"cd \"{config.LastProject}\"");
            }

            if (debug)
                Console.Error.WriteLine($"[NvimUnity] argv   = {string.Join(" | ", psi.ArgumentList)}");

            using Process? process = Process.Start(psi);

            if (process is null)
            {
                Console.Error.WriteLine($"[NvimUnity] Failed to start '{nvim}'.");
                return 1;
            }

            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[NvimUnity] Launcher error: {ex.Message}");
            if (debug)
                Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }

    /// <summary>
    /// True when Shift is currently held. Only meaningful on Windows; elsewhere it is
    /// always false, which keeps the Unix path free of any Windows API dependency.
    /// </summary>
    private static bool IsShiftPressed()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            return (GetAsyncKeyState(0x10) & 0x8000) != 0; // VK_SHIFT
        }
        catch
        {
            return false;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
