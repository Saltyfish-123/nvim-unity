using NvimUnity.Launcher;

namespace NvimUnity.Launcher.Tests;

/// <summary>
/// Confirms the launcher can still find nvim once the C:\Program Files copy is removed
/// and only the portable D:\Neovim install remains.
/// </summary>
internal static class DriveScanTest
{
    private static int _fail;

    private static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + name + (detail.Length > 0 ? "  -> " + detail : ""));
        if (!ok) _fail++;
    }

    private static int Main()
    {
        Console.WriteLine("=== nvim resolution with an empty config ===");

        // No configured path, no NVIM_PATH: resolution must still land on a real binary.
        string resolved = Platform.GetNeovimPath(new LauncherConfig());

        Console.WriteLine($"  resolved = '{resolved}'");
        Check("resolution returned something", !string.IsNullOrWhiteSpace(resolved));

        bool exists = File.Exists(resolved);
        Check("resolved path exists on disk", exists, exists ? "found" : "MISSING");

        // If D:\Neovim exists it must be preferred over falling through to bare "nvim",
        // otherwise deleting the C: copy would leave us depending on PATH order.
        if (Directory.Exists(@"D:\Neovim\bin"))
        {
            Check("portable D:\\Neovim install is discoverable",
                  resolved.StartsWith(@"D:\Neovim", StringComparison.OrdinalIgnoreCase),
                  resolved);
        }
        else
        {
            Console.WriteLine("  SKIP  D:\\Neovim not present on this machine");
        }

        Console.WriteLine();
        Console.WriteLine("=== Fixed drives scanned ===");
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            if (!d.IsReady || d.DriveType != DriveType.Fixed)
                continue;

            string candidate = Path.Combine(d.RootDirectory.FullName, "Neovim", "bin", "nvim.exe");
            string marker = File.Exists(candidate) ? "  <-- has Neovim" : "";
            Console.WriteLine($"  {d.Name}  {candidate}{marker}");
        }

        Console.WriteLine();
        Console.WriteLine(_fail == 0 ? "DRIVE SCAN TEST PASSED" : $"{_fail} CHECK(S) FAILED");
        return _fail == 0 ? 0 : 1;
    }
}
