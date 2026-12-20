#!/usr/bin/env bash
# Build the NyanDesk Linux artifacts into a versioned output directory.
#
# Layout (never write directly into dist_linux/):
#   dist_linux/<version>/service/            self-contained service host
#   dist_linux/<version>/host/               self-contained GTK/WebKitGTK desktop host + web bundle
#   dist_linux/<version>/provenance.json     build provenance (Spec §27.3)
#   dist_linux/<version>/sha256sums.txt
#
# Usage:
#   build/linux_build.sh [--version <version>] [--dev] [--no-restore]
#
# The version must match the commit title ({version}-{6-char sha}), e.g.
# 0.0.1-alpha-1a2b3c. --dev allows a dirty worktree for local verification and
# records gitDirty=true so the artifact can never be mistaken for a release.
# The web bundle must already exist in web/dist (run build/web_build.sh first).
set -euo pipefail

root_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dotnet_bin="${DOTNET:-dotnet}"
runtime="linux-x64"
framework="net10.0"
version=""
allow_dirty="false"
no_restore="false"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --version) version="${2:?--version requires a value}"; shift 2 ;;
    --dev) allow_dirty="true"; shift ;;
    --no-restore) no_restore="true"; shift ;;
    --runtime) runtime="${2:?--runtime requires a value}"; shift 2 ;;
    -h|--help)
      sed -n '2,16p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
      exit 0
      ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done

cd "$root_dir"

if ! command -v "$dotnet_bin" >/dev/null 2>&1; then
  echo "dotnet was not found. Set DOTNET=/path/to/dotnet." >&2
  exit 3
fi

short_sha="$(git rev-parse --short=6 HEAD)"
branch="$(git rev-parse --abbrev-ref HEAD)"
version="${version:-0.0.1-alpha-$short_sha}"

if [[ "$allow_dirty" != "true" ]]; then
  dirty_files="$(git status --porcelain --untracked-files=all | grep -v -E '^\?\? dist_' || true)"
  if [[ -n "$dirty_files" ]]; then
    echo "The worktree is dirty; commit or stash before building a release artifact:" >&2
    echo "$dirty_files" >&2
    exit 4
  fi
  git_dirty="false"
else
  git_dirty="true"
fi

if [[ ! -f "$root_dir/web/dist/index.html" ]]; then
  echo "web/dist/index.html is missing; run build/web_build.sh first." >&2
  exit 5
fi

out_dir="$root_dir/dist_linux/$version"
service_dir="$out_dir/service"
host_dir="$out_dir/host"
rm -rf "$out_dir"
mkdir -p "$service_dir" "$host_dir"

echo "==> Publishing NyanDesk.Service $version ($runtime, self-contained)"
publish_args=(
  publish src/NyanDesk.Service/NyanDesk.Service.csproj
  -c Release
  -f "$framework"
  -r "$runtime"
  --self-contained true
  -p:PublishSingleFile=true
  -p:IncludeNativeLibrariesForSelfExtract=true
  -p:DebugType=None
  -p:Version="$version"
  -o "$service_dir"
)
if [[ "$no_restore" == "true" ]]; then
  publish_args+=(--no-restore)
fi
"$dotnet_bin" "${publish_args[@]}"

echo "==> Publishing NyanDesk.Shell.Linux $version ($runtime, self-contained, web bundle)"
host_publish_args=(
  publish src/NyanDesk.Shell.Linux/NyanDesk.Shell.Linux.csproj
  -c Release
  -f "$framework"
  -r "$runtime"
  --self-contained true
  -p:PublishSingleFile=true
  -p:IncludeNativeLibrariesForSelfExtract=true
  -p:DebugType=None
  -p:Version="$version"
  -o "$host_dir"
)
if [[ "$no_restore" == "true" ]]; then
  host_publish_args+=(--no-restore)
fi
"$dotnet_bin" "${host_publish_args[@]}"

if [[ ! -f "$host_dir/web/index.html" ]]; then
  echo "The published host is missing its web bundle ($host_dir/web/index.html)." >&2
  exit 6
fi

echo "==> Writing provenance"
dotnet_version="$("$dotnet_bin" --version)"
built_at="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
builder="$(id -un)@$(hostname)"
cat >"$out_dir/provenance.json" <<JSON
{
  "schemaVersion": 1,
  "product": "NyanDesk",
  "components": ["NyanDesk.Service", "NyanDesk.Shell.Linux", "web"],
  "version": "$version",
  "buildNumber": "$(date -u +%Y%m%d%H%M%S)",
  "gitCommit": "$short_sha",
  "gitBranch": "$branch",
  "gitDirty": $git_dirty,
  "builtAt": "$built_at",
  "builder": "$builder",
  "platform": "$runtime",
  "toolchain": { "dotnet": "$dotnet_version", "os": "$(uname -sr)" },
  "certificate": null,
  "crypto": "Ed25519 device identity; AES-256-GCM local secrets; HMAC-SHA256 IPC"
}
JSON

echo "==> Writing checksums"
(
  cd "$out_dir"
  find service host -type f -print0 | sort -z | xargs -0 sha256sum >sha256sums.txt
  sha256sum provenance.json >>sha256sums.txt
)

echo "Artifact: $out_dir"
