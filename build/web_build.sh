#!/usr/bin/env bash
# Build the shared NyanDesk web UI (TypeScript + Vite) into web/dist.
#
# The same bundle is consumed twice:
#   - embedded by the Linux WebView host (copied next to the host binary)
#   - served by NyanDesk.Server under /app/ for the browser remote console
#
# Usage:
#   build/web_build.sh [--skip-tests] [--no-install]
set -euo pipefail

root_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
web_dir="$root_dir/web"
skip_tests="false"
no_install="false"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --skip-tests) skip_tests="true"; shift ;;
    --no-install) no_install="true"; shift ;;
    -h|--help)
      sed -n '2,10p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
      exit 0
      ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done

if ! command -v npm >/dev/null 2>&1; then
  echo "npm was not found; Node.js 22.12+ is required to build the web UI." >&2
  exit 3
fi

cd "$web_dir"

if [[ "$no_install" != "true" ]]; then
  if [[ -f package-lock.json ]]; then
    npm ci --no-audit --no-fund
  else
    npm install --no-audit --no-fund
  fi
fi

echo "==> Licence gate (npm)"
npm run licenses

if [[ "$skip_tests" != "true" ]]; then
  echo "==> Unit tests"
  npm run test
fi

echo "==> Production bundle"
npm run build

if [[ ! -f "$web_dir/dist/index.html" ]]; then
  echo "web/dist/index.html is missing after the build." >&2
  exit 4
fi

echo "Bundle: $web_dir/dist"
