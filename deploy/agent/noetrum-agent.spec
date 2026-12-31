# Packs what build-packages.sh prepared; it defines package_version and package_root.
Name: noetrum-agent
Version: %{package_version}
Release: 1
Summary: Keeps this computer current in Noetrum ITSM
License: GPL-3.0-only
URL: https://github.com/Noetrum/open-itsm
AutoReqProv: no
Requires: glibc >= 2.27, libgcc, libstdc++.so.6()(64bit), ca-certificates, systemd
Requires: (libssl.so.3()(64bit) or libssl.so.1.1()(64bit))

# The program carries .NET behind its own code, and stripping it would cut that off.
%global debug_package %{nil}
%global __os_install_post %{nil}
%global _build_id_links none

%description
Reports the computer's hardware, operating system and installed software to
Noetrum every four hours. It does nothing until it's configured.

%install
cp -a %{package_root}/. %{buildroot}/

%files
%attr(755, root, root) /usr/bin/noetrum-agent
%attr(644, root, root) /usr/lib/systemd/system/noetrum-agent.service
%attr(644, root, root) /usr/lib/systemd/system/noetrum-agent.timer
%attr(-, root, root) /usr/share/doc/noetrum-agent

# The timer isn't started here: the agent needs an address and a key first. After an update it goes on as it was.
%post
[ ! -d /run/systemd/system ] || systemctl daemon-reload || :

%preun
if [ "$1" = 0 ] && [ -d /run/systemd/system ]; then systemctl disable --now noetrum-agent.timer || :; fi

%postun
[ ! -d /run/systemd/system ] || systemctl daemon-reload || :
