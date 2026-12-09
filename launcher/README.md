# NvimUnity launcher

Starts Neovim listening on the NvimUnity socket, so the Unity editor can send it
files to open.

This replaces the original C++ `NvimUnity.exe`. The rewrite was not cosmetic: the
C++ version built one shell command string and handed it to `cmd /c`, which splits
on whitespace. A path containing a space reached nvim truncated.

```
old (C++):  cmd /c ""nvim.exe" --listen \\.\pipe\unity2025 "+1" D:\My Projects\Game\A.cs"
                                                          ^^^^^^^^^^^^^^^^ split here
new (C#):   ProcessStartInfo.ArgumentList  ->  argv[3] = "D:\My Projects\Game\A.cs"
```

## Layout

| Path | Purpose |
|---|---|
| `NvimUnity.Launcher/` | C# launcher source (cross-platform) |
| `NvimUnity.Launcher.Tests/` | argv / config tests, runs against a fake nvim |
| `unix/nvimunity.sh` | Linux + macOS shell launcher |
| `build.sh` | Publishes self-contained binaries to `dist/` |

## Why both a C# launcher and a shell script

Windows uses the compiled C# launcher. Linux and macOS keep the shell script,
because there nvim must start *inside the calling terminal* — a native process
cannot reparent itself into the current TTY the way a shell `exec` can.

Both read the same `config.json` and produce the same argv.

## Building

```bash
./build.sh              # current OS
./build.sh all          # win-x64, linux-x64, osx-x64, osx-arm64
./build.sh win-x64      # one target
```

Output lands in `dist/<rid>/`. Install by copying the binary to
`C:\Program Files (x86)\NvimUnity\NvimUnity.exe`, or point `NVIMUNITY_PATH` at
its folder.

For development, a framework-dependent build is enough:

```bash
dotnet build NvimUnity.Launcher/NvimUnity.Launcher.csproj
```

## Configuration

Both the Unity package and the launcher read one file:

- Windows: `%APPDATA%\NvimUnity\config.json`
- macOS: `~/Library/Application Support/NvimUnity/config.json`
- Linux: `$XDG_CONFIG_HOME/NvimUnity/config.json` (default `~/.config/NvimUnity/config.json`)

```json
{
  "last_project": "D:\\Unity\\PROGRAM\\Test project 2",
  "neovim_path": "",
  "socket": ""
}
```

| Key | Meaning |
|---|---|
| `last_project` | Written by the Unity package. Used when Shift is held to `cd` there. |
| `neovim_path` | Custom nvim binary. Empty = auto-detect. |
| `socket` | Custom socket / pipe. Empty = platform default. |

Resolution order for the nvim binary:

1. `neovim_path` in `config.json`
2. `NVIM_PATH` environment variable
3. Well-known install locations (Program Files, scoop, winget, `/usr/bin`, homebrew, snap, NixOS…)
4. `nvim` from `PATH`

A configured path that does not exist logs a warning and falls back, rather than
failing to start the editor.

## Socket defaults

| Platform | Address |
|---|---|
| Windows | `\\.\pipe\unity2025` |
| Linux / macOS | `~/.cache/nvimunity.sock` |

Must match `NeovimEditor.GetSocketPath()` in the Unity package. Setting `socket`
in `config.json` changes both sides at once.

## Usage

```
NvimUnity.exe <file> <line>
```

Shift held on Windows additionally runs `+cd <last_project>`, which reproduces the
original launcher's "open the project, not just the file" behaviour.

Set `NVIMUNITY_DEBUG=1` to log the resolved paths and the full argv to stderr.

## Tests

```bash
dotnet run --project NvimUnity.Launcher.Tests
```

The test starts the real launcher against a fake nvim that echoes its own argv,
so it asserts on what nvim would actually receive — not on a re-implementation
of the argument logic. It covers a path with spaces, the argument count, socket
resolution, and config fallback behaviour.
