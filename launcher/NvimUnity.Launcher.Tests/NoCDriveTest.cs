using NvimUnity.Launcher;

namespace NvimUnity.Launcher.Tests;

/// <summary>
/// Simulates the C:\Program Files copy being absent, without touching the real install:
/// the well-known list is exercised directly and every candidate it yields is checked.
///
/// The point is to prove that removing the C: install does not leave the launcher
/// without a binary, i.e. that a portable install on another drive is reachable.
/// </summary>
internal static class NoCDriveTest
{
    private static int _fail;

    private static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + name + (detail.Length > 0 ? "  -> " + detail : ""));
        if (!ok) _fail++;
    }

    private static int Main()
    {
        Console.WriteLine("=== Candidate list produced by the launcher ===");

        var method = typeof(Platform).GetMethod("GetWellKnownPaths",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        var candidates = ((IEnumerable<string>)method!.Invoke(null, null)!).ToList();

        foreach (string c in candidates)
        {
            string marker = File.Exists(c) ? "  <-- EXISTS" : "";
            Console.WriteLine($"  {c}{marker}");
        }

        Console.WriteLine();
        Check("candidate list is not empty", candidates.Count > 0, $"count={candidates.Count}");

        // Every fixed drive must contribute a portable-install candidate.
        var fixedRoots = DriveInfo.GetDrives()
            .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
            .Select(d => d.RootDirectory.FullName)
            .ToList();

        foreach (string root in fixedRoots)
        {
            string portable = Path.Combine(root, "Neovim", "bin", "nvim.exe");
            Check($"portable candidate generated for {root}",
                  candidates.Any(c => string.Equals(c, portable, StringComparison.OrdinalIgnoreCase)),
                  portable);
        }

        Console.WriteLine();
        Console.WriteLine("=== Simulating C: install removed ===");

        // Pretend the C: copy is gone by filtering it out, then confirm something remains.
        var withoutC = candidates
            .Where(c => !c.StartsWith(@"C:\Program Files", StringComparison.OrdinalIgnoreCase))
            .Where(File.Exists)
            .ToList();

        Console.WriteLine("  surviving real binaries:");
        foreach (string c in withoutC)
            Console.WriteLine($"    {c}");

        Check("a real nvim binary survives without the C: install",
              withoutC.Count > 0,
              withoutC.Count > 0 ? withoutC[0] : "NONE - launcher would fall back to PATH");

        Console.WriteLine();
        Console.WriteLine("=== PATH fallback safety net ===");
        // Even with no well-known hit, the final fallback is the bare name, which the OS
        // resolves via PATH. PATH currently points at D:\Neovim\bin.
        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        Check("PATH contains a Neovim bin directory",
              pathEnv.Contains("Neovim", StringComparison.OrdinalIgnoreCase),
              "PATH has Neovim");

        Console.WriteLine();
        Console.WriteLine(_fail == 0 ? "NO-C-DRIVE TEST PASSED" : $"{_fail} CHECK(S) FAILED");
        return _fail == 0 ? 0 : 1;
    }
}
