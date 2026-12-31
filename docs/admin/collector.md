# Discovery collector

The collector finds the switches, printers and computers on your network and keeps them current in the CMDB, without
installing anything on them. It runs inside your network, reads devices over SNMP, SSH and WinRM, and reports what they are to
Noetrum.

It's a separate program that only makes outbound connections: to the addresses you list and to Noetrum. **The passwords
and keys it signs in with stay with it** and are never sent to Noetrum. It only reads from devices, and never changes them.

## What it does

Every six hours (`Scan__Interval`) it tries each address in `Scan__Targets`, with the protocols you gave credentials for:

| Protocol | Finds | Reads |
| --- | --- | --- |
| SNMP v3 or v2c | Switches, routers, firewalls, access points, printers | Name, serial number, maker, model, MAC address, firmware, role |
| SSH | Linux computers and servers | Name, maker, model, MAC address, distribution, disk, cores, memory, whether it's virtual; the serial number with [sudo](#linux-over-ssh) |
| WinRM over HTTPS | Windows computers and servers | The same, with the serial number |

It never contacts an address that isn't in `Scan__Targets`, or that is in `Scan__Exclude`. If a device answers to several
protocols, WinRM counts first, then SSH, then SNMP. A device with several addresses is one item.

With `Ssh__ReadSoftware=true` it also reads which [software](cmdb.md#installed-software) Linux hosts have, from `dpkg`, `rpm`, `apk` or
`pacman`. That needs no extra rights, but a server can have thousands of packages, so give the collector about 1 MB of memory more
for each host. Software on Windows isn't read over WinRM; use the [device agent](device-agent.md) for that.

VMware and Hyper-V hosts and storage aren't read yet.

### What becomes which type

Workstations and laptops become **Computers**, servers and virtual machines **Servers**, and network equipment **Network
Devices**. Computers read only over SNMP count as servers. An item keeps the type it was created with.

Noetrum has no built-in type for printers, so the collector skips them, and other equipment such as power supplies. To
include them, [create a type](configuration.md) under *Hardware* and name its key in `Types__Printer` or `Types__Other`.

### How a device is recognised

By its serial number, or else the operating system's machine id, or else a MAC address: never by its IP address, which can
be another device's tomorrow. A device with none of these is skipped, and the log lists its address. Of the machine id only
a hash is sent. Cloned virtual machines that share a machine id are told apart by their MAC address.

The collector remembers which device had which id in its state directory. **Keep that directory** (a volume, with Docker): if
it's lost, some devices can come back as new items.

### Devices that are gone

A device that hasn't been seen for 30 days (`Scan__MissingAfter`) is reported missing. Its item becomes **Inactive** until it's
seen again. If one run would report more than 10% of the known devices (and more than five), or found no devices at all, it
reports none and logs an error, since the cause is then more likely the collector's own network. Raise
`Scan__MaxMissingPercent` for a run that should report more.

Devices that can no longer be signed in to count as unseen too, so watch the log for refused credentials.

## Before the first run: avoid duplicates

If the CMDB already has these devices, set [identification rules](cmdb.md#identification-rules) on *Hardware* first: serial
number, then MAC address. If another integration, such as the [Intune connector](intune-connector.md), syncs them too, set a
[source precedence](cmdb.md#source-precedence) that names both, or the devices are refused.

Then run it once with `Scan__DryRun=true`. It scans and logs what it would report, and sends nothing.

## Set it up

1. **In Noetrum**, at **Integrations**, register a client (API key only), add the collector's address to its allowed
   networks, and create an API key. Grant it `cmdb.discover` and nothing else. Keys expire within a year; replace them
   before then.
2. **On the devices**, create accounts for the collector that can only read, as described below.
3. **Build and run** it on a machine that reaches the devices and Noetrum:

   ```bash
   docker build -f deploy/collector.Dockerfile -t noetrum-collector .
   docker run -d --restart unless-stopped --env-file collector.env -v noetrum-collector:/state noetrum-collector
   ```

   Without Docker, build one file that needs no .NET on the machine (`win-x64`, `linux-x64`, `linux-arm64`, ...). It reads
   `appsettings.json` from the directory it's started in:

   ```bash
   dotnet publish src/Connectors/Noetrum.Connectors.Collector -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true
   ```

An example `collector.env`:

```ini
Noetrum__Url=https://itsm.example.com
Noetrum__ApiKey=...
Scan__Targets__0=10.0.0.0/24
Scan__Targets__1=10.0.1.10-10.0.1.50
Scan__Exclude__0=10.0.0.13
Snmp__Credentials__0__Name=network
Snmp__Credentials__0__UserName=noetrum
Snmp__Credentials__0__AuthenticationPassword=...
Snmp__Credentials__0__EncryptionPassword=...
```

Run one collector per network with its own client in Noetrum. If two collectors can see the same devices, set a
[source precedence](cmdb.md#source-precedence) that names both.

The collector holds credentials for many machines, so protect the one it runs on accordingly, and keep the credentials in a
secret store. Tell whoever watches the network about it too: a scan looks like one.

## Credentials

Each credential has a `Name`, which the log uses, and optionally `Targets`: the addresses it's tried on. **Set `Targets` where
you can.** Otherwise it's tried on everything that's scanned, and whatever answers on one of those addresses gets to see the
attempt. Several credentials that apply to an address are tried in order.

To keep a wrong password from locking an account, a password is tried on one device at a time until it has worked once, and
after three refusals not again in that run.

### Network devices over SNMP

Use version 3, which signs and encrypts. The collector accepts only v3 users with both an authentication and an encryption
password, of at least 8 characters. Give the user read access to the standard MIBs (`1.3.6.1.2.1`).

`Version=V2c` with a `Community` is there for devices without v3. The community is sent unencrypted to every address the
credential applies to, so limit it with `Targets`, and never use one that can write.

### Linux over SSH

Create a user without special rights and add the collector's public key to it. Prefer a key to a password: a device that
isn't what you think it is can steal a password, but not a key.

**The collector signs in only to hosts whose host key it knows**, from the `known_hosts` file in its state directory. Fill it
from a network you trust, and check the keys:

```bash
ssh-keyscan 10.0.0.5 10.0.0.6 >> known_hosts
```

List addresses, not names. Hashed names (`ssh-keyscan -H`) aren't supported. With `Ssh__TrustNewHosts=true` it trusts each new
host's key the first time and adds it to the file; that is easier, but then use key sign-in only. A key that changed is always
refused, until you remove the old line.

Only root can read the serial number. To include it, set `Ssh__UseSudo=true` and allow exactly this command in sudoers:

```text
noetrum ALL=(root) NOPASSWD: /usr/bin/cat /sys/class/dmi/id/product_serial
```

### Windows over WinRM

The collector uses WinRM only over HTTPS (port 5986), with a certificate that the machine it runs on trusts:

- Enable an HTTPS listener on the computers, with a certificate from your own certificate authority. Group Policy and
  autoenrolment can do that for a domain.
- Add the authority's certificate to the trusted ones of the collector's machine. In the container, mount it and set
  `SSL_CERT_DIR`.
- The addresses need reverse DNS entries, since a certificate is for a name.
- The account must be a member of **Remote Management Users**, with *Enable Account* and *Remote Enable* permission on the WMI
  namespace `root\cimv2`. It needn't be an administrator. If it may not read some class, the log says which, and the rest is
  still reported.

Sign-in uses Kerberos. On Linux that needs an `/etc/krb5.conf` for your domain, and the user name as `user@EXAMPLE.COM`. For
computers outside a domain, set `WinRm__UseNtlm=true`, which replaces Kerberos for all of them; it's weaker, so avoid it where you
can. A collector on Windows chooses between the two itself.

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `Scan__Targets__0`, `__1`, ... | (required) | Networks, ranges or addresses, 65,536 addresses at most |
| `Scan__Exclude__0`, ... | | Addresses to leave alone |
| `Scan__Interval` | `06:00:00` | Time between scans (5 minutes to 1 day) |
| `Scan__Concurrency` | `64` | Addresses scanned at the same time (1 to 512) |
| `Scan__ConnectTimeout` | `00:00:02` | How long to wait for an answer (0.1 to 30 seconds) |
| `Scan__DeviceTimeout` | `00:01:00` | How long reading a device may take per protocol (5 seconds to 10 minutes) |
| `Scan__MissingAfter` | `30.00:00:00` | How long a device must be unseen to be reported missing (at least 1 day) |
| `Scan__MakeMissingInactive` | `true` | Make items of missing devices Inactive; otherwise it's only recorded |
| `Scan__MaxMissingPercent` | `10` | The share of known devices one run may report missing |
| `Scan__DryRun` | `false` | Log what would be reported and send nothing |
| `Scan__StatePath` | `state` | Directory for device ids and SSH host keys (`/state` in the container) |
| `Types__Computer`, `Types__Server`, `Types__NetworkDevice` | `computer`, `server`, `network_device` | The type for each kind of device: one derived from *Hardware* |
| `Types__Printer`, `Types__Other` | | The same for printers and other equipment. Empty skips them |
| `Snmp__Port`, `Ssh__Port`, `WinRm__Port` | `161`, `22`, `5986` | |
| `Snmp__Credentials__0__Name`, `__Targets__0`, ... | | See [Credentials](#credentials); the same for `Ssh` and `WinRm` |
| `Snmp__Credentials__0__Version` | `V3` | `V3` or `V2c` |
| `Snmp__Credentials__0__UserName`, `__AuthenticationPassword`, `__EncryptionPassword` | | For `V3` |
| `Snmp__Credentials__0__Authentication` | `Sha256` | `Sha256`, `Sha384`, `Sha512` or, for older devices, `Sha1` |
| `Snmp__Credentials__0__Encryption` | `Aes128` | `Aes128`, `Aes192` or `Aes256` |
| `Snmp__Credentials__0__Community` | | For `V2c` |
| `Ssh__Credentials__0__UserName` | | With either `PrivateKeyFile` (and `PrivateKeyPassphrase`) or `Password` |
| `Ssh__KnownHostsFile` | `known_hosts` in the state directory | Hosts that may be signed in to |
| `Ssh__TrustNewHosts` | `false` | Trust and remember a host's key the first time |
| `Ssh__ReadSoftware` | `false` | Also read the installed packages |
| `Ssh__UseSudo` | `false` | Read the serial number with `sudo` |
| `WinRm__Credentials__0__UserName`, `__Password` | | `user@EXAMPLE.COM` or `DOMAIN\user` |
| `WinRm__UseNtlm` | `false` | On Linux and macOS, use NTLM instead of Kerberos |

If a scan fails, the collector logs why and tries again after five minutes. Set `Logging__LogLevel__Noetrum=Debug` to see
which addresses answered to what.
