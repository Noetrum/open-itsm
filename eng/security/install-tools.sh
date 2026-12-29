#!/usr/bin/env bash
# Installs the pinned security scanners into a private directory. Safe to repeat: tools already there are kept.
# To upgrade, change a version and its SHA-256 together.
set -euo pipefail

TOOLS_DIR="${NOETRUM_SECURITY_TOOLS:-$HOME/.cache/noetrum-security}"
GITLEAKS_VERSION=8.30.1
GITLEAKS_SHA256=551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb
OSV_VERSION=2.8.1
OSV_SHA256=57f5f728d1d2e5fe74c38e9e900d3ce707316b206360cfc3a798eb997d183b1f
SEMGREP_VERSION=1.190.0
SCHEMATHESIS_VERSION=4.36.5

bin="$TOOLS_DIR/bin"
mkdir -p "$bin"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

fetch() { # url sha256 destination
  curl -fsSL --retry 3 -o "$3" "$1"
  echo "$2  $3" | sha256sum --check --quiet
}

if [[ "$("$bin/gitleaks" version 2>/dev/null)" != "$GITLEAKS_VERSION" ]]; then
  fetch "https://github.com/gitleaks/gitleaks/releases/download/v$GITLEAKS_VERSION/gitleaks_${GITLEAKS_VERSION}_linux_x64.tar.gz" \
    "$GITLEAKS_SHA256" "$work/gitleaks.tar.gz"
  mkdir "$work/gitleaks"
  tar -xzf "$work/gitleaks.tar.gz" -C "$work/gitleaks" gitleaks
  install -m 0755 "$work/gitleaks/gitleaks" "$bin/gitleaks"
fi

if ! "$bin/osv-scanner" --version 2>/dev/null | grep -qF "$OSV_VERSION"; then
  fetch "https://github.com/google/osv-scanner/releases/download/v$OSV_VERSION/osv-scanner_linux_amd64" \
    "$OSV_SHA256" "$work/osv-scanner"
  install -m 0755 "$work/osv-scanner" "$bin/osv-scanner"
fi

export UV_TOOL_DIR="$TOOLS_DIR/uv" UV_TOOL_BIN_DIR="$bin"
uv tool install --quiet "semgrep==$SEMGREP_VERSION"
uv tool install --quiet "schemathesis==$SCHEMATHESIS_VERSION"

echo "Security tools are in $bin"
