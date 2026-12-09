![Nvim Unity Banner](Documentation/Banner.png)

# NvimUnity

<p align="center">
  <img alt="Neovim Plugin" src="https://img.shields.io/badge/Neovim-Plugin-57A143?logo=neovim&logoColor=white">
  <a href="https://github.com/rockerBOO/awesome-neovim">
    <img alt="Awesome" src="https://awesome.re/badge.svg">
  </a>
  <img alt="License: MIT" src="https://img.shields.io/badge/License-MIT-yellow.svg">
</p>

This Unity package integrates Neovim as an external script editor and provides a **Regenerate Project Files** button inside the Unity Editor.

> **This fork is an all-in-one repository.** The Unity package, the launcher and the
> Neovim-side plugin used to live in three separate repositories; they are now maintained
> together here. It also carries a set of Windows fixes that upstream does not have — see
> [What this fork changes](#-what-this-fork-changes).


## 🧩 Features

- 🧠 Automatically open C# scripts in Neovim when clicked in Unity
- 🖥️ Opens all files from the same Unity project in the **same terminal and buffer**
- 🔄 Regenerate `.csproj` files via a Unity button
- 🔌 Unity package + Neovim plugin architecture
- 🔥 Zero dependency on `nvr` (Neovim Remote)
- 🚀 **No launcher executable to install** — the package starts Neovim itself
- 🎨 Syntax highlighting and LSP completion attach automatically


## 🚀 Quick start (this fork)

The package no longer needs `NvimUnity.exe`. Install the package, select Neovim as the
external script editor, and double-click a script.

### Install from a local folder

```jsonc
// Packages/manifest.json
{
  "dependencies": {
    "com.apyra.nvim-unity": "file:D:/Unity/packages/nvim-unity"
  }
}
```

Using a local folder means no network access is needed, and edits to the package apply to
every project immediately.

### Install from Git

```jsonc
"com.apyra.nvim-unity": "https://github.com/Saltyfish-123/nvim-unity.git"
```

### New projects: use the bundled template

A Unity Hub project template with the package preinstalled is available, so new projects
need no setup at all:

```
D:/Unity/Untiy user templates/nvim-unity-template/
```

It is already installed for Unity 2022.3. Restart Unity Hub, then pick **"3D + NvimUnity"**
when creating a project. To install it for another Unity version, copy
`nvim-unity-template.tgz` into that editor's `ProjectTemplates` folder:

```
<Unity>/Editor/Data/Resources/PackageManager/ProjectTemplates/
```

The template references the package through `file:D:/Unity/packages/nvim-unity`, so keep
that folder in place.

### Select Neovim as the external editor

`Edit` → `Preferences` → `External Tools` → **External Script Editor** → choose
**Neovim Code Editor**.

The dropdown now offers `nvim.exe` directly as well as the optional launcher. If Neovim is
installed somewhere unusual, set the path in the **Neovim Settings** tab.


## 🔍 What this fork changes

### Path handling on Windows

The original code passed the script path as an unquoted command-line argument, so a
project path containing spaces was split by the shell and Neovim opened a truncated path
that did not exist. The file is now opened with:

```
--cmd "execute 'edit' fnameescape('<path>')"
```

`fnameescape()` lets Neovim escape the path itself, so no quoting rules have to be guessed.
`--cmd` also runs before `VimEnter`, which stops a dashboard plugin from switching away
from the file that was just opened.

### Highlighting and completion attach automatically

Opening a file with `--cmd` happens before the plugin manager registers its `FileType`
autocmds, so the buffer started with no treesitter highlighting and no language server.
A second `--cmd` registers a `VimEnter` autocmd that re-runs filetype detection once
plugins have loaded. `OpenFile()` does the same over `--remote-send`.

### Neovim gets its own console

Neovim is a console application and Unity is a GUI process with no console. Starting
Neovim with `UseShellExecute = false` made it inherit that missing console and render a
black, unresponsive window. The package now uses `UseShellExecute = true` and quotes the
arguments itself.

### No launcher executable required

The Windows path used to go through an external `NvimUnity.exe`, which had to be compiled
and copied by hand and was a second place where the path could be mangled. The package now
starts Neovim directly. `IsNvimUnityDefaultEditor()` accepts a bare `nvim.exe`, and
`Installations` offers `nvim.exe` first.

### Null-safe installation paths

Unity's `CodeEditor.AddIfPathExists()` calls `Dictionary.ContainsKey(path)` and throws
`ArgumentNullException` on a null key, which spams the console or hangs the Preferences
window (upstream issues #39 / #41). `Installations` never returns a null path.

### Configurable Neovim path and socket

`Edit` → `Preferences` → **Neovim Settings**, or edit `config.json` directly:

| Platform | Location |
|---|---|
| Windows | `%APPDATA%\NvimUnity\config.json` |
| macOS | `~/Library/Application Support/NvimUnity/config.json` |
| Linux | `$XDG_CONFIG_HOME/NvimUnity/config.json` |

```json
{
  "last_project": "D:\\Unity\\PROGRAM\\Test project 2",
  "neovim_path": "",
  "socket": ""
}
```

The Neovim binary is resolved in this order: `neovim_path` → `NVIM_PATH` → well-known
locations (including portable installs on every fixed drive) → `PATH`. A configured path
that does not exist logs a warning and falls back instead of failing to start.

### Diagnostics

Set `NVIMUNITY_DEBUG=1` to log the resolved paths, socket state and full argument list:

```powershell
[Environment]::SetEnvironmentVariable("NVIMUNITY_DEBUG", "1", "User")
```

Restart Unity afterwards.


## 📦 Repository layout

```
Editor/  Runtime/      Unity package (C#)
lua/unity/             Neovim-side plugin, from nvim-unity-sync
launcher/              Optional launcher: C# for Windows, shell for Unix
```

The launcher is no longer needed on Windows. It remains for Linux and macOS, where Neovim
must start inside the calling terminal and only a shell `exec` can do that. See
[launcher/README.md](launcher/README.md).


## 📂 Installation

### Unity

Add the package to `Packages/manifest.json`, then select Neovim under
`Edit` → `Preferences` → `External Tools`. See [Quick start](#-quick-start-this-fork)
for the two ways to reference it (local folder or Git).

### 🪟 Windows

Nothing else to install. The package starts Neovim directly, so the old
`nvimunity-setup.exe` installer is no longer required.

### 🐧 Linux and 🍎 macOS

These platforms use the shell launcher, because Neovim must start inside the calling
terminal and only a shell `exec` can do that. Copy
[`launcher/unix/nvimunity.sh`](launcher/unix/nvimunity.sh) somewhere on your `PATH` and
make it executable:

```bash
cp launcher/unix/nvimunity.sh ~/.local/bin/nvimunity
chmod +x ~/.local/bin/nvimunity
```

It reads the same `config.json` as the Unity package, so `neovim_path` and `socket` apply
to both sides.

### Optional: build the launcher

Only needed if you want a standalone launcher binary:

```bash
cd launcher
./build.sh              # current OS
./build.sh all          # win-x64, linux-x64, osx-x64, osx-arm64
```



  <details>

  <summary>Sample derivation</summary>

  ``` nix
  {
    lib,
    makeWrapper,
    runCommand,
    bash,
    jq,
  }:
    let
      # Make sure to place nvimunity in the same directory as this derivation, or adjust the following path
      src = ./nvimunity.sh:
      binName = "nvimunity";
      deps = [
        bash
        jq
      ];
    in
    runCommand "${binName}"
      {
        nativeBuildInputs = [ makeWrapper ];
        meta = {
          mainProgram = "${binName}";
        };
      }
      ''
        mkdir -p $out/bin
        install -m +x ${src} $out/bin/${binName}
        wrapProgram $out/bin/${binName} \
          --prefix PATH : ${lib.makeBinPath deps}
      ''
  ```

  To include the derivation make sure to add `(callPackage ./nvimunity.nix {})`to your system or user packages (assuming that is the correct filepath). 

  </details>

> 🚀 Tip: hold **Shift** while launching to also `cd` into the last Unity project.

### Unity

1. Add the package to `Packages/manifest.json` — see
   [Quick start](#-quick-start-this-fork).
2. Go to `Edit` → `Preferences` → `External Tools` and select **Neovim Code Editor**.
   No need to browse for an executable.

### Neovim (Lua)

The Neovim-side plugin now lives in this repository under [`lua/unity/`](lua/unity).
It keeps your `.csproj` up to date when creating, renaming or deleting `.cs` files in
Neovim, even while Unity is closed:

```lua
{
  "Saltyfish-123/nvim-unity",
  lazy = false,
  config = function()
    require("unity.plugin").setup()
  end,
}
```

Requires [nvim-tree](https://github.com/nvim-tree/nvim-tree.lua), which the plugin
subscribes to for file events.

## Usage

### Open Files from Unity
- Click in a `.cs` file in Unity and it will open in Neovim, simple like that.
- All files from the same project share a terminal.

### Regenerate Project Files
- From Unity: `Preferences > External Tools > Regenerate Project Files`
- From Tools Menu: `Tools > Neovim Code Editor > Regenerate Project Files`

## 🧠 Recommended Configuration

- [Neovim](https://neovim.io/) *(required)*
- [NvChad](https://nvchad.com/) as your Neovim base, with:
  - LSP  
  - Lazy.nvim  
  - Mason.nvim  
  - Telescope  
  - GitSigns  
  - Tabs for multi-file editing


### 🔧 LSP Setup for C#

Install `omnisharp` using [mason.nvim](https://github.com/williamboman/mason.nvim), it requires .Net installed.

```lua
local lspconfig = require("lspconfig")
lspconfig.omnisharp.setup {
  on_attach = nvlsp.on_attach,
  capabilities = nvlsp.capabilities,
  cmd = {
    "dotnet",
    vim.fn.stdpath "data" .. "\\mason\\packages\\omnisharp\\libexec\\OmniSharp.dll",
  },
  settings = {
    FormattingOptions = {
      EnableEditorConfigSupport = false,
      OrganizeImports = true,
    },
    Sdk = {
      IncludePrereleases = true,
    },
  },
}
```

> ⚠️ Omnisharp requires `.csproj` and `.sln` in the root folder — make sure to use "Regenerate Project Files" if missing. *It may take a second or two to attach into your working buffer.


### 🌲 Treesitter Setup 

```lua
{
  "nvim-treesitter/nvim-treesitter",
  opts = {
    ensure_installed = {
      "c_sharp",
    },
  },
}
```

Then run `:TSInstall` in Neovim.


### 🤖 Copilot (Optional)

```lua
{
  "github/copilot.vim",
  lazy = false,
  config = function()
    vim.g.copilot_no_tab_map = true
    vim.g.copilot_assume_mapped = true
  end,
}
```

In `mappings.lua` (NvChad):

```lua
map("i", "<C-l>", function()
  vim.fn.feedkeys(vim.fn["copilot#Accept"](), "")
end, { desc = "Copilot Accept", noremap = true, silent = true })
```

### 🧬 Vim Fugitive for Git (Optional)

```lua
use {
  'tpope/vim-fugitive',
  config = function()
    -- Optional config
  end
}
```

### 📁 Folding with [nvim-ufo](https://github.com/kevinhwang91/nvim-ufo) (Optional)

```lua
{
  "kevinhwang91/nvim-ufo",
  -- your config here
}
```

## 🧩 Unity Snippets

Use [LuaSnip](https://github.com/L3MON4D3/LuaSnip) to insert Unity C# boilerplate. Here is a complete cs.lua to work with Unity -> [cs.lua](https://github.com/Saladin1812/dotfiles/blob/main/.config/nvim/lua/snippets/cs.lua)

### ✍️ Snippet Setup

**Linux/macOS:**

```
~/.config/nvim/lua/snippets/cs.lua
```

**Windows:**

```
C:/Users/YOUR_USERNAME/AppData/Local/nvim/lua/snippets/cs.lua
```

### 🔌 Load Snippets

**Linux/macOS:**

```lua
require("luasnip.loaders.from_lua").load({ paths = "~/.config/nvim/lua/snippets" })
```

**Windows:**

```lua
require("luasnip.loaders.from_lua").lazy_load({
  paths = vim.fn.stdpath("config") .. "/lua/snippets"
})
```

### 🧾 Example Snippets

```lua
-- cs.lua
local ls = require("luasnip")
local s, t, i = ls.snippet, ls.text_node, ls.insert_node

return {
  s("start", { t("void Start() {"), t({"", "    "}), i(1), t({"", "}"}) }),
  s("update", { t("void Update() {"), t({"", "    "}), i(1), t({"", "}"}) }),
  s("awake", { t("void Awake() {"), t({"", "    "}), i(1), t({"", "}"}) }),
  s("fixedupdate", { t("void FixedUpdate() {"), t({"", "    "}), i(1), t({"", "}"}) }),
  s("onenable", { t("void OnEnable() {"), t({"", "    "}), i(1), t({"", "}"}) }),
  s("ondisable", { t("void OnDisable() {"), t({"", "    "}), i(1), t({"", "}"}) }),
  s("ontriggerenter", { t("void OnTriggerEnter(Collider other) {"), t({"", "    "}), i(1), t({"", "}"}) }),
  s("oncollisionenter", { t("void OnCollisionEnter(Collision collision) {"), t({"", "    "}), i(1), t({"", "}"}) }),
  s("serializefield", { t("[SerializeField] private "), i(1, "Type"), t(" "), i(2, "variableName"), t(";") }),
  s("publicfield", { t("public "), i(1, "Type"), t(" "), i(2, "variableName"), t(";") }),
  s("log", { t('Debug.Log("'), i(1, "message"), t('");') }),
  s("class", {
    t("using UnityEngine;"), t({"", ""}),
    t("public class "), i(1, "ClassName"), t(" : MonoBehaviour"),
    t({"", "{"}),
    t({"", "    "}), i(2, "// Your code here"),
    t({"", "}"}),
  }),
}
```

## 🛠️ Known Issues

When you create, delete, or move scripts in Unity, synchronization with the default code editor only happens after the compilation process. So if you open a script before it has been included in the .csproj, you won’t have LSP goodies like code completion.

The fastest workflow: First open your project in unity it will automatically generates the .csproj for you. If you don't want to wait for compilation, create .cs files directly in Neovim (e.g., using nvim-tree or an LSP action like "move to its own file") with the Neovim-side plugin installed. And if for some reason any script is not included in the project, run `:Usync` to sync all .cs files in the Assets folder. Once you have the .csproj already generated, you can edit your code without Unity if you wish.

### No highlighting or completion after opening a file

This fork re-runs filetype detection automatically, so it should not happen. If it does,
check whether a dashboard plugin shows itself on `VimEnter` and switches away from the
file — that plugin needs to skip buffers that already have a name.

### Several Neovim instances fighting over the socket

Only one Neovim instance can own the socket. If you start a second one by hand, the
`--remote-send` from Unity will fail to reach it. Close the extra instances:

```powershell
Get-Process nvim -ErrorAction SilentlyContinue | Stop-Process -Force
```

## ⚡ Final Note

Neovim is a blazing-fast editor. With NvChad + LSP + this Unity integration, it becomes a powerful Unity dev environment.

## 🧑 Contributing

PRs, issues, ideas welcome! This project is evolving – help shape it 🚀

## 📄 License

This project is licensed under the [MIT License](./LICENSE).
