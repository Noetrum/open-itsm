import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { fieldErrors } from "@/api/problems";
import {
  useCreateWebhook,
  useDeleteWebhook,
  useIntegrationClients,
  useRedeliver,
  useRotateWebhookSecret,
  useUpdateWebhook,
  useWebhook,
  useWebhookDeliveries,
  useWebhooks,
  type Webhook,
  type WebhookDelivery,
} from "@/api/integrations";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input, Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { parseCondition, webhookEvents } from "@/integrations/integrationModel";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { Send, Webhook as WebhookIcon } from "lucide-react";

const timeFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

function ErrorText({ error }: { error: Error | null }) {
  if (!error) return null;
  const fields = Object.values(fieldErrors(error));
  return (
    <p role="alert" className="text-sm text-destructive">
      {fields.length > 0 ? fields.join(" ") : error.message}
    </p>
  );
}

function Secret({ secret, onDone }: { secret: string; onDone: () => void }) {
  return (
    <div role="status" className="grid gap-2 rounded-md border border-amber-300 bg-amber-50 p-3 text-sm dark:border-amber-700 dark:bg-amber-950">
      <p className="font-medium">Copy the signing secret now. It won&apos;t be shown again.</p>
      <code className="break-all rounded bg-background p-2 text-xs">{secret}</code>
      <div className="flex gap-2">
        <Button size="sm" variant="outline" onClick={() => void navigator.clipboard.writeText(secret).catch(() => undefined)}>
          Copy
        </Button>
        <Button size="sm" variant="ghost" onClick={onDone}>
          I&apos;ve saved it
        </Button>
      </div>
    </div>
  );
}

type Draft = { name: string; url: string; eventTypes: string[]; condition: string };

/** The fields shared by creating and editing a webhook. */
function WebhookFields({ draft, setDraft, idPrefix }: { draft: Draft; setDraft: (d: Draft) => void; idPrefix: string }) {
  return (
    <>
      <div className="grid gap-1.5">
        <Label htmlFor={`${idPrefix}-name`}>Name</Label>
        <Input id={`${idPrefix}-name`} value={draft.name} required maxLength={100} onChange={(e) => setDraft({ ...draft, name: e.target.value })} />
      </div>
      <div className="grid gap-1.5">
        <Label htmlFor={`${idPrefix}-url`}>HTTPS URL</Label>
        <Input id={`${idPrefix}-url`} type="url" value={draft.url} required placeholder="https://" onChange={(e) => setDraft({ ...draft, url: e.target.value })} />
      </div>
      <fieldset className="grid gap-1 sm:col-span-2 sm:grid-cols-3">
        <legend className="mb-1 text-sm">Events</legend>
        {webhookEvents.map((e) => (
          <label key={e.type} className="flex items-center gap-2 text-sm">
            <input
              type="checkbox"
              checked={draft.eventTypes.includes(e.type)}
              onChange={(ev) =>
                setDraft({ ...draft, eventTypes: ev.target.checked ? [...draft.eventTypes, e.type] : draft.eventTypes.filter((t) => t !== e.type) })
              }
            />
            {e.label}
          </label>
        ))}
      </fieldset>
      <div className="grid gap-1.5 sm:col-span-2">
        <Label htmlFor={`${idPrefix}-condition`}>Condition (optional JSON Logic over the event)</Label>
        <textarea
          id={`${idPrefix}-condition`}
          className="min-h-16 rounded-md border border-border bg-background p-2 font-mono text-xs"
          value={draft.condition}
          onChange={(e) => setDraft({ ...draft, condition: e.target.value })}
        />
      </div>
    </>
  );
}

function NewWebhookForm({ onClose }: { onClose: () => void }) {
  const clients = useIntegrationClients();
  const create = useCreateWebhook();
  const navigate = useNavigate();
  const [clientId, setClientId] = useState("");
  const [draft, setDraft] = useState<Draft>({ name: "", url: "", eventTypes: [], condition: "" });
  const [problem, setProblem] = useState<string | null>(null);
  const [secret, setSecret] = useState<{ id: string; secret: string } | null>(null);
  const chosen = clientId || clients.data?.[0]?.clientId || "";

  if (secret) {
    return (
      <Secret
        secret={secret.secret}
        onDone={() => {
          create.reset();
          void navigate({ to: "/integrations/webhooks/$id", params: { id: secret.id } });
        }}
      />
    );
  }

  return (
    <Card>
      <form
        className="grid gap-3 sm:grid-cols-2"
        onSubmit={(e) => {
          e.preventDefault();
          const condition = parseCondition(draft.condition);
          if ("error" in condition) return setProblem(condition.error);
          if (draft.eventTypes.length === 0) return setProblem("Choose at least one event.");
          setProblem(null);
          create.mutate(
            { clientId: chosen, name: draft.name.trim(), url: draft.url.trim(), eventTypes: draft.eventTypes, condition: condition.condition },
            { onSuccess: (created) => setSecret({ id: created.webhook.id, secret: created.secret }) },
          );
        }}
      >
        <div className="grid gap-1.5 sm:col-span-2">
          <Label htmlFor="new-webhook-client">Client</Label>
          <Select id="new-webhook-client" value={chosen} onChange={(e) => setClientId(e.target.value)}>
            {(clients.data ?? []).map((c) => (
              <option key={c.clientId} value={c.clientId}>
                {c.name}
              </option>
            ))}
          </Select>
          <p className="text-xs text-muted-foreground">Nothing is sent unless the client holds events.read.</p>
        </div>
        <WebhookFields draft={draft} setDraft={setDraft} idPrefix="new-webhook" />
        {problem && (
          <p role="alert" className="text-sm text-destructive sm:col-span-2">
            {problem}
          </p>
        )}
        <div className="sm:col-span-2">
          <ErrorText error={create.error} />
        </div>
        <div className="flex gap-2 sm:col-span-2">
          <Button type="submit" disabled={create.isPending || !chosen}>
            Create
          </Button>
          <Button type="button" variant="ghost" onClick={onClose}>
            Cancel
          </Button>
        </div>
      </form>
    </Card>
  );
}

