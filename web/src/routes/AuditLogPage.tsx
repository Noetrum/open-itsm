import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useAuditLog, type AuditEntry, type AuditFilter } from "@/api/queries";
import { emptyForm, entityRoute, entityTypes, formatValue, toFilter, type AuditForm } from "@/audit/auditModel";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { SearchX } from "lucide-react";
import { locale } from "@/i18n/i18n";

const timeFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "medium" });

function Entity({ entry }: { entry: AuditEntry }) {
  const route = entityRoute(entry);
  const label = (
    <>
      <span className="block text-xs text-muted-foreground">{entry.entityType}</span>
      <code className="text-xs">{entry.entityId}</code>
    </>
  );
  return route ? (
    <Link to={route} params={{ id: entry.entityId }} className="underline-offset-4 hover:underline">
      {label}
    </Link>
  ) : (
    label
  );
}

function Changes({ entry }: { entry: AuditEntry }) {
  if (entry.changes.length === 0) return <span className="text-muted-foreground">No field changes</span>;
  return (
    <ul className="grid gap-0.5 text-xs">
      {entry.changes.map((c) => (
        <li key={c.path} className="break-all">
          <code>{c.path}</code>: {entry.action !== "Created" && <span className="text-muted-foreground line-through">{formatValue(c.old)}</span>}{" "}
          {entry.action !== "Deleted" && <span>{formatValue(c.new)}</span>}
          {c.ruleKey && <span className="text-muted-foreground"> (rule {c.ruleKey})</span>}
        </li>
      ))}
    </ul>
  );
}

function Results({ filter }: { filter: AuditFilter }) {
  const log = useAuditLog(filter);
  if (log.isPending) return <Loading />;
  if (log.isError) {
    return (
      <ErrorMessage onRetry={() => void log.refetch()}>{log.error.message}</ErrorMessage>
    );
  }

  const entries = log.data.pages.flatMap((p) => p.items);
  if (entries.length === 0) return <EmptyState icon={SearchX}>No entries match.</EmptyState>;
  return (
    <>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>When</TableHead>
            <TableHead>Who</TableHead>
            <TableHead>What</TableHead>
            <TableHead>Record</TableHead>
            <TableHead>Changes</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {entries.map((entry) => (
            <TableRow key={entry.id} className="align-top">
              <TableCell className="whitespace-nowrap text-xs">{timeFormat.format(new Date(entry.occurredAt))}</TableCell>
              <TableCell className="text-xs">
                <span className="block text-muted-foreground">{entry.actorKind}</span>
                <code>{entry.actorId}</code>
                {entry.via && <span className="block text-muted-foreground">via {entry.via}</span>}
              </TableCell>
              <TableCell>
                <Badge>{entry.action}</Badge>
              </TableCell>
              <TableCell>
                <Entity entry={entry} />
              </TableCell>
              <TableCell>
                <Changes entry={entry} />
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
      {log.hasNextPage && (
        <div>
          <Button variant="outline" disabled={log.isFetchingNextPage} onClick={() => void log.fetchNextPage()}>
            {log.isFetchingNextPage ? "Loading…" : "Load older entries"}
          </Button>
        </div>
      )}
    </>
  );
}

/** The audit log for auditors: who changed what and when, newest first. */
export function AuditLogPage() {
  const [form, setForm] = useState<AuditForm>(emptyForm);
  const [filter, setFilter] = useState<AuditFilter>({});
  const [error, setError] = useState<string | null>(null);
  const field = (key: keyof AuditForm) => ({
    id: `audit-${key}`,
    value: form[key],
    onChange: (e: React.ChangeEvent<HTMLInputElement>) => setForm({ ...form, [key]: e.target.value }),
  });

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <div>
          <PageTitle>Audit log <HelpLink topic="auditLog" /></PageTitle>
          <p className="text-sm text-muted-foreground">Every change to audited records, with who made it and how. Times are in your time zone.</p>
        </div>
        <Link to="/email-intake" className="text-sm underline-offset-4 hover:underline">
          Email intake log
        </Link>
      </div>

      <Card>
        <form
          className="grid gap-3 sm:grid-cols-3"
          onSubmit={(e) => {
            e.preventDefault();
            const result = toFilter(form);
            if ("error" in result) {
              setError(result.error);
              return;
            }
            setError(null);
            setFilter(result.filter);
          }}
        >
          <div className="grid gap-1.5">
            <Label htmlFor="audit-entityType">Entity type</Label>
            <Input {...field("entityType")} list="audit-entity-types" placeholder="Any" />
            <datalist id="audit-entity-types">
              {entityTypes.map((t) => (
                <option key={t} value={t} />
              ))}
            </datalist>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="audit-entityId">Entity id</Label>
            <Input {...field("entityId")} placeholder="Any" />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="audit-actorId">Actor id</Label>
            <Input {...field("actorId")} placeholder="Anyone" />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="audit-from">From</Label>
            <Input {...field("from")} type="datetime-local" />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="audit-to">Until</Label>
            <Input {...field("to")} type="datetime-local" />
          </div>
          <div className="flex items-end gap-2">
            <Button type="submit">Search</Button>
            <Button
              type="button"
              variant="ghost"
              onClick={() => {
                setForm(emptyForm);
                setFilter({});
                setError(null);
              }}
            >
              Clear
            </Button>
          </div>
        </form>
        {error && (
          <p role="alert" className="mt-2 text-sm text-destructive">
            {error}
          </p>
        )}
      </Card>

      <Results filter={filter} />
    </section>
  );
}
