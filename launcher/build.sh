# Builds the NvimUnity launcher for every supported platform.
#
# Usage:
#   ./build.sh              # build for the current OS
#   ./build.sh all          # build Windows + Linux + macOS
#   ./build.sh win-x64      # build one specific runtime

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$SCRIPT_DIR/NvimUnity.Launcher/NvimUnity.Launcher.csproj"
OUT="$SCRIPT_DIR/dist"

build_one() {
  local rid="$1"
  echo "==> building $rid"
  dotnet publish "$PROJECT" \
    -c Release \
    -r "$rid" \
    -p:PublishSingleFile=true \
    -p:SelfContained=true \
    -p:PublishTrimmed=false \
    -o "$OUT/$rid"
  echo "    done: $OUT/$rid"
}

target="${1:-current}"

case "$target" in
  all)
    build_one win-x64
    build_one linux-x64
    build_one osx-x64
    build_one osx-arm64
    ;;
  current)
    case "$(uname -s)" in
      Linux*)   build_one linux-x64 ;;
      Darwin*)  build_one osx-arm64 ;;
      MINGW*|MSYS*|CYGWIN*) build_one win-x64 ;;
      *) echo "unknown OS: $(uname -s)" >&2; exit 1 ;;
    esac
    ;;
  *)
    build_one "$target"
    ;;
esac

echo
echo "Artifacts are in $OUT"
echo "Copy the NvimUnity binary next to your nvim install, or set NVIMUNITY_PATH."
