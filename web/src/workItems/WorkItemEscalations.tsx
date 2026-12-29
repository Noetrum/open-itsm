import { useState, type FormEvent } from "react";
import type { WorkItem } from "@/api/client";
import { useCancelEscalation, useEscalate, useEscalationDestinations, useEscalations, type Escalation } from "@/api/queries";
import { Badge, type BadgeTone } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });
const titleMaxLength = 200;
const descriptionMaxLength = 20_000;

const statusText: Record<string, { label: string; tone: BadgeTone }> = {
  Pending: { label: "Waiting to be sent", tone: "info" },
  Failed: { label: "Not accepted", tone: "danger" },
  Cancelled: { label: "Withdrawn", tone: "neutral" },
};

const issueTones: Record<string, BadgeTone> = { ToDo: "neutral", InProgress: "info", Done: "success", Missing: "warning" };

function EscalationStatus({ escalation }: { escalation: Escalation }) {
  const { issue, status } = escalation;
  if (!issue) return <Badge tone={statusText[status]?.tone}>{statusText[status]?.label ?? status}</Badge>;
  return <Badge tone={issueTones[issue.state]}>{issue.state === "Missing" ? `No longer found (was ${issue.status})` : issue.status}</Badge>;
}

interface WorkItemEscalationsProps {
  item: Pick<WorkItem, "id" | "title" | "description">;
  /** Only shapes the UI; the server checks it again. */
  canEscalate: boolean;
}

/** Where a work item was sent, such as a Jira project, and how it's getting on there. Hidden when there's nothing to show or do. */
export function WorkItemEscalations({ item, canEscalate }: WorkItemEscalationsProps) {
  const escalations = useEscalations(item.id);
  const destinations = useEscalationDestinations({ enabled: canEscalate });
  const cancel = useCancelEscalation(item.id);
  const [sending, setSending] = useState(false);
  const list = escalations.data ?? [];
  const canSend = canEscalate && (destinations.data?.length ?? 0) > 0;

  // Also when it can't be loaded: internal notes may be out of reach for this item, and that isn't the reader's problem.
  if (list.length === 0 && !canSend) return null;

  return (
    <Card className="grid gap-3">
      <div className="flex items-center justify-between gap-2">
        <h2 className="font-semibold">Escalations</h2>
        {canSend && !sending && (
          <Button size="sm" variant="outline" onClick={() => setSending(true)}>
            Escalate
          </Button>
        )}
      </div>
      {escalations.isError ? (
        <p role="alert" className="text-sm text-destructive">
          {escalations.error.message}
        </p>
      ) : list.length === 0 ? (
        <p className="text-sm text-muted-foreground">Not sent to another team.</p>
      ) : (
        <ul className="grid gap-3">
          {list.map((escalation) => (
            <li key={escalation.id} className="grid gap-1 text-sm">
              <div className="flex flex-wrap items-center gap-2">
                {escalation.issue && (
                  <a href={escalation.issue.url} target="_blank" rel="noopener noreferrer" className="font-mono text-primary underline-offset-4 hover:underline">
                    {escalation.issue.key}
                    <span className="sr-only"> (opens in a new tab)</span>
                  </a>
                )}
                <span className="font-medium">{escalation.destination}</span>
                <EscalationStatus escalation={escalation} />
                {canEscalate && escalation.status === "Pending" && (
                  <Button size="sm" variant="ghost" className="ml-auto" disabled={cancel.isPending} onClick={() => cancel.mutate(escalation.id)}>
                    Withdraw
                  </Button>
                )}
              </div>
              {escalation.problem && <p className="break-words text-destructive">{escalation.problem}</p>}
              <details>
                <summary className="cursor-pointer text-xs text-muted-foreground">
                  Sent by {escalation.requestedBy}, {dateFormat.format(new Date(escalation.requestedAt))}
                </summary>
                <p className="mt-1 font-medium">{escalation.title}</p>
                {escalation.description && <p className="break-words whitespace-pre-wrap">{escalation.description}</p>}
              </details>
            </li>
          ))}
        </ul>
      )}
      {cancel.isError && (
        <p role="alert" className="text-sm text-destructive">
          {cancel.error.message}
        </p>
      )}
      {sending && <EscalateForm item={item} destinations={destinations.data ?? []} onDone={() => setSending(false)} />}
    </Card>
  );
}

function EscalateForm({ item, destinations, onDone }: { item: WorkItemEscalationsProps["item"]; destinations: readonly { id: string; name: string }[]; onDone: () => void }) {
  const escalate = useEscalate(item.id);
  const [destinationId, setDestinationId] = useState(destinations.length === 1 ? destinations[0].id : "");
  const [title, setTitle] = useState(item.title);
  const [description, setDescription] = useState(item.description ?? "");

  const submit = (e: FormEvent) => {
    e.preventDefault();
    escalate.mutate({ destinationId, title, description }, { onSuccess: onDone });
  };

  return (
    <form onSubmit={submit} className="grid gap-3 rounded-md border border-border p-3">
      <p id="escalate-hint" className="text-sm text-muted-foreground">
        The other team sees only this text, with the ticket&apos;s number and a link. Take out anything they shouldn&apos;t know.
      </p>
      <div className="grid gap-1.5 sm:max-w-xs">
        <Label htmlFor="escalate-destination">Send to</Label>
        <Select id="escalate-destination" required value={destinationId} onChange={(e) => setDestinationId(e.target.value)}>
          <option value="">Choose…</option>
          {destinations.map((d) => (
            <option key={d.id} value={d.id}>
              {d.name}
            </option>
          ))}
        </Select>
      </div>
      <div className="grid gap-1.5">
        <Label htmlFor="escalate-title">Title</Label>
        <Input id="escalate-title" required maxLength={titleMaxLength} aria-describedby="escalate-hint" value={title} onChange={(e) => setTitle(e.target.value)} />
      </div>
      <div className="grid gap-1.5">
        <Label htmlFor="escalate-description">Description</Label>
        <Textarea id="escalate-description" maxLength={descriptionMaxLength} aria-describedby="escalate-hint" value={description} onChange={(e) => setDescription(e.target.value)} />
      </div>
      {escalate.isError && (
        <p role="alert" className="text-sm text-destructive">
          {escalate.error.message}
        </p>
      )}
      <div className="flex gap-2">
        <Button type="submit" size="sm" disabled={escalate.isPending}>
          {escalate.isPending ? "Sending…" : "Send"}
        </Button>
        <Button type="button" size="sm" variant="ghost" onClick={onDone}>
          Cancel
        </Button>
      </div>
    </form>
  );
}
