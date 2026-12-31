# Jamf connector

The connector keeps the Macs, iPhones, iPads and Apple TVs you manage in Jamf Pro current in the CMDB. It's a separate program that only
makes outbound connections, to Jamf Pro and to Noetrum, and it only reads from Jamf Pro.

## What it does

Every hour (`Sync__Interval`) it reads all devices from the Jamf Pro API. Macs become **Computers** and the others **Mobile Devices**:

| Field | From Jamf Pro |
| --- | --- |
| Name, serial number, model | As in the inventory |
| Operating system, version | macOS, iOS, iPadOS, tvOS and so on |
| MAC address | The Wi-Fi address where Jamf has it, since a network cable can be in a dock that several Macs share |
| IP address, cores, memory, disk | Macs only. The disk is the one the Mac starts from |
| [Installed software](cmdb.md#installed-software) | Macs only: what's in the Applications folder, not what's in a person's own folder |

Applications on phones and tablets aren't read. Jamf's user, IMEI and phone number for a device aren't copied.

### Devices that are left out

- **People's own devices**, enrolled with *User Enrollment*. A personal device that was enrolled like a company one can't be told apart.
- **Devices Jamf no longer manages**, even if their record is still there.

### Devices that are gone

A device that's no longer in Jamf Pro, or is left out from now on, is reported missing, and its item becomes **Inactive**. If one run would
report more than 10% of the known devices (and more than five), or finds none at all, it reports none and logs an error. Raise
`Sync__MaxMissingPercent` for a run that should report more.

A device keeps its item when it's deleted from Jamf Pro and enrolled again, because it goes by its serial number.

## Before the first run: avoid duplicates

If the CMDB already has these devices, or Intune, the agent or the collector reports them too, set these up first:

- [identification rules](cmdb.md#identification-rules) of **Serial number** on *Computer* and *Mobile Device*;
- a [source precedence](cmdb.md#source-precedence) that names each integration. The device's list of software is the last one reported,
  so let only one of them read software.

## Set it up

1. **In Jamf Pro**, at **Settings → API roles and clients**, make a role with only the privileges **Read Computers** and **Read Mobile
   Devices**, and an API client with that role. Enable the client and generate its secret.
2. **In Noetrum**, at **Integrations**, register a client (API key only), add the connector's address to its allowed networks, and
   create an API key. Grant it `cmdb.discover` and nothing else. Keys expire within a year; replace them before then.
3. **Build and run** the connector:

   ```bash
   docker build -f deploy/jamf-connector.Dockerfile -t noetrum-jamf-connector .
   docker run -d --restart unless-stopped --env-file jamf-connector.env noetrum-jamf-connector
   ```

Run it with `Sync__DryRun=true` first to see in the log what it would report. Run one copy. If a run fails, the connector logs why
and tries again after five minutes. It needs a Jamf Pro version with `v4/computers-inventory` in its API; an older one answers 404.

A run also stops, and reports nothing, when:

- devices were added or deleted while it read the list;
- Jamf Pro answers 500 because it can't process one mobile device's data. Its server log names the device. Until that's repaired,
  `Jamf__IncludeMobileDevices=false` keeps the Macs current. The other devices then count as gone, so set
  `Sync__MakeMissingInactive=false` with it to leave their status alone.

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `Jamf__Url` | (required) | The Jamf Pro server, such as `https://example.jamfcloud.com` |
| `Jamf__ClientId` | (required) | The API client's id |
| `Jamf__ClientSecret` | (required) | Its secret |
| `Jamf__IncludeMobileDevices` | `true` | Read iPhones, iPads and Apple TVs too |
| `Jamf__ReadSoftware` | `true` | Report the applications on Macs |
| `Jamf__ComputerType` | `computer` | The type to create for Macs: this or another one derived from *Hardware* |
| `Jamf__MobileType` | `mobile_device` | The type for the other devices |
| `Sync__Interval` | `01:00:00` | Time between runs (5 minutes to 1 day) |
| `Sync__MakeMissingInactive` | `true` | Make items of devices that are gone Inactive; otherwise it's only recorded |
| `Sync__MaxMissingPercent` | `10` | The share of known devices one run may report missing |
| `Sync__DryRun` | `false` | Log what would be reported and send nothing |

Keep the API key and client secret in a secret store.
