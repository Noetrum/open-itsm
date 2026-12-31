# Azure connector

The connector keeps the virtual machines in your Azure subscriptions current in the CMDB, without anything installed on them. It's a
separate program that only makes outbound connections, to Azure and to Noetrum, and it can't change anything in Azure.

## What it does

Every hour (`Sync__Interval`) it asks Azure Resource Graph for all virtual machines it may read, and reports them as **Servers**:

| Field | From Azure |
| --- | --- |
| Name, host name | The machine's name in Azure, and the one it calls itself |
| Manufacturer, model | *Microsoft Azure*, and the size, such as `Standard_D4s_v5` |
| Operating system, version | What the VM agent says; until it has run, only Windows or Linux |
| IP address, MAC address | The private address of the primary network interface |
| Disk | The operating system disk and data disks together, when Azure knows both |

Cores, memory and [installed software](cmdb.md#installed-software) aren't in that answer. For those, put the [device agent](device-agent.md) on
the machines, or let the [collector](collector.md) read them.

Machines in *uniform* scale sets, databases, web apps and other services aren't read.

### Machines that are gone

A machine that's no longer in Azure is reported missing, and its item becomes **Inactive**. A stopped machine is still there. If one run
would report more than 10% of the known machines (and more than five), or finds none at all, it reports none and logs an
error: the app registration has probably lost access to a subscription. Raise `Sync__MaxMissingPercent` for a run that should report more.

A machine deleted and made again is another machine, also with the same name.

## Before the first run: avoid duplicates

If the CMDB already has these machines, or the agent or collector reports them too, set these up first:

- an [identification rule](cmdb.md#identification-rules) of **MAC address** on *Hardware*. Azure doesn't know a machine's serial number;
- a [source precedence](cmdb.md#source-precedence) that names each integration, with the agent or collector above this one.

## Set it up

1. **In Entra**, register an app for the connector and add a client secret. It needs no API permissions.
2. **In Azure**, give the app the **Reader** role on the subscriptions or the management group to read. To allow less, make a custom role with
   only `Microsoft.Compute/virtualMachines/read` and `Microsoft.Network/networkInterfaces/read`.
3. **In Noetrum**, at **Integrations**, register a client (API key only), add the connector's address to its allowed networks, and
   create an API key. Grant it `cmdb.discover` and nothing else. Keys expire within a year; replace them before then.
4. **Build and run** the connector:

   ```bash
   docker build -f deploy/azure-connector.Dockerfile -t noetrum-azure-connector .
   docker run -d --restart unless-stopped --env-file azure-connector.env noetrum-azure-connector
   ```

Run it with `Sync__DryRun=true` first to see in the log what it would report. Run one copy. If a run fails, the connector logs why
and tries again after five minutes.

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `Azure__TenantId` | (required) | The tenant's id (a GUID, not a domain name) |
| `Azure__ClientId` | (required) | The app registration's client id |
| `Azure__ClientSecret` | (required) | Its client secret |
| `Azure__Subscriptions__0`, `__1`, ... | | Ids of the subscriptions to read; without any, all that the app may read |
| `Azure__ServerType` | `server` | The type to create: this or another one derived from *Hardware*. Items keep the type they were created with |
| `Azure__Authority` | `https://login.microsoftonline.com/` | Sign-in address, for national clouds |
| `Azure__ManagementUrl` | `https://management.azure.com/` | Azure Resource Manager's address, for national clouds |
| `Sync__Interval` | `01:00:00` | Time between runs (5 minutes to 1 day) |
| `Sync__MakeMissingInactive` | `true` | Make items of machines that are gone Inactive; otherwise it's only recorded |
| `Sync__MaxMissingPercent` | `10` | The share of known machines one run may report missing |
| `Sync__DryRun` | `false` | Log what would be reported and send nothing |

Keep the API key and client secret in a secret store.
