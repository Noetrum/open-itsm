# VMware connector

The connector keeps the virtual machines and ESXi hosts in a vCenter current in the CMDB, without anything installed on them. It's a separate
program that only makes outbound connections, to vCenter and to Noetrum, so it can run next to vCenter. It only reads from vCenter.

## What it does

Every hour (`Sync__Interval`) it signs in to vCenter's REST API and reports virtual machines as **Servers** and hosts as **Hypervisor Hosts**:

| Field | From vCenter |
| --- | --- |
| Name | The machine's or host's name in vCenter |
| Serial number, MAC address | What the machine itself sees; the MAC address of its first network adapter |
| Cores, memory, disk | As configured; all virtual disks together |
| Host name, operating system, IP address | What VMware Tools says, so only while the machine runs. The last known values stay |
| Hypervisor | *VMware ESXi*, on hosts |

For a host, vCenter's list only has the name. For its hardware, let the [collector](collector.md) read it. For
[installed software](cmdb.md#installed-software) on the machines, use the [device agent](device-agent.md) or the collector.

### Machines that are gone

A machine or host that's no longer in vCenter is reported missing, and its item becomes **Inactive**. One that's off, or whose host is
disconnected, is still there. If one run would report more than 10% of the known ones (and more than five), or finds none at all, it
reports none and logs an error: the account has probably lost access. Raise `Sync__MaxMissingPercent` for a run that should report more.

Items go by vCenter's own id. A machine keeps it when it's renamed or moved, but gets a new one when it's removed from the inventory and
registered again, or added to another vCenter. The identification rule below then finds its item again.

## Before the first run: avoid duplicates

- Add [identification rules](cmdb.md#identification-rules) of **Serial number** on *Server* and **Name** on *Hypervisor Host*.
- If the agent or collector reports the machines too, add a [source precedence](cmdb.md#source-precedence) that names each integration, with
  the agent or collector above this one.

## Set it up

1. **In vCenter**, make an account for the connector and give it the built-in **Read-only** role on the vCenter object, with *Propagate to
   children*. To leave something out, don't give it the role there.
2. **In Noetrum**, at **Integrations**, register a client (API key only), add the connector's address to its allowed networks, and
   create an API key. Grant it `cmdb.discover` and nothing else. Keys expire within a year; replace them before then.
3. **Trust vCenter's certificate.** Most have one from vCenter's own certificate authority. Download its root certificates from vCenter's start
   page (*Download trusted root CA certificates*) and put the `.crt` file in a folder of its own, here `vcenter-ca`. There's no setting to skip the
   check, because the password would go to whoever answers.
4. **Build and run** the connector:

   ```bash
   docker build -f deploy/vmware-connector.Dockerfile -t noetrum-vmware-connector .
   docker run -d --restart unless-stopped --env-file vmware-connector.env \
     -v "$PWD/vcenter-ca:/vcenter-ca:ro" -e SSL_CERT_DIR=/etc/ssl/certs:/vcenter-ca noetrum-vmware-connector
   ```

Run it with `Sync__DryRun=true` first to see in the log what it would report. If a run fails, the connector logs why and tries again after
five minutes.

Run one copy per vCenter, each with an integration client of its own, since two vCenters use the same ids. vCenter answers with
an error when the account can see more than 4,000 machines. Then run several copies, each with its own client and an account that sees a part.

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `VMware__Url` | (required) | The vCenter server, such as `https://vcenter.example.com`, by the name in its certificate |
| `VMware__UserName` | (required) | The account with its domain, such as `noetrum@vsphere.local` |
| `VMware__Password` | (required) | Its password |
| `VMware__IncludeHosts` | `true` | Report the hosts too |
| `VMware__ServerType` | `server` | The type to create for machines: this or another one derived from *Hardware* |
| `VMware__HostType` | `hypervisor_host` | The type for hosts |
| `Sync__Interval` | `01:00:00` | Time between runs (5 minutes to 1 day) |
| `Sync__MakeMissingInactive` | `true` | Make items of machines that are gone Inactive; otherwise it's only recorded |
| `Sync__MaxMissingPercent` | `10` | The share of known machines one run may report missing |
| `Sync__DryRun` | `false` | Log what would be reported and send nothing |

Keep the API key and password in a secret store.
