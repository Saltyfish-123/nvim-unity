using System.Diagnostics;
using System.Text;

namespace NvimUnity.Launcher.Tests;

/// <summary>
/// Verifies the exact defect the C++ launcher had: a path containing spaces must reach
/// nvim as ONE argument, not be split by the shell.
///
/// We run the real launcher against a fake "nvim" that echoes its argv, so this
/// exercises the actual argument-passing path rather than a re-implementation of it.
/// </summary>
internal static class ArgvTest
{
    private static int _fail;

    private static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + name + (detail.Length > 0 ? "  -> " + detail : ""));
        if (!ok) _fail++;
    }

    private static int Main()
    {
        string launcher = FindLauncher();
        if (launcher.Length == 0)
        {
            Console.WriteLine("  FAIL  launcher binary not found; build it first.");
            return 1;
        }
        Console.WriteLine($"launcher: {launcher}");
        Console.WriteLine();

        string fakeNvim = CreateFakeNvim();
        string spacedPath = @"D:\Unity\PROGRAM\Test project 2\Assets\C#s\FirstPerson.cs";

        Console.WriteLine("=== Windows launcher: path with spaces ===");

        var psi = new ProcessStartInfo
        {
            FileName = launcher,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["NVIM_PATH"] = fakeNvim;
        psi.Environment["NVIMUNITY_DEBUG"] = "1";
        psi.ArgumentList.Add(spacedPath);
        psi.ArgumentList.Add("42");

        using Process p = Process.Start(psi)!;
        string stdout = p.StandardOutput.ReadToEnd();
        string stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();

        Console.WriteLine("--- fake nvim saw ---");
        Console.WriteLine(stdout.Trim());
        Console.WriteLine("--- launcher debug ---");
        Console.WriteLine(stderr.Trim());
        Console.WriteLine();

        // The file must arrive as exactly one argument, intact.
        Check("file passed as ONE argument",
              stdout.Contains($"ARG[4]=<{spacedPath}>"),
              "expected a single unsplit arg");
        Check("path not truncated at the space",
              !stdout.Contains(@"ARG[4]=<D:\Unity\PROGRAM\Test>"));
        Check("no stray 'project' argument",
              !stdout.Contains("ARG[5]=<project>") && !stdout.Contains("ARG[3]=<project>"));
        Check("argument count is exactly 4",
              stdout.Contains("ARGC=4"), "argv = --listen <socket> +42 <file>");
        Check("--listen present", stdout.Contains("ARG[1]=<--listen>"));
        Check("line number passed as +42", stdout.Contains("ARG[3]=<+42>"));
        Check("socket is the Windows pipe", stdout.Contains(@"\\.\pipe\unity2025"));
        Check("debug output emitted", stderr.Contains("[NvimUnity]"));

        Console.WriteLine();
        Console.WriteLine("=== Old C++ behaviour, for contrast ===");
        // Reproduce what cmd.exe did to the unquoted C++ command string.
        string oldCmd = $"\"+1\" {spacedPath}";
        string[] oldArgv = oldCmd.Split(' ');
        Console.WriteLine($"  old argv[1] = <{oldArgv[1]}>");
        Console.WriteLine($"  old argc    = {oldArgv.Length}");
        Check("old launcher really did split the path", oldArgv.Length > 2, $"argc={oldArgv.Length}");
        Check("old argv[1] is the truncated path",
              oldArgv[1] == @"D:\Unity\PROGRAM\Test", oldArgv[1]);

        Console.WriteLine();
        Console.WriteLine("=== Config resolution ===");

        string cfgPath = LauncherConfig.GetConfigPath();
        Console.WriteLine($"  config path: {cfgPath}");
        Check("Windows config lives under APPDATA\\NvimUnity",
              cfgPath.Contains("NvimUnity") && cfgPath.EndsWith("config.json"));

        var cfg = LauncherConfig.Load();
        Check("config loads without throwing", cfg is not null);
        Check("nvim path resolves to the fake binary",
              Platform.GetNeovimPath(new LauncherConfig { NeovimPath = fakeNvim }) == fakeNvim);
        Check("bogus configured path falls back",
              Platform.GetNeovimPath(new LauncherConfig { NeovimPath = @"Z:\nope\nvim.exe" }) != @"Z:\nope\nvim.exe");
        Check("socket defaults to the Windows pipe",
              Platform.GetSocket(new LauncherConfig()) == @"\\.\pipe\unity2025");
        Check("custom socket is honoured",
              Platform.GetSocket(new LauncherConfig { Socket = @"\\.\pipe\custom" }) == @"\\.\pipe\custom");

        Console.WriteLine();
        Console.WriteLine(_fail == 0 ? "ARGV TEST PASSED" : $"{_fail} CHECK(S) FAILED");
        return _fail == 0 ? 0 : 1;
    }

    private static string FindLauncher()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "NvimUnity.exe"),
            Path.Combine(baseDir, "NvimUnity"),
            Path.Combine(baseDir, "..", "..", "..", "..", "NvimUnity.Launcher", "bin", "Debug", "net8.0", "NvimUnity.exe"),
            Path.Combine(baseDir, "..", "..", "..", "..", "NvimUnity.Launcher", "bin", "Debug", "net8.0", "NvimUnity"),
        ];

        foreach (string c in candidates)
        {
            string full = Path.GetFullPath(c);
            if (File.Exists(full))
                return full;
        }

        // Fall back to searching the launcher project output.
        string root = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", ".."));
        if (Directory.Exists(root))
        {
            var found = Directory.EnumerateFiles(root, "NvimUnity.exe", SearchOption.AllDirectories)
                                 .FirstOrDefault();
            if (found is not null) return found;
        }

        return "";
    }

    /// <summary>
    /// A stand-in for nvim that prints its own argv, so we can assert on exactly what
    /// the launcher handed over.
    /// </summary>
    private static string CreateFakeNvim()
    {
        string dir = Path.Combine(Path.GetTempPath(), "nvimunity-argvtest");
        Directory.CreateDirectory(dir);

        if (OperatingSystem.IsWindows())
        {
            // A .bat cannot reliably echo each argument on its own line once paths contain
            // spaces, so we use PowerShell, which receives argv exactly as the process was
            // given it.
            string ps1 = Path.Combine(dir, "nvim.ps1");
            File.WriteAllText(ps1,
                "Write-Output \"ARGC=$($args.Count)\"\n" +
                "for ($i = 0; $i -lt $args.Count; $i++) {\n" +
                "  Write-Output \"ARG[$($i+1)]=<$($args[$i])>\"\n" +
                "}\n");

            // shim so the launcher can start it as a plain executable
            string cmd = Path.Combine(dir, "nvim.cmd");
            File.WriteAllText(cmd,
                "@echo off\r\n" +
                "powershell -NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + "\" %*\r\n");
            return cmd;
        }

        string sh = Path.Combine(dir, "nvim.sh");
        File.WriteAllText(sh,
            "#!/bin/sh\n" +
            "echo \"ARGC=$#\"\n" +
            "i=0\n" +
            "for a in \"$@\"; do\n" +
            "  i=$((i+1))\n" +
            "  echo \"ARG[$i]=<$a>\"\n" +
            "done\n");
        File.SetUnixFileMode(sh,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return sh;
    }
}
