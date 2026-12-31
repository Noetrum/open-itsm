# Device agent

The agent runs on Windows, macOS and Linux computers and keeps them current in the CMDB, wherever they are. It suits laptops
that are rarely on the office network, which the [discovery collector](collector.md) can't reach.

It's one program without a service of its own: the system's scheduler starts it every four hours, it reports the computer and
stops. It only makes outbound connections to Noetrum, reads and never changes the computer's settings, and takes no commands
from the server.

## What it reports

Name, serial number, maker, model, network address, MAC address, operating system and version, disk, cores, memory and whether
it's virtual, and which software is installed. It doesn't report who uses the computer, or any files.

[Installed software](cmdb.md#installed-software) is what's there for everyone who uses the computer. What people installed only for
themselves isn't reported. To leave software out altogether, set `Agent:ReportSoftware` to `false`.

| System | Software |
| --- | --- |
| Windows | Programs under **Installed apps**, without parts and updates of other programs, or apps from the Microsoft Store |
| macOS | Applications in the shared Applications folder, by name and version; their publisher isn't known |
| Linux | Packages of `dpkg`, `rpm`, `apk` or `pacman`; not snaps, Flatpaks or containers |

Workstations, laptops and Macs become **Computers**, servers and virtual machines **Servers**. A computer is recognised by its serial
number, or else a hash of its machine id, or else a MAC address. To see what a computer would report, without sending anything,
run this as an administrator:

```bash
noetrum-agent --Agent:DryRun=true --Noetrum:Url=https://itsm.example.com
```

## Before the rollout

1. **Avoid duplicates.** If the CMDB already has these computers, set [identification rules](cmdb.md#identification-rules) on *Hardware*
   first: serial number, then MAC address. If the collector or the [Intune connector](intune-connector.md) reports them too, set a
   [source precedence](cmdb.md#source-precedence) that names both, or the devices are refused.
2. **Create the fleet** and an enrolment key, as described under [Device agents](integrations.md#device-agents).
3. **Get the packages** from the project's [releases](https://github.com/Noetrum/open-itsm/releases), once there is one for the agent, or
   **build the program** yourself for each system: `win-x64`, `win-arm64`, `osx-arm64`, `osx-x64`, `linux-x64` or `linux-arm64`. It's about
   50 MB and needs no .NET on the computer.

   ```bash
   dotnet publish src/Connectors/Noetrum.Connectors.Agent -c Release -r win-x64 --self-contained \
     -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true
   ```

   For Windows, build an installer instead, in PowerShell on Windows. This makes an `.msi` in `artifacts/packages`:

   ```powershell
   deploy/agent/windows/build-msi.ps1 -Version 0.1.0 -Architecture x64
   ```

   For Linux, build packages. This makes a `.deb` and an `.rpm` in `artifacts/packages`, and needs `dpkg-deb` and `rpmbuild`:

   ```bash
   deploy/agent/build-packages.sh 0.1.0 x64
   ```

There is no package for macOS and there are no automatic updates yet, and nothing is signed. Sign it with your organisation's certificate
if your computers only run signed programs; macOS needs at least that to run it on other Macs.

## Install

The files are in [`deploy/agent`](../../deploy/agent). The enrolment key is given on standard input, since anyone on the computer can
read a command line.

**Windows** 10 or Server 2016 and later, in PowerShell as an administrator:

```powershell
Start-Process msiexec '/i noetrum-agent_0.1.0_x64.msi /qn' -Wait
Get-Content .\enrolment-key.txt | & "$env:ProgramFiles\Noetrum Agent\noetrum-agent.exe" configure --Noetrum:Url=https://itsm.example.com
Start-ScheduledTask 'Noetrum Agent'
```

The installer puts the program in `C:\Program Files\Noetrum Agent` and adds the scheduled task **Noetrum Agent**, which runs as SYSTEM when
the computer starts and every four hours. Until the agent is configured, its runs only log that it isn't set up. A newer installer
updates it and keeps its keys and settings. Uninstalling removes the program and the task; delete `C:\ProgramData\Noetrum Agent` yourself to
remove the keys and settings. With Intune or Group Policy, deploy the `.msi` and then a script with the second line.

Without the installer, `install.ps1` does the same with `noetrum-agent.exe` beside it. The installer takes over from it.

```powershell
.\install.ps1 -Url https://itsm.example.com -EnrolmentKeyFile .\enrolment-key.txt
```

**Linux** with systemd (Debian 12, Ubuntu 22.04, RHEL 8, SUSE 15 SP4 or later), as root, with the package for the system:

```bash
apt install ./noetrum-agent_0.1.0_amd64.deb        # or: dnf install ./noetrum-agent-0.1.0-1.x86_64.rpm
noetrum-agent configure --Noetrum:Url=https://itsm.example.com < enrolment-key.txt
systemctl enable --now noetrum-agent.timer
```

The package doesn't start anything by itself, since the agent needs its address and key first. An update keeps the timer, keys and settings.
Removing the package stops the timer; `apt purge` also deletes the keys and settings. With `rpm`, delete `/var/lib/noetrum-agent` yourself.

If you installed the agent by hand before, first delete `/usr/local/bin/noetrum-agent` and `/etc/systemd/system/noetrum-agent.*`, which
would be used instead of the package's. Its keys and settings stay.

**macOS**, as root:

```bash
install -m 755 noetrum-agent /usr/local/bin/
install -m 644 -o root -g wheel com.noetrum.agent.plist /Library/LaunchDaemons/
noetrum-agent configure --Noetrum:Url=https://itsm.example.com < enrolment-key.txt
launchctl bootstrap system /Library/LaunchDaemons/com.noetrum.agent.plist
```

Delete your copy of the enrolment key from the computer afterwards. The agent deletes its own once the computer is enrolled.

To update, install the newer package, or on macOS replace the program.

## Keys and settings

They're in a directory that only administrators can read: `C:\ProgramData\Noetrum Agent`, `/Library/Application Support/Noetrum Agent` or
`/var/lib/noetrum-agent`. The agent refuses to use one that others can read or write.

The agent renews the computer's key halfway through its life, after 45 days by default. A computer that stays off until its key
expires has to enrol again, so give it an enrolment key again with `configure`.

**Don't put an enrolled agent in a disk image.** Configure it on each computer, or in the image without ever running it. The agent does
notice a different serial number or machine id and enrols again, but needs an enrolment key for that.

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum:Url` | (required) | Noetrum's address, https only. `configure` saves it |
| `Agent:RandomDelay` | `00:00:00` | Waits up to this long before it starts, so computers don't all call at once |
| `Agent:DryRun` | `false` | Logs what would be reported and sends nothing |
| `Agent:ReportSoftware` | `true` | Reports installed software too |
| `Agent:StatePath` | see above | Another directory for keys and settings |
| `Types:Computer`, `Types:Server` | `computer`, `server` | The types to create, such as your own `laptop` |

Give them as `--Name=value`, or as environment variables with `__` for the colon.

## When it doesn't work

Look at the log: `journalctl -u noetrum-agent`, `/var/log/noetrum-agent.log` on macOS, or on Windows the Application event log, source
**.NET Runtime**. The program exits with 0 when it worked, 1 when it failed and 2 when it isn't set up right.

| Message | Meaning |
| --- | --- |
| This device can't enrol | It already did, or was blocked. After a reinstall, **Release** it on the client's page |
| Doesn't accept the enrolment key | The key expired or was revoked, or the client is disabled |
| No longer accepts a key | The device was released or blocked, its key expired, or [someone else renewed it](integrations.md#device-agents) |
| Network not allowed | The computer's address isn't in the client's allowed networks |
| Refused the installed software | The computer itself was reported. With status 404, the server is older than the agent |
| Refused the report | Often another integration has the item: set a source precedence |

A computer that stops reporting isn't marked as gone. Find those with the CMDB page's filter for items not seen lately.
