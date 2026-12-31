# Google Cloud connector

The connector keeps the Compute Engine instances in your Google Cloud projects current in the CMDB, without anything installed on them. It's a
separate program that only makes outbound connections, to Google and to Noetrum, and it only reads from Google Cloud.

## What it does

Every hour (`Sync__Interval`) it reads all zones of each project and reports the instances as **Servers**:

| Field | From Google Cloud |
| --- | --- |
| Name | The instance's name |
| Host name | The custom host name, if the instance has one. For the others, see [below](#before-the-first-run-avoid-duplicates) |
| Manufacturer, model | *Google Compute Engine*, and the machine type, such as `n2-standard-4` |
| Operating system | From the image of the boot disk, such as *Debian* or *Windows*, without a version. Not known for images without a license |
| IP address | The internal address of the first network interface |
| Memory | That of the machine type |
| Disk | All attached disks together, local SSDs included |

Google doesn't tell the MAC address, serial number, physical cores or [installed software](cmdb.md#installed-software). For those, put the
[device agent](device-agent.md) on the instances, or let the [collector](collector.md) read them.

Databases, Kubernetes clusters, functions and other services aren't read. The nodes of a cluster are instances, so they are.

### Instances that are gone

An instance that was deleted is reported missing, and its item becomes **Inactive**. A stopped instance is still there. If one run
would report more than 10% of the known instances (and more than five), or finds none at all, it reports none and logs an
error. Raise `Sync__MaxMissingPercent` for a run that should report more. If a project or zone can't be read, the run stops
and reports nothing.

## Before the first run: avoid duplicates

If the CMDB already has these instances, or the agent or collector reports them too, set these up first:

- **Host names.** They're the only thing Google Cloud and the other sources both know. Look at one instance with `hostname -f`. If it's like
  `web01.europe-west1-b.c.my-project.internal`, set `Gcp__InternalDns` to `Zonal`; if it's like `web01.c.my-project.internal`, to `Global`.
  Leave it out if host names were changed inside the instances;
- an [identification rule](cmdb.md#identification-rules) of **Host name** on *Hardware*;
- a [source precedence](cmdb.md#source-precedence) that names each integration, with the agent or collector above this one.

## Set it up

1. **In Google Cloud**, make a service account for the connector and a role with only the two permissions it needs. Repeat the last two commands
   for each project:

   ```bash
   gcloud iam service-accounts create noetrum-connector --project my-project
   gcloud iam roles create noetrumConnector --project my-project --permissions compute.instances.list,compute.machineTypes.get
   gcloud projects add-iam-policy-binding my-project --role projects/my-project/roles/noetrumConnector \
     --member serviceAccount:noetrum-connector@my-project.iam.gserviceaccount.com
   ```

   Listing instances also returns their metadata, such as startup scripts. The connector doesn't read, log or send it.
2. **Give the connector credentials.** It looks where every Google Cloud program does:
   - in Google Cloud, attach the service account to the instance, Cloud Run service or Kubernetes service account it runs on. There's no key to
     keep. An instance also needs the `cloud-platform` or `compute.readonly` access scope;
   - elsewhere, mount a workload identity federation file, or a key file if there's no other way, and set `GOOGLE_APPLICATION_CREDENTIALS` to its path.
3. **In Noetrum**, at **Integrations**, register a client (API key only), add the connector's address to its allowed networks, and
   create an API key. Grant it `cmdb.discover` and nothing else. Keys expire within a year; replace them before then.
4. **Build and run** the connector:

   ```bash
   docker build -f deploy/gcp-connector.Dockerfile -t noetrum-gcp-connector .
   docker run -d --restart unless-stopped --env-file gcp-connector.env noetrum-gcp-connector
   ```

Run it with `Sync__DryRun=true` first to see in the log what it would report. Run one copy. If a run fails, the connector logs why
and tries again after five minutes.

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `Gcp__Projects__0`, `__1`, ... | (required) | Ids of the projects to read |
| `Gcp__InternalDns` | `Unknown` | The form of the instances' internal DNS names, to work out host names: `Zonal`, `Global` or `Unknown` |
| `Gcp__ServerType` | `server` | The type to create: this or another one derived from *Hardware*. Items keep the type they were created with |
| `Sync__Interval` | `01:00:00` | Time between runs (5 minutes to 1 day) |
| `Sync__MakeMissingInactive` | `true` | Make items of instances that are gone Inactive; otherwise it's only recorded |
| `Sync__MaxMissingPercent` | `10` | The share of known instances one run may report missing |
| `Sync__DryRun` | `false` | Log what would be reported and send nothing |

Keep the API key and any Google key file in a secret store.
