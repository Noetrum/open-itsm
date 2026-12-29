# Microsoft Intune connector

The Intune connector keeps computers, phones and tablets in the CMDB current from Microsoft Intune: what they are, their
serial numbers, who uses them, and which ones are gone.

It's a separate program that reads Microsoft Graph and calls Noetrum's public API, so it can run anywhere that reaches
both. It never writes to Intune.

## What it does

Every hour (`Sync__Interval`) it reads the devices Intune manages and creates or updates a configuration item for each:

- Windows, macOS, Linux and ChromeOS devices become **Computers**, and iOS, iPadOS and Android devices **Mobile
  Devices**. A device whose operating system Intune doesn't know is skipped until it does.
- It fills in the name, serial number, manufacturer, model, operating system and version, Wi-Fi MAC address, disk size,
  and for mobile devices the IMEI and phone number.
- **Used by** is the device's primary user in Intune. It's cleared if there is none, or if that person isn't in Noetrum.

Everything else on the item is yours: asset tag, location, support group, warranty, description and status stay as people
set them, and so does a field Intune has no value for. Changes to the fields listed above are overwritten at the next run.

**Personal devices are left out** unless you set `Intune__IncludePersonal=true`. Only devices Intune marks as *company*
are synced.

### Devices that are wiped or replaced

A device is recognised by its serial number, because Intune gives it a new id each time it's enrolled. A laptop that is
wiped and issued to someone else stays the same item, with its history. If Intune lists it twice, the enrolment that
synced last counts. Devices without a usable serial number go by Intune's id and become new items when enrolled again.

### Devices that are gone

When a device is no longer in Intune, or became a personal one, its item is made **Inactive** and its page says since when it
has been missing. If the device returns, the item gets its earlier status back, unless someone changed the status in
between.

Intune can be set to remove devices that were offline for long, so a missing laptop may be in a drawer. That's why
items aren't retired by default. Set `Sync__MissingDevices` to `Retired` if removal from Intune means disposal in your
organisation, or to `Keep` to only record it.

If one run would mark more than 10% of the synced items (and more than five) as missing, it marks none and logs an
error, in case Intune was misread or the scope was changed by mistake. Raise `Sync__MaxMissingPercent` for a run that
should remove more.

To stop syncing an item, use **Unlink** on its page. If the device is still in Intune, the next run creates or links an
item for it again.

## Before the first run: avoid duplicates

If the CMDB already has these devices, set an [identification rule](cmdb.md#identification-rules) of **Serial number** on
*Hardware* first. The connector then links each device to the existing item with the same type and serial number instead of
creating another. If another integration already syncs those items, set a [source precedence](cmdb.md#source-precedence) that
names both, or the devices are refused. An item of another type, such as your own *Laptop* type, isn't matched; see `Intune__ComputerType` below.

To fill in **Used by**, people must sign in with Entra's object id, as the
[Entra connector](entra-connector.md#before-you-start-identify-people-by-object-id) needs too
(`Security__SubjectClaimType=oid`). **Noetrum refuses the sync if it uses another claim.** You don't need the Entra connector
itself, but without it only people who have signed in are found.

## Set it up

1. **In Entra**, register an app for the connector and add a client secret. Grant it the Microsoft Graph *application*
   permission `DeviceManagementManagedDevices.Read.All`, with admin consent. Use a separate registration from the Entra
   connector's, so each can read only what it needs. The tenant needs an active Intune license.
2. **In Noetrum**, at **Integrations**, register a client (API key only), add the connector's address to its allowed
   networks, and create an API key. Grant it `cmdb.manage` and nothing else. Keys expire within a year; replace
   them before then.
3. **Build and run** the connector:

   ```bash
   docker build -f deploy/intune-connector.Dockerfile -t noetrum-intune-connector .
   docker run -d --restart unless-stopped --env-file intune-connector.env noetrum-intune-connector
   ```

Run one copy. If a run fails, the connector logs why and tries again after five minutes. A device Noetrum refuses is logged
with the reason, and the others are still synced.

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `Entra__TenantId` | (required) | The tenant's id (a GUID, not a domain name) |
| `Entra__ClientId` | (required) | The app registration's client id |
| `Entra__ClientSecret` | (required) | Its client secret |
| `Entra__Authority` | `https://login.microsoftonline.com/` | Sign-in address, for national clouds |
| `Entra__GraphBaseUrl` | `https://graph.microsoft.com/v1.0/` | Graph address, for national clouds |
| `Intune__IncludePersonal` | `false` | Also sync devices people own, and those Intune doesn't know the owner of |
| `Intune__ComputerType` | `computer` | The type for computers: this or one derived from it. Items keep the type they were created with, so choose before the first run |
| `Intune__MobileType` | `mobile_device` | The same for phones and tablets |
| `Sync__Interval` | `01:00:00` | Time between runs (5 minutes to 1 day) |
| `Sync__MissingDevices` | `Inactive` | What happens to items whose device is gone: `Inactive`, `Retired` or `Keep` |
| `Sync__MaxMissingPercent` | `10` | The share of synced items one run may mark as missing |

Keep the API key and client secret in a secret store.

## Syncing from another device manager

The connector only uses the public API, described under
[Synchronising from other systems](cmdb.md#synchronising-from-other-systems), so any tool with `cmdb.manage` can do the same.
