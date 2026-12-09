#!/usr/bin/env bash
# NvimUnity launcher for Linux and macOS.
#
# Kept as a shell script rather than a compiled binary: on Linux the launcher has to
# start nvim *inside the current terminal*, and a native process cannot reparent itself
# into the calling TTY the way a shell can.
#
# The C# launcher fixes the argument-splitting bug by passing argv directly. A shell
# script has no such luxury, so quoting is done explicitly with "$@" below. That is
# the whole point: the old script built one string and handed it to `eval`, which
# re-split any path containing spaces.

set -u

CONFIG_DIR="${XDG_CONFIG_HOME:-$HOME/.config}/NvimUnity"
CONFIG_FILE="$CONFIG_DIR/config.json"
mkdir -p "$CONFIG_DIR"

if [ ! -f "$CONFIG_FILE" ]; then
  printf '{\n  "last_project": "",\n  "neovim_path": "",\n  "socket": ""\n}\n' > "$CONFIG_FILE"
fi

# Read a string field from config.json without requiring jq.
# Falls back to an empty string if the key is absent or the file is malformed.
read_config() {
  local key="$1"
  if command -v jq >/dev/null 2>&1; then
    jq -r --arg k "$key" '.[$k] // ""' "$CONFIG_FILE" 2>/dev/null || echo ""
  else
    sed -n "s/.*\"$key\"[[:space:]]*:[[:space:]]*\"\([^\"]*\)\".*/\1/p" "$CONFIG_FILE" | head -n 1
  fi
}

LAST_PROJECT="$(read_config last_project)"
CONFIGURED_NVIM="$(read_config neovim_path)"
CONFIGURED_SOCKET="$(read_config socket)"

# Arguments arrive already separated; "$@" below preserves them exactly.
FILE="${1:-}"
LINE="${2:-1}"

if ! [[ "$LINE" =~ ^[1-9][0-9]*$ ]]; then
  LINE="1"
fi

# Socket: config first, then the platform default (must match the Unity package).
if [ -n "$CONFIGURED_SOCKET" ]; then
  SOCKET="$CONFIGURED_SOCKET"
else
  SOCKET="$HOME/.cache/nvimunity.sock"
fi
mkdir -p "$(dirname "$SOCKET")"

# nvim binary: config -> NVIM_PATH -> well-known locations -> PATH.
resolve_nvim() {
  if [ -n "$CONFIGURED_NVIM" ]; then
    local expanded="${CONFIGURED_NVIM/#\~/$HOME}"
    if [ -x "$expanded" ]; then
      echo "$expanded"
      return 0
    fi
    echo "[NvimUnity] configured neovim_path not found: $CONFIGURED_NVIM" >&2
  fi

  if [ -n "${NVIM_PATH:-}" ] && [ -x "$NVIM_PATH" ]; then
    echo "$NVIM_PATH"
    return 0
  fi

  local candidate
  for candidate in \
    /usr/bin/nvim \
    /usr/local/bin/nvim \
    /opt/homebrew/bin/nvim \
    /snap/bin/nvim \
    /run/current-system/sw/bin/nvim \
    "$HOME/.local/bin/nvim" \
    "$HOME/.nix-profile/bin/nvim"; do
    if [ -x "$candidate" ]; then
      echo "$candidate"
      return 0
    fi
  done

  # Last resort: let the OS resolve it from PATH.
  echo "nvim"
}

NVIM_PATH_RESOLVED="$(resolve_nvim)"

if [ -n "${NVIMUNITY_DEBUG:-}" ]; then
  echo "[NvimUnity] file    = '$FILE'" >&2
  echo "[NvimUnity] line    = $LINE" >&2
  echo "[NvimUnity] nvim    = '$NVIM_PATH_RESOLVED'" >&2
  echo "[NvimUnity] socket  = '$SOCKET'" >&2
  echo "[NvimUnity] project = '$LAST_PROJECT'" >&2
fi

# Build argv as an array. Quoting every element is what keeps a path such as
# "/home/me/Unity Projects/Game/Assets/A.cs" in one piece.
#
# The file is opened with `--cmd "execute 'edit' fnameescape('<path>')"`: nvim does its
# own escaping, so we do not have to guess quoting rules, and --cmd runs before VimEnter
# so a dashboard plugin cannot switch away from the file afterwards.
ARGS=(--listen "$SOCKET")

if [ -n "$FILE" ]; then
  ARGS+=(--cmd "execute 'edit' fnameescape('$FILE')")
  # Re-run filetype detection once plugins are loaded: --cmd runs before the plugin
  # manager registers its FileType autocmds, so without this the buffer gets no
  # treesitter highlighting and no language server.
  ARGS+=(--cmd "autocmd VimEnter * ++once lua vim.schedule(function() vim.cmd('filetype detect') end)")
fi

ARGS+=("+$LINE")

# Shift held -> also cd into the last Unity project.
# xdotool can only synthesise a press, so this is best-effort and off by default.
SHIFT_PRESSED=false
if [ "${NVMUNITY_ASSUME_SHIFT:-}" = "1" ]; then
  SHIFT_PRESSED=true
fi

if [ "$SHIFT_PRESSED" = true ] && [ -n "$LAST_PROJECT" ]; then
  ARGS+=(--cmd "cd \"$LAST_PROJECT\"")
fi

if [ -n "${NVIMUNITY_DEBUG:-}" ]; then
  echo "[NvimUnity] argv    = ${ARGS[*]}" >&2
fi

# exec replaces the shell, so nvim inherits this terminal directly.
exec "$NVIM_PATH_RESOLVED" "${ARGS[@]}"
