import { Link } from "@tanstack/react-router";
import type { AgreementSummary } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatDay } from "@/lib/dates";
import { dateWarning, formatAmount, kindLabel, statusLabel } from "./agreementModel";
import { t } from "@/i18n/i18n";

/** Contracts and orders, each with what's worth knowing about its dates. */
export function AgreementTable({ agreements, today = new Date().toISOString().slice(0, 10) }: { agreements: readonly AgreementSummary[]; today?: string }) {
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>{t("Name")}</TableHead>
          <TableHead>{t("Supplier")}</TableHead>
          <TableHead>{t("Status")}</TableHead>
          <TableHead>{t("Ends or expected")}</TableHead>
          <TableHead>{t("Amount")}</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {agreements.map((a) => {
          const warning = dateWarning(a, today);
          return (
            <TableRow key={a.id}>
              <TableCell>
                <Link to="/cmdb/contracts/$id" params={{ id: a.id }} className="font-medium text-primary underline-offset-4 hover:underline">
                  {a.name}
                </Link>
                <span className="block text-xs text-muted-foreground">{[kindLabel(a.kind), a.reference].filter(Boolean).join(" · ")}</span>
              </TableCell>
              <TableCell>{a.supplier.name}</TableCell>
              <TableCell>{statusLabel(a.kind, a.status)}</TableCell>
              <TableCell>
                {a.endsOn ? formatDay(a.endsOn) : "—"} {warning && <Badge tone="warning">{warning}</Badge>}
              </TableCell>
              <TableCell className="tabular-nums">{formatAmount(a.amount)}</TableCell>
            </TableRow>
          );
        })}
      </TableBody>
    </Table>
  );
}
