# AWS connector

The connector keeps the EC2 instances in your AWS accounts current in the CMDB, without anything installed on them. It's a separate
program that only makes outbound connections, to AWS and to Noetrum, and it only reads from AWS.

## What it does

Every hour (`Sync__Interval`) it goes through the regions of each account and reports the instances as **Servers**:

| Field | From AWS |
| --- | --- |
| Name | The instance's `Name` tag, or its id without one |
| Manufacturer, model | *Amazon EC2*, and the instance type, such as `m5.xlarge` |
| Operating system | What AWS bills, such as *Linux*, *Windows* or *Red Hat Enterprise Linux*, without a version |
| IP address, MAC address | The private address, and the MAC address of the primary network interface |
| Cores, memory | Physical cores (an `m5.xlarge` has 2, for 4 vCPUs), and the memory of the instance type |
| Disk | All attached EBS volumes together. Instance store volumes aren't counted |

AWS doesn't know the host name, the version of the operating system or the [installed software](cmdb.md#installed-software). For those, put
the [device agent](device-agent.md) on the instances, or let the [collector](collector.md) read them.

Databases, containers, functions and other services aren't read.

### Instances that are gone

An instance that was terminated is reported missing, and its item becomes **Inactive**. A stopped instance is still there. If one run
would report more than 10% of the known instances (and more than five), or finds none at all, it reports none and logs an
error. Raise `Sync__MaxMissingPercent` for a run that should report more. If an account or region can't be read, the run stops
and reports nothing.

## Before the first run: avoid duplicates

If the CMDB already has these instances, or the agent or collector reports them too, set these up first:

- an [identification rule](cmdb.md#identification-rules) of **MAC address** on *Hardware*. The connector doesn't get a serial number from AWS;
- a [source precedence](cmdb.md#source-precedence) that names each integration, with the agent or collector above this one.

## Set it up

1. **In AWS**, make an IAM role for the connector with only this policy:

   ```json
   {
     "Version": "2012-10-17",
     "Statement": [
       {
         "Effect": "Allow",
         "Action": ["ec2:DescribeRegions", "ec2:DescribeInstances", "ec2:DescribeInstanceTypes", "ec2:DescribeVolumes"],
         "Resource": "*"
       }
     ]
   }
   ```

2. **Give the connector credentials.** It looks where every AWS program does:
   - in AWS, attach the role to the ECS task, EKS service account or EC2 instance it runs on. There's no key to keep. In a container on an EC2
     instance, the instance's metadata options need a hop limit of 2;
   - elsewhere, set `AWS_ACCESS_KEY_ID` and `AWS_SECRET_ACCESS_KEY` to the key of an IAM user that may only assume the role, and name the
     role in `Aws__Roles__0`.
3. **For more accounts**, make the role in each one, let the connector's own identity assume it (`sts:AssumeRole`), and list them all in `Aws__Roles__0`,
   `__1` and so on. Once any role is listed, only those accounts are read.
4. **In Noetrum**, at **Integrations**, register a client (API key only), add the connector's address to its allowed networks, and
   create an API key. Grant it `cmdb.discover` and nothing else. Keys expire within a year; replace them before then.
5. **Build and run** the connector:

   ```bash
   docker build -f deploy/aws-connector.Dockerfile -t noetrum-aws-connector .
   docker run -d --restart unless-stopped --env-file aws-connector.env noetrum-aws-connector
   ```

Run it with `Sync__DryRun=true` first to see in the log what it would report. Run one copy. If a run fails, the connector logs why
and tries again after five minutes.

If your organization blocks regions with a policy, list the allowed ones in `Aws__Regions__0`, `__1` and so on, and set `Aws__HomeRegion` to one of them.

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `Aws__Roles__0`, `__1`, ... | | ARNs of the roles to assume, one for each account; without any, the account of the connector's own credentials |
| `Aws__ExternalId` | | The external id that the roles' trust policies ask for, if they do |
| `Aws__Regions__0`, `__1`, ... | | Codes of the regions to read, such as `eu-west-1`; without any, all that are enabled in each account |
| `Aws__HomeRegion` | `us-east-1` | Where to assume roles and ask for the regions. Use one of your own partition for GovCloud (`us-gov-west-1`) or China |
| `Aws__ServerType` | `server` | The type to create: this or another one derived from *Hardware*. Items keep the type they were created with |
| `Sync__Interval` | `01:00:00` | Time between runs (5 minutes to 1 day) |
| `Sync__MakeMissingInactive` | `true` | Make items of instances that are gone Inactive; otherwise it's only recorded |
| `Sync__MaxMissingPercent` | `10` | The share of known instances one run may report missing |
| `Sync__DryRun` | `false` | Log what would be reported and send nothing |

Keep the API key and any AWS key in a secret store.
