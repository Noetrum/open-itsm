import type { RelationshipKind } from "@/api/queries";

type Me = { permissions: readonly { permission: string }[] } | undefined;

const has = (me: Me, permission: string) => me?.permissions.some((p) => p.permission === permission) ?? false;

/** Only hides controls; the API enforces access. */
export const canReadCmdb = (me: Me) => has(me, "cmdb.read");

export const canManageCmdb = (me: Me) => has(me, "cmdb.manage");

export const relationshipKinds: readonly RelationshipKind[] = ["DependsOn", "RunsOn", "HostedOn", "ConnectedTo", "Contains", "Uses"];

const outgoing: Record<string, string> = {
  DependsOn: "depends on",
  RunsOn: "runs on",
  HostedOn: "is hosted on",
  ConnectedTo: "is connected to",
  Contains: "contains",
  Uses: "uses",
};

const incoming: Record<string, string> = {
  DependsOn: "is needed by",
  RunsOn: "runs",
  HostedOn: "hosts",
  ConnectedTo: "is connected to",
  Contains: "is part of",
  Uses: "is used by",
};

/** How the item relates to the other end, read from the item's side. Unknown kinds are shown as they are. */
export function relationshipPhrase(kind: string, direction: string): string {
  const phrases = direction === "Incoming" ? incoming : outgoing;
  return phrases[kind] ?? (direction === "Incoming" ? `(${kind}, incoming)` : kind);
}

/** Server limits (ConfigurationItem.*MaxLength). */
export const ciLimits = { name: 200, description: 4000 } as const;
