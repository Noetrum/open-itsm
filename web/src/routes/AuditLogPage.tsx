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
import { locale, t } from "@/i18n/i18n";

const timeFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "medium" });

const actorKinds: Readonly<Record<string, string>> = { User: t("User"), Service: t("Integration"), System: t("System"), Rule: t("Automation rule") };
const actions: Readonly<Record<string, string>> = { Created: t("Created|record"), Updated: t("Updated|record"), Deleted: t("Deleted|record") };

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
  if (entry.changes.length === 0) return <span className="text-muted-foreground">{t("No field changes")}</span>;
  return (
    <ul className="grid gap-0.5 text-xs">
      {entry.changes.map((c) => (
        <li key={c.path} className="break-all">
          <code>{c.path}</code>: {entry.action !== "Created" && <span className="text-muted-foreground line-through">{formatValue(c.old)}</span>}{" "}
          {entry.action !== "Deleted" && <span>{formatValue(c.new)}</span>}
          {c.ruleKey && <span className="text-muted-foreground"> {t("(rule {rule})", { rule: c.ruleKey })}</span>}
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
  if (entries.length === 0) return <EmptyState icon={SearchX}>{t("No entries match.")}</EmptyState>;
  return (
    <>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{t("When")}</TableHead>
            <TableHead>{t("Who")}</TableHead>
            <TableHead>{t("What")}</TableHead>
            <TableHead>{t("Record")}</TableHead>
            <TableHead>{t("Changes")}</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {entries.map((entry) => (
            <TableRow key={entry.id} className="align-top">
              <TableCell className="whitespace-nowrap text-xs">{timeFormat.format(new Date(entry.occurredAt))}</TableCell>
              <TableCell className="text-xs">
                <span className="block text-muted-foreground">{actorKinds[entry.actorKind] ?? entry.actorKind}</span>
                <code>{entry.actorId}</code>
                {entry.via && <span className="block text-muted-foreground">{t("via {client}", { client: entry.via })}</span>}
              </TableCell>
              <TableCell>
                <Badge>{actions[entry.action] ?? entry.action}</Badge>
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
            {log.isFetchingNextPage ? t("Loading…") : t("Load older entries")}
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
          <PageTitle>{t("Audit log")} <HelpLink topic="auditLog" /></PageTitle>
          <p className="text-sm text-muted-foreground">{t("Every change to audited records, with who made it and how. Times are in your time zone.")}</p>
        </div>
        <Link to="/email-intake" className="text-sm underline-offset-4 hover:underline">
          {t("Email intake log")}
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
            <Label htmlFor="audit-entityType">{t("Entity type")}</Label>
            <Input {...field("entityType")} list="audit-entity-types" placeholder={t("Any")} />
            <datalist id="audit-entity-types">
              {entityTypes.map((type) => (
                <option key={type} value={type} />
              ))}
            </datalist>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="audit-entityId">{t("Entity id")}</Label>
            <Input {...field("entityId")} placeholder={t("Any")} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="audit-actorId">{t("Actor id")}</Label>
            <Input {...field("actorId")} placeholder={t("Anyone")} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="audit-from">{t("From")}</Label>
            <Input {...field("from")} type="datetime-local" />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="audit-to">{t("Until")}</Label>
            <Input {...field("to")} type="datetime-local" />
          </div>
          <div className="flex items-end gap-2">
            <Button type="submit">{t("Search")}</Button>
            <Button
              type="button"
              variant="ghost"
              onClick={() => {
                setForm(emptyForm);
                setFilter({});
                setError(null);
              }}
            >
              {t("Clear")}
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
