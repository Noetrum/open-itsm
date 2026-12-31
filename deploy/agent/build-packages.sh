#!/usr/bin/env bash
# Builds the device agent's .deb and .rpm packages for Linux with systemd. Needs the .NET SDK, dpkg-deb and rpmbuild.
#   deploy/agent/build-packages.sh <version> <x64|arm64> [output directory]
set -euo pipefail

usage() {
  echo "Usage: $0 <version, such as 0.2.0> <x64|arm64> [output directory]" >&2
  exit 64
}

version="${1:-}"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$ ]] || usage
case "${2:-}" in
  x64) deb_arch=amd64 rpm_arch=x86_64 ;;
  arm64) deb_arch=arm64 rpm_arch=aarch64 ;;
  *) usage ;;
esac
rid="linux-$2"
out="$(mkdir -p "${3:-artifacts/packages}" && cd "${3:-artifacts/packages}" && pwd)"
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
project="$repo/src/Connectors/Noetrum.Connectors.Agent/Noetrum.Connectors.Agent.csproj"

# Both sort a prerelease before its release when it's marked with a tilde.
package_version="${version/-/\~}"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
umask 022

dotnet publish "$project" -c Release -r "$rid" --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -p:Version="$version" -o "$work/publish" --nologo -v quiet

# What both packages install.
root="$work/root"
install -D -m 755 "$work/publish/noetrum-agent" "$root/usr/bin/noetrum-agent"
install -d -m 755 "$root/usr/lib/systemd/system"
sed 's#^ExecStart=/usr/local/bin/#ExecStart=/usr/bin/#' "$here/noetrum-agent.service" >"$root/usr/lib/systemd/system/noetrum-agent.service"
grep -q '^ExecStart=/usr/bin/noetrum-agent$' "$root/usr/lib/systemd/system/noetrum-agent.service"
install -m 644 "$here/noetrum-agent.timer" "$root/usr/lib/systemd/system/"

# The program contains .NET, whose licence asks for its notices to come along.
runtime="$(dotnet msbuild "$project" -p:RuntimeIdentifier="$rid" -getProperty:NuGetPackageRoot)microsoft.netcore.app.runtime.$rid"
runtime="$runtime/$(dotnet msbuild "$project" -p:RuntimeIdentifier="$rid" -getProperty:BundledNETCoreAppPackageVersion)"
doc="$root/usr/share/doc/noetrum-agent"
install -D -m 644 "$repo/LICENSE" "$doc/copyright"
install -m 644 "$runtime/LICENSE.TXT" "$doc/dotnet-license.txt"
install -m 644 "$runtime/THIRD-PARTY-NOTICES.TXT" "$doc/dotnet-third-party-notices.txt"

SOURCE_DATE_EPOCH="$(git -C "$repo" log -1 --format=%ct)"
export SOURCE_DATE_EPOCH

deb="$work/deb"
cp -a "$root" "$deb"
install -d -m 755 "$deb/DEBIAN"
install -m 755 "$here/deb/postinst" "$here/deb/prerm" "$here/deb/postrm" "$deb/DEBIAN/"
cat >"$deb/DEBIAN/control" <<EOF
Package: noetrum-agent
Version: $package_version
Architecture: $deb_arch
Maintainer: Noetrum contributors
Section: admin
Priority: optional
Homepage: https://github.com/Noetrum/open-itsm
Installed-Size: $(du -sk "$root" | cut -f1)
Depends: libc6 (>= 2.27), libgcc-s1 | libgcc1, libstdc++6, libssl3t64 | libssl3 | libssl1.1, ca-certificates, systemd
Description: Keeps this computer current in Noetrum ITSM
 Reports the computer's hardware, operating system and installed software to
 Noetrum every four hours. It does nothing until it's configured.
EOF
dpkg-deb --root-owner-group --build "$deb" "$out/noetrum-agent_${package_version}_$deb_arch.deb"

rpmbuild -bb --quiet --target "$rpm_arch" \
  --define "_topdir $work/rpm" --define "_rpmdir $out" --define "_build_name_fmt %%{NAME}-%%{VERSION}-%%{RELEASE}.%%{ARCH}.rpm" \
  --define "package_version $package_version" --define "package_root $root" "$here/noetrum-agent.spec"

ls -l "$out"