/** Webhooks: signed CloudEvents sent to clients' HTTPS endpoints. */
export function WebhooksPage() {
  const webhooks = useWebhooks();
  const [adding, setAdding] = useState(false);

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <Link to="/integrations" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            ← Integrations
          </Link>
          <PageTitle className="mt-1">Webhooks <HelpLink topic="webhooks" /></PageTitle>
          <p className="text-sm text-muted-foreground">Each webhook sends one client&apos;s chosen events, signed with its own secret.</p>
        </div>
        {!adding && <Button onClick={() => setAdding(true)}>New webhook</Button>}
      </div>
      {adding && <NewWebhookForm onClose={() => setAdding(false)} />}
      {webhooks.isPending ? (
        <Loading />
      ) : webhooks.isError ? (
        <ErrorText error={webhooks.error} />
      ) : webhooks.data.length === 0 ? (
        <EmptyState icon={WebhookIcon}>No webhooks.</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Webhook</TableHead>
              <TableHead>Client</TableHead>
              <TableHead>Events</TableHead>
              <TableHead>Status</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {webhooks.data.map((w) => (
              <TableRow key={w.id}>
                <TableCell>
                  <Link to="/integrations/webhooks/$id" params={{ id: w.id }} className="font-medium text-primary underline-offset-4 hover:underline">
                    {w.name}
                  </Link>
                  <span className="block break-all text-xs text-muted-foreground">{w.url}</span>
                </TableCell>
                <TableCell>
                  <code className="text-xs">{w.clientId}</code>
                </TableCell>
                <TableCell className="text-xs">{w.eventTypes.join(", ")}</TableCell>
                <TableCell>{w.isEnabled ? <Badge tone="success">Enabled</Badge> : <Badge>Disabled</Badge>}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}

function EditWebhook({ webhook, etag, onSecret }: { webhook: Webhook; etag: string | undefined; onSecret: (secret: string) => void }) {
  const update = useUpdateWebhook(webhook.id);
  const remove = useDeleteWebhook(webhook.id);
  const rotate = useRotateWebhookSecret(webhook.id);
  const navigate = useNavigate();
  const [draft, setDraft] = useState<Draft>({
    name: webhook.name,
    url: webhook.url,
    eventTypes: [...webhook.eventTypes],
    condition: webhook.condition ? JSON.stringify(webhook.condition, null, 2) : "",
  });
  const [problem, setProblem] = useState<string | null>(null);

  const save = (isEnabled: boolean) => {
    const condition = parseCondition(draft.condition);
    if ("error" in condition) return setProblem(condition.error);
    if (draft.eventTypes.length === 0) return setProblem("Choose at least one event.");
    setProblem(null);
    update.mutate({ etag, request: { name: draft.name.trim(), url: draft.url.trim(), eventTypes: draft.eventTypes, condition: condition.condition, isEnabled } });
  };

  return (
    <Card className="grid gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <h2 className="font-medium">Settings</h2>
        {webhook.isEnabled ? <Badge tone="success">Enabled</Badge> : <Badge>Disabled</Badge>}
        <span className="text-xs text-muted-foreground">
          for <code>{webhook.clientId}</code>
        </span>
      </div>
      <form
        className="grid gap-3 sm:grid-cols-2"
        onSubmit={(e) => {
          e.preventDefault();
          save(webhook.isEnabled);
        }}
      >
        <WebhookFields draft={draft} setDraft={setDraft} idPrefix="webhook" />
        <div className="flex flex-wrap gap-2 sm:col-span-2">
          <Button type="submit" disabled={update.isPending}>
            Save
          </Button>
          <Button type="button" variant="outline" disabled={update.isPending} onClick={() => save(!webhook.isEnabled)}>
            {webhook.isEnabled ? "Disable" : "Enable"}
          </Button>
          <Button
            type="button"
            variant="outline"
            disabled={rotate.isPending}
            onClick={async () => {
              if (await confirmAction({ title: "Replace the signing secret?", description: "The old one stops working at once.", action: "Rotate secret" })) rotate.mutate(etag, { onSuccess: (r) => onSecret(r.secret) });
            }}
          >
            Rotate secret
          </Button>
          <Button
            type="button"
            variant="ghost"
            className="ml-auto text-destructive"
            disabled={remove.isPending}
            onClick={async () => {
              if (await confirmAction({ title: `Delete ${webhook.name} and its delivery log?`, action: "Delete webhook" })) remove.mutate(etag, { onSuccess: () => void navigate({ to: "/integrations/webhooks" }) });
            }}
          >
            Delete
          </Button>
        </div>
      </form>
      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {problem}
        </p>
      )}
      <ErrorText error={update.error} />
      <ErrorText error={rotate.error} />
      <ErrorText error={remove.error} />
    </Card>
  );
}

const deliveryTones = { Succeeded: "success", Pending: "info", DeadLettered: "danger" } as const;

function Deliveries({ id }: { id: string }) {
  const [status, setStatus] = useState<WebhookDelivery["status"] | "">("");
  const deliveries = useWebhookDeliveries(id, status || undefined);
  const redeliver = useRedeliver(id);

  return (
    <Card className="grid gap-3">
      <div className="flex flex-wrap items-end gap-3">
        <h2 className="font-medium">Recent deliveries</h2>
        <div className="ml-auto grid gap-1.5">
          <Label htmlFor="delivery-status">Status</Label>
          <Select id="delivery-status" value={status} onChange={(e) => setStatus(e.target.value as WebhookDelivery["status"] | "")}>
            <option value="">Any</option>
            <option value="Pending">Pending</option>
            <option value="Succeeded">Succeeded</option>
            <option value="DeadLettered">Dead-lettered</option>
          </Select>
        </div>
      </div>
      {deliveries.isPending ? (
        <Loading />
      ) : deliveries.isError ? (
        <ErrorText error={deliveries.error} />
      ) : deliveries.data.length === 0 ? (
        <EmptyState icon={Send}>No deliveries.</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Event</TableHead>
              <TableHead>Status</TableHead>
              <TableHead>Attempts</TableHead>
              <TableHead>Last result</TableHead>
              <TableHead><span className="sr-only">Actions</span></TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {deliveries.data.map((d) => (
              <TableRow key={d.id} className="align-top">
                <TableCell className="text-xs">
                  <code>{d.eventType}</code>
                  <span className="block text-muted-foreground">{timeFormat.format(new Date(d.createdAt))}</span>
                </TableCell>
                <TableCell>
                  <Badge tone={deliveryTones[d.status] ?? "neutral"}>{d.status === "DeadLettered" ? "Dead-lettered" : d.status}</Badge>
                </TableCell>
                <TableCell>{d.attempts}</TableCell>
                <TableCell className="text-xs">
                  {d.lastStatusCode !== null && <span>HTTP {d.lastStatusCode} </span>}
                  {d.lastError && <span className="block break-all text-muted-foreground">{d.lastError}</span>}
                  {d.nextAttemptAt && d.status === "Pending" && <span className="block text-muted-foreground">Next try {timeFormat.format(new Date(d.nextAttemptAt))}</span>}
                </TableCell>
                <TableCell>
                  {d.status !== "Pending" && (
                    <Button size="sm" variant="ghost" disabled={redeliver.isPending} onClick={() => redeliver.mutate(d.id)}>
                      Send again
                    </Button>
                  )}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
      <ErrorText error={redeliver.error} />
    </Card>
  );
}

export function WebhookPage({ id }: { id: string }) {
  const webhook = useWebhook(id);
  // Kept here: a rotation changes the ETag, which restarts the settings form.
  const [secret, setSecret] = useState<string | null>(null);
  return (
    <section className="mx-auto grid max-w-5xl gap-4">
      <div>
        <Link to="/integrations/webhooks" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
          ← Webhooks
        </Link>
        <PageTitle className="mt-1">{webhook.data?.webhook.name ?? "Webhook"}</PageTitle>
      </div>
      {webhook.isPending ? (
        <Loading />
      ) : webhook.isError ? (
        <ErrorText error={webhook.error} />
      ) : (
        <>
          {/* Keyed by ETag so the form restarts from the saved values after each change. */}
          {secret && <Secret secret={secret} onDone={() => setSecret(null)} />}
          <EditWebhook key={webhook.data.etag} webhook={webhook.data.webhook} etag={webhook.data.etag} onSecret={setSecret} />
          <Deliveries id={id} />
        </>
      )}
    </section>
  );
}
