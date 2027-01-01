import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { fieldErrors } from "@/api/problems";
import { useMe } from "@/api/queries";
import {
  useAddAllowedNetwork,
  useAllowedNetworks,
  useApiKeys,
  useBlockAgent,
  useClientPermissions,
  useCreateApiKey,
  useDeleteIntegrationClient,
  useEnrolledAgents,
  useIntegrationClient,
  usePermissionCatalog,
  useReleaseAgent,
  useRemoveAllowedNetwork,
  useRevokeApiKey,
  useSetClientPermissions,
  useUpdateIntegrationClient,
  type CreatedApiKey,
  type EnrolledAgent,
  type IntegrationClient,
} from "@/api/integrations";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { dateInputValue, defaultKeyLifetimeDays, detailsKey, keyExpiry, maxKeyLifetimeDays, parseRateLimit, sortKeys } from "@/integrations/integrationModel";
import { PageTitle } from "@/components/ui/PageTitle";
import { Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { locale } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium" });

function ErrorText({ error }: { error: Error | null }) {
  if (!error) return null;
  const fields = Object.values(fieldErrors(error));
  return (
    <p role="alert" className="text-sm text-destructive">
      {fields.length > 0 ? fields.join(" ") : error.message}
    </p>
  );
}

function DetailsCard({ client, etag }: { client: IntegrationClient; etag: string | undefined }) {
  const update = useUpdateIntegrationClient(client.clientId);
  const remove = useDeleteIntegrationClient(client.clientId);
  const navigate = useNavigate();
  const [name, setName] = useState(client.name);
  const [description, setDescription] = useState(client.description);
  const [rateLimit, setRateLimit] = useState(client.rateLimitPerMinute?.toString() ?? "");
  const [problem, setProblem] = useState<string | null>(null);

  const save = (isEnabled: boolean) => {
    const limit = parseRateLimit(rateLimit);
    if ("error" in limit) {
      setProblem(limit.error);
      return;
    }
    setProblem(null);
    update.mutate({ etag, request: { name: name.trim(), description: description.trim(), isEnabled, rateLimitPerMinute: limit.value } });
  };

  return (
    <Card className="grid gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <h2 className="font-medium">Details</h2>
        {client.isEnabled ? <Badge tone="success">Enabled</Badge> : <Badge>Disabled</Badge>}
      </div>
      <form
        className="grid gap-3 sm:grid-cols-3"
        onSubmit={(e) => {
          e.preventDefault();
          save(client.isEnabled);
        }}
      >
        <div className="grid gap-1.5">
          <Label htmlFor="client-name">Name</Label>
          <Input id="client-name" value={name} required maxLength={100} onChange={(e) => setName(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="client-description">Description</Label>
          <Input id="client-description" value={description} maxLength={500} onChange={(e) => setDescription(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="client-rate">Requests per minute</Label>
          <Input id="client-rate" value={rateLimit} inputMode="numeric" placeholder="Default" onChange={(e) => setRateLimit(e.target.value)} />
        </div>
        <div className="flex flex-wrap gap-2 sm:col-span-3">
          <Button type="submit" disabled={update.isPending}>
            Save
          </Button>
          <Button type="button" variant="outline" disabled={update.isPending} onClick={() => save(!client.isEnabled)}>
            {client.isEnabled ? "Disable" : "Enable"}
          </Button>
          <Button
            type="button"
            variant="ghost"
            className="ml-auto text-destructive"
            disabled={remove.isPending}
            onClick={async () => {
              if (await confirmAction({ title: `Delete ${client.name} with its API keys, webhooks and allowed networks?`, description: "Its audit history is kept.", action: "Delete client" })) {
                remove.mutate(etag, { onSuccess: () => void navigate({ to: "/integrations" }) });
              }
            }}
          >
            Delete client
          </Button>
        </div>
      </form>
      <p className="text-xs text-muted-foreground">Disabling stops its tokens and keys at once.</p>
      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {problem}
        </p>
      )}
      <ErrorText error={update.error} />
      <ErrorText error={remove.error} />
    </Card>
  );
}

function PermissionsCard({ client }: { client: IntegrationClient }) {
  const me = useMe();
  const canAssign = me.data?.permissions.some((p) => p.permission === "roles.assign") ?? false;
  const current = useClientPermissions(client.clientId, canAssign);
  const catalog = usePermissionCatalog();
  const set = useSetClientPermissions(client.clientId);
  const [chosen, setChosen] = useState<string[] | null>(null);
  const selected = new Set(chosen ?? current.data?.permissions ?? client.permissions);

  return (
    <Card className="grid gap-3">
      <h2 className="font-medium">Permissions</h2>
      <p className="text-sm text-muted-foreground">Held at scope All. Privileged permissions also need roles.assign_privileged to grant.</p>
      {!canAssign ? (
        <p className="text-sm">
          {client.permissions.length === 0 ? "None." : client.permissions.join(", ")}{" "}
          <span className="text-muted-foreground">Changing them needs roles.assign.</span>
        </p>
      ) : catalog.isPending || current.isPending ? (
        <Loading />
      ) : catalog.isError ? (
        // Listing permissions needs roles.read.
        <ErrorText error={catalog.error} />
      ) : (
        <>
          <fieldset className="grid gap-1 sm:grid-cols-2">
            <legend className="sr-only">Permissions</legend>
            {(catalog.data ?? []).map((p) => (
              <label key={p.name} className="flex items-start gap-2 text-sm">
                <input
                  type="checkbox"
                  className="mt-1"
                  checked={selected.has(p.name)}
                  onChange={(e) => {
                    const next = new Set(selected);
                    if (e.target.checked) next.add(p.name);
                    else next.delete(p.name);
                    setChosen([...next].sort());
                  }}
                />
                <span>
                  <code className="text-xs">{p.name}</code>
                  {p.isPrivileged && (
                    <Badge tone="danger" className="ml-1">
                      Privileged
                    </Badge>
                  )}
                  <span className="block text-xs text-muted-foreground">{p.description}</span>
                </span>
              </label>
            ))}
          </fieldset>
          <div>
            <Button
              disabled={chosen === null || set.isPending}
              onClick={() => chosen && set.mutate({ etag: current.data?.etag, permissions: chosen }, { onSuccess: () => setChosen(null) })}
            >
              Save permissions
            </Button>
          </div>
          <ErrorText error={set.error} />
        </>
      )}
    </Card>
  );
}

function NetworksCard({ clientId }: { clientId: string }) {
  const networks = useAllowedNetworks(clientId);
  const add = useAddAllowedNetwork(clientId);
  const remove = useRemoveAllowedNetwork(clientId);
  const [network, setNetwork] = useState("");
  const [description, setDescription] = useState("");

  return (
    <Card className="grid gap-3">
      <h2 className="font-medium">Allowed networks</h2>
      <p className="text-sm text-muted-foreground">Addresses the client may call from. A client with none is rejected.</p>
      {networks.isPending ? (
        <Loading />
      ) : networks.isError ? (
        <ErrorText error={networks.error} />
      ) : networks.data.length === 0 ? (
        <p className="text-sm">None yet.</p>
      ) : (
        <ul className="grid gap-1">
          {networks.data.map((n) => (
            <li key={n.id} className="flex items-center gap-3 text-sm">
              <code>{n.network}</code>
              <span className="text-muted-foreground">{n.description}</span>
              <Button size="sm" variant="ghost" className="ml-auto" disabled={remove.isPending} onClick={() => remove.mutate(n.id)}>
                Remove
              </Button>
            </li>
          ))}
        </ul>
      )}
      <form
        className="flex flex-wrap items-end gap-2"
        onSubmit={(e) => {
          e.preventDefault();
          add.mutate(
            { network: network.trim(), description: description.trim() },
            {
              onSuccess: () => {
                setNetwork("");
                setDescription("");
              },
            },
          );
        }}
      >
        <div className="grid gap-1.5">
          <Label htmlFor="network">Address or CIDR range</Label>
          <Input id="network" value={network} required placeholder="203.0.113.0/24" onChange={(e) => setNetwork(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="network-description">Description</Label>
          <Input id="network-description" value={description} required onChange={(e) => setDescription(e.target.value)} />
        </div>
        <Button type="submit" variant="outline" disabled={add.isPending}>
          Add
        </Button>
      </form>
      <ErrorText error={add.error} />
      <ErrorText error={remove.error} />
    </Card>
  );
}

function NewKey({ created, onDone }: { created: CreatedApiKey; onDone: () => void }) {
  const [copied, setCopied] = useState(false);
  return (
    <div role="status" className="grid gap-2 rounded-md border border-amber-300 bg-amber-50 p-3 text-sm dark:border-amber-700 dark:bg-amber-950">
      <p className="font-medium">Copy the key for {created.apiKey.name} now. It won&apos;t be shown again.</p>
      <code className="break-all rounded bg-background p-2 text-xs">{created.key}</code>
      <div className="flex gap-2">
        <Button
          size="sm"
          variant="outline"
          onClick={() =>
            void navigator.clipboard.writeText(created.key).then(
              () => setCopied(true),
              () => setCopied(false),
            )
          }
        >
          {copied ? "Copied" : "Copy"}
        </Button>
        <Button size="sm" variant="ghost" onClick={onDone}>
          I&apos;ve saved it
        </Button>
      </div>
    </div>
  );
}

function ApiKeysCard({ client }: { client: IntegrationClient }) {
  const keys = useApiKeys(client.clientId);
  const create = useCreateApiKey(client.clientId);
  const revoke = useRevokeApiKey(client.clientId);
  const [now] = useState(() => new Date());
  const [name, setName] = useState("");
  const [expires, setExpires] = useState(() => dateInputValue(now, defaultKeyLifetimeDays));
  const [narrowed, setNarrowed] = useState<string[]>([]);
  const [problem, setProblem] = useState<string | null>(null);
  const [created, setCreated] = useState<CreatedApiKey | null>(null);

  return (
    <Card className="grid gap-3">
      <h2 className="font-medium">API keys</h2>
      <p className="text-sm text-muted-foreground">
        For systems that can&apos;t use OAuth. Send as <code>Authorization: Bearer nk_…</code>. Keys expire within {maxKeyLifetimeDays} days.
      </p>
      {created && (
        <NewKey
          created={created}
          onDone={() => {
            setCreated(null);
            create.reset();
          }}
        />
      )}
      {keys.isPending ? (
        <Loading />
      ) : keys.isError ? (
        <ErrorText error={keys.error} />
      ) : keys.data.length === 0 ? (
        <p className="text-sm">No keys.</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Name</TableHead>
              <TableHead>Key</TableHead>
              <TableHead>Status</TableHead>
              <TableHead>Expires</TableHead>
              <TableHead>Permissions</TableHead>
              <TableHead><span className="sr-only">Actions</span></TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {sortKeys(keys.data).map((k) => (
              <TableRow key={k.id}>
                <TableCell>{k.name}</TableCell>
                <TableCell>
                  <code className="text-xs">{k.prefix}…</code>
                </TableCell>
                <TableCell>{k.status === "Active" ? <Badge tone="success">Active</Badge> : <Badge>{k.status}</Badge>}</TableCell>
                <TableCell className="text-xs">{dateFormat.format(new Date(k.expiresAt))}</TableCell>
                <TableCell className="text-xs">{k.permissions.length === 0 ? "All of the client's" : k.permissions.join(", ")}</TableCell>
                <TableCell>
                  {k.status === "Active" && (
                    <Button
                      size="sm"
                      variant="ghost"
                      className="text-destructive"
                      disabled={revoke.isPending}
                      onClick={async () => {
                        if (await confirmAction({ title: `Revoke ${k.name}?`, description: "Calls with it fail at once.", action: "Revoke key" })) revoke.mutate(k.id);
                      }}
                    >
                      Revoke
                    </Button>
                  )}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
      <ErrorText error={revoke.error} />

      <form
        className="grid gap-3 border-t border-border pt-3 sm:grid-cols-2"
        onSubmit={(e) => {
          e.preventDefault();
          const expiresAt = keyExpiry(expires, new Date());
          if (!expiresAt) {
            setProblem(`Choose an expiry date after today and within ${maxKeyLifetimeDays} days.`);
            return;
          }
          setProblem(null);
          create.mutate(
            { name: name.trim(), expiresAt, permissions: narrowed.length > 0 ? narrowed : null },
            {
              onSuccess: (result) => {
                setCreated(result);
                setName("");
                setNarrowed([]);
              },
            },
          );
        }}
      >
        <div className="grid gap-1.5">
          <Label htmlFor="key-name">Key name</Label>
          <Input id="key-name" value={name} required maxLength={100} onChange={(e) => setName(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="key-expires">Expires</Label>
          <Input
            id="key-expires"
            type="date"
            value={expires}
            min={dateInputValue(now, 1)}
            max={dateInputValue(now, maxKeyLifetimeDays)}
            required
            onChange={(e) => setExpires(e.target.value)}
          />
        </div>
        {client.permissions.length > 0 && (
          <fieldset className="grid gap-1 sm:col-span-2">
            <legend className="text-sm">Limit the key to (optional; otherwise it has all of the client&apos;s permissions)</legend>
            {client.permissions.map((p) => (
              <label key={p} className="flex items-center gap-2 text-sm">
                <input
                  type="checkbox"
                  checked={narrowed.includes(p)}
                  onChange={(e) => setNarrowed(e.target.checked ? [...narrowed, p].sort() : narrowed.filter((x) => x !== p))}
                />
                <code className="text-xs">{p}</code>
              </label>
            ))}
          </fieldset>
        )}
        <div className="sm:col-span-2">
          <Button type="submit" variant="outline" disabled={create.isPending}>
            Issue key
          </Button>
        </div>
      </form>
      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {problem}
        </p>
      )}
      <ErrorText error={create.error} />
    </Card>
  );
}

const agentStatus: Record<EnrolledAgent["status"], { label: string; tone?: "success" | "danger" }> = {
  Pending: { label: "Not reported yet" },
  Active: { label: "Active", tone: "success" },
  Expired: { label: "Expired" },
  Blocked: { label: "Blocked", tone: "danger" },
};

function AgentsCard({ client }: { client: IntegrationClient }) {
  const [draft, setDraft] = useState("");
  const [search, setSearch] = useState("");
  const agents = useEnrolledAgents(client.clientId, search);
  const block = useBlockAgent(client.clientId);
  const release = useReleaseAgent(client.clientId);
  const items = agents.data?.pages.flatMap((p) => p.items) ?? [];
  const busy = block.isPending || release.isPending;

  // Most clients aren't fleets of agents. One that was still shows its devices.
  if (!client.permissions.includes("agents.enrol") && items.length === 0 && search === "") return null;

  return (
    <Card className="grid gap-3">
      <h2 className="font-medium">Enrolled devices</h2>
      <p className="text-sm text-muted-foreground">
        Devices whose agents enrolled with a key limited to <code>agents.enrol</code>. Each reports only itself, with a key of its own.
      </p>
      <form
        className="flex flex-wrap items-end gap-2"
        onSubmit={(e) => {
          e.preventDefault();
          setSearch(draft.trim());
        }}
      >
        <div className="grid gap-1.5">
          <Label htmlFor="agent-search">Name or id</Label>
          <Input id="agent-search" type="search" value={draft} onChange={(e) => setDraft(e.target.value)} />
        </div>
        <Button type="submit" variant="outline">
          Find devices
        </Button>
      </form>
      {agents.isPending ? (
        <p role="status" className="text-sm text-muted-foreground">Loading…</p>
      ) : agents.isError ? (
        <ErrorText error={agents.error} />
      ) : items.length === 0 ? (
        <p className="text-sm">{search ? "No devices match." : "No devices yet."}</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Name</TableHead>
              <TableHead>Id</TableHead>
              <TableHead>Status</TableHead>
              <TableHead>Enrolled</TableHead>
              <TableHead>Key expires</TableHead>
              <TableHead><span className="sr-only">Actions</span></TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {items.map((a) => (
              <TableRow key={a.id}>
                <TableCell>{a.name}</TableCell>
                <TableCell>
                  <code className="text-xs break-all">{a.externalId}</code>
                </TableCell>
                <TableCell>
                  <Badge tone={agentStatus[a.status]?.tone}>{agentStatus[a.status]?.label ?? a.status}</Badge>
                </TableCell>
                <TableCell className="text-xs">{dateFormat.format(new Date(a.enrolledAt))}</TableCell>
                <TableCell className="text-xs">{a.keyExpiresAt ? dateFormat.format(new Date(a.keyExpiresAt)) : "–"}</TableCell>
                <TableCell>
                  <div className="flex justify-end gap-1">
                    {a.status !== "Blocked" && (
                      <Button
                        size="sm"
                        variant="ghost"
                        className="text-destructive"
                        aria-label={`Block ${a.name}`}
                        disabled={busy}
                        onClick={async () => {
                          if (await confirmAction({ title: `Block ${a.name}?`, description: "Its key stops at once, and it can't enrol again until you release it.", action: "Block device" })) block.mutate(a.id);
                        }}
                      >
                        Block
                      </Button>
                    )}
                    <Button
                      size="sm"
                      variant="ghost"
                      aria-label={`Release ${a.name}`}
                      disabled={busy}
                      onClick={async () => {
                        if (await confirmAction({ title: `Release ${a.name}?`, description: "Its key stops at once, and it can enrol again. Its configuration item stays.", action: "Release device" })) release.mutate(a.id);
                      }}
                    >
                      Release
                    </Button>
                  </div>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
      {agents.hasNextPage && (
        <div>
          <Button variant="outline" size="sm" disabled={agents.isFetchingNextPage} onClick={() => void agents.fetchNextPage()}>
            {agents.isFetchingNextPage ? "Loading…" : "Load more"}
          </Button>
        </div>
      )}
      <ErrorText error={block.error} />
      <ErrorText error={release.error} />
    </Card>
  );
}

/** One integration client: its details, permissions, allowed networks, API keys and enrolled devices. */
export function IntegrationClientPage({ clientId }: { clientId: string }) {
  const client = useIntegrationClient(clientId);

  return (
    <section className="mx-auto grid max-w-5xl gap-4">
      <div>
        <Link to="/integrations" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
          ← Integrations
        </Link>
        <PageTitle className="mt-1">{client.data?.client.name ?? clientId}</PageTitle>
        <code className="text-xs text-muted-foreground">{clientId}</code>
      </div>
      {client.isPending ? (
        <Loading />
      ) : !client.data ? (
        <ErrorText error={client.error} />
      ) : (
        <>
          {/* A failed refresh keeps the cards (and a just-issued key) on screen. */}
          {client.isError && <ErrorText error={client.error} />}
          {/* Keyed by ETag so the form restarts from the saved values after each change. */}
          {/* Keyed by the details themselves, so saving permissions (which changes the ETag) keeps unsaved edits. */}
          <DetailsCard key={detailsKey(client.data.client)} client={client.data.client} etag={client.data.etag} />
          <PermissionsCard client={client.data.client} />
          <NetworksCard clientId={clientId} />
          <ApiKeysCard client={client.data.client} />
          <AgentsCard client={client.data.client} />
        </>
      )}
    </section>
  );
}
