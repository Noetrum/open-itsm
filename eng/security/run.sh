#!/usr/bin/env bash
# Runs every automated security check, side by side, and sums them up. Takes two to three minutes.
#   eng/security/run.sh [--skip-build]
# Needs NOETRUM_TEST_POSTGRES (a server whose user may create databases). Reports go to artifacts/security/<time>.
# Package names go to osv.dev and scan rules come from semgrep.dev; no source code leaves this machine.
# Exits 0 when everything passed, 1 when a check found something, 2 when one couldn't run.
# shellcheck disable=SC2317  # the checks are started by name, in the loop
set -uo pipefail
cd "$(dirname "$0")/../.." || exit 2

: "${NOETRUM_TEST_POSTGRES:?Set NOETRUM_TEST_POSTGRES, for example Host=127.0.0.1;Port=5433;Username=postgres}"
bin="${NOETRUM_SECURITY_TOOLS:-$HOME/.cache/noetrum-security}/bin"
out="artifacts/security/$(date -u +%Y%m%d-%H%M%S)"
mkdir -p "$out"

eng/security/install-tools.sh || exit 2
if [[ "${1:-}" != "--skip-build" ]]; then
  # The solution includes the penetration test and the server it attacks.
  dotnet build -v q --nologo >"$out/build.txt" 2>&1 || {
    tail -20 "$out/build.txt"
    exit 2
  }
fi

pentest=(dotnet eng/security/Noetrum.PenTest/bin/Debug/net10.0/Noetrum.PenTest.dll --root .)

attacks() { "${pentest[@]}" --output "$out/pentest" >"$out/pentest.txt" 2>&1; }
fuzz() { "${pentest[@]}" --output "$out/fuzz" --only fuzz --fuzzer "$bin/schemathesis" >"$out/fuzz.txt" 2>&1; }

# Secrets in any commit, on any branch.
secrets() {
  "$bin/gitleaks" git --no-banner --redact --exit-code 1 --report-path "$out/gitleaks.json" . >"$out/secrets.txt" 2>&1
}

dependencies() {
  "$bin/osv-scanner" scan source --recursive --format json --output-file "$out/osv.json" . >"$out/dependencies.txt" 2>&1
}

code() {
  "$bin/semgrep" scan --metrics off --disable-version-check --quiet --json --output "$out/semgrep.json" \
    --config p/csharp --config p/typescript --config p/react --config p/dockerfile --config p/github-actions \
    --config p/security-audit --config p/secrets . >"$out/code.txt" 2>&1 || return 2
  jq -r '.results[] | "\(.check_id) \(.path)"' "$out/semgrep.json" | sort -u |
    grep -vxFf <(grep -v '^#' eng/security/accepted-findings.txt) >>"$out/code.txt"
  [[ ! -s "$out/code.txt" ]]
}

declare -A jobs
for check in attacks fuzz secrets dependencies code; do
  "$check" &
  jobs[$check]=$!
done

worst=0
echo
for check in attacks fuzz secrets dependencies code; do
  wait "${jobs[$check]}"
  code=$?
  case $code in
    0) verdict="passed" ;;
    1) verdict="FOUND SOMETHING" ;;
    *)
      verdict="COULDN'T RUN ($code)"
      code=2
      ;;
  esac
  printf '%-14s %s\n' "$check" "$verdict"
  if ((code > worst)); then worst=$code; fi
done

grep -hE '^(warn|fail)' "$out/pentest.txt" "$out/fuzz.txt" | cut -c1-400
[[ -s "$out/code.txt" ]] && head -20 "$out/code.txt"
echo "Reports: $out"
exit "$worst"
