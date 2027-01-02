import { refusal } from "@/i18n/refusals/refusals";
import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useIntakeMessages, type IntakeOutcome } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Input, Select } from "@/components/ui/input";
import { Mail } from "lucide-react";
import { locale, t } from "@/i18n/i18n";
import { useSettled } from "@/lib/useSettled";

const timeFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

const outcomes: readonly IntakeOutcome[] = ["Created", "Replied", "Ignored", "Rejected", "Failed"];

const outcomeNames: Readonly<Record<IntakeOutcome, string>> = {
  Created: t("Ticket created"),
  Replied: t("Added as a reply"),
  Ignored: t("Ignored"),
  Rejected: t("Rejected|email"),
  Failed: t("Failed"),
};

const tones: Partial<Record<string, "success" | "warning" | "danger">> = { Created: "success", Replied: "success", Rejected: "warning", Failed: "danger" };

/** What became of each message email intake read, so admins can answer "why didn't my email become a ticket?". */
export function EmailIntakePage() {
  const [outcome, setOutcome] = useState<IntakeOutcome | "">("");
  const [typed, setTyped] = useState("");
  const mailbox = useSettled(typed.trim());
  const log = useIntakeMessages({ outcome: outcome || undefined, mailbox: mailbox || undefined });
  const messages = log.data?.pages.flatMap((p) => p.items) ?? [];

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <div>
          <PageTitle>{t("Email intake log")} <HelpLink topic="emailIntake" /></PageTitle>
          <p className="text-sm text-muted-foreground">{t("Messages read from the intake mailboxes and what each became, newest first. Kept for the retention period.")}</p>
        </div>
        <Link to="/audit" className="text-sm underline-offset-4 hover:underline">
          {t("Audit log")}
        </Link>
      </div>
      <Card className="grid gap-3 sm:max-w-xl sm:grid-cols-2">
        <div className="grid gap-1.5">
          <Label htmlFor="intake-outcome">{t("Outcome")}</Label>
          <Select id="intake-outcome" value={outcome} onChange={(e) => setOutcome(e.target.value as IntakeOutcome | "")}>
            <option value="">{t("Any")}</option>
            {outcomes.map((o) => (
              <option key={o} value={o}>
                {outcomeNames[o]}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="intake-mailbox">{t("Mailbox")}</Label>
          <Input id="intake-mailbox" value={typed} placeholder={t("Any")} aria-describedby="intake-mailbox-hint" onChange={(e) => setTyped(e.target.value)} />
          <p id="intake-mailbox-hint" className="text-xs text-muted-foreground">{t("Its whole key, as in the Mailbox column.")}</p>
        </div>
      </Card>
      {log.isError ? (
        <ErrorMessage onRetry={() => void log.refetch()}>{log.error.message}</ErrorMessage>
      ) : log.isPending ? (
        <Loading />
      ) : messages.length === 0 ? (
        <EmptyState icon={Mail}>{t("No messages.")}</EmptyState>
      ) : (
        <>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t("Received")}</TableHead>
                <TableHead>{t("Mailbox")}</TableHead>
                <TableHead>{t("From")}</TableHead>
                <TableHead>{t("Subject")}</TableHead>
                <TableHead>{t("Outcome")}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {messages.map((m) => (
                <TableRow key={m.id} className="align-top">
                  <TableCell className="whitespace-nowrap text-xs">{timeFormat.format(new Date(m.receivedAt))}</TableCell>
                  <TableCell className="text-xs">{m.mailboxKey}</TableCell>
                  <TableCell className="break-all text-xs">{m.sender ?? <span className="text-muted-foreground">{t("Unknown")}</span>}</TableCell>
                  <TableCell className="text-sm">{m.subject}</TableCell>
                  <TableCell className="grid gap-1 text-xs">
                    <span>
                      <Badge tone={tones[m.outcome] ?? "neutral"}>{outcomeNames[m.outcome] ?? m.outcome}</Badge>
                    </span>
                    {m.reason && <span className="text-muted-foreground">{refusal(m.reason)}</span>}
                    {m.workItemId && (
                      <Link to="/work-items/$id" params={{ id: m.workItemId }} className="underline-offset-4 hover:underline">
                        {t("Open the item")}
                      </Link>
                    )}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
          {log.hasNextPage && (
            <div>
              <Button variant="outline" disabled={log.isFetchingNextPage} onClick={() => void log.fetchNextPage()}>
                {log.isFetchingNextPage ? t("Loading…") : t("Load older messages")}
              </Button>
            </div>
          )}
        </>
      )}
    </section>
  );
}
