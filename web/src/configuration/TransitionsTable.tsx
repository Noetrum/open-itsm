import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { stateName } from "@/routes/filters";
import type { Status, Transitions } from "./lifecycleModel";
import { shipped, t } from "@/i18n/i18n";

interface Props {
  statuses: readonly Status[];
  transitions: Transitions;
  /** Without it the table only shows what's allowed. */
  onChange?: (from: string, to: string, allowed: boolean) => void;
}

const nameOf = (s: Status) => (s.isActive ? shipped(s.label) : t("{label} (retired)", { label: shipped(s.label) }));

/** Which status may move to which: a row per status to move from, a column per status to move to. */
export function TransitionsTable({ statuses, transitions, onChange }: Props) {
  return (
    <Table aria-label={t("Allowed moves between statuses")}>
      <TableHeader>
        <TableRow>
          <TableHead scope="col">{t("From ↓ to →")}</TableHead>
          {statuses.map((to) => (
            <TableHead key={to.key} scope="col" className="text-center normal-case">
              {nameOf(to)}
            </TableHead>
          ))}
        </TableRow>
      </TableHeader>
      <TableBody>
        {statuses.map((from) => (
          <TableRow key={from.key}>
            <TableHead scope="row" className="normal-case">
              <span className="text-sm text-foreground">{nameOf(from)}</span>
              <span className="block font-normal">{from.stateCategory ? stateName(from.stateCategory) : t("No state")}</span>
            </TableHead>
            {statuses.map((to) => {
              const allowed = (transitions[from.key] ?? []).includes(to.key);
              return (
                <TableCell key={to.key} className="text-center">
                  {from.key === to.key ? (
                    <span aria-hidden="true" className="text-muted-foreground">
                      —
                    </span>
                  ) : onChange ? (
                    <input type="checkbox" aria-label={t("{from} to {to}|statuses", { from: shipped(from.label), to: shipped(to.label) })} checked={allowed} onChange={(e) => onChange(from.key, to.key, e.target.checked)} />
                  ) : allowed ? (
                    <>
                      <span aria-hidden="true">✓</span>
                      <span className="sr-only">{t("Allowed")}</span>
                    </>
                  ) : (
                    <span className="sr-only">{t("Not allowed")}</span>
                  )}
                </TableCell>
              );
            })}
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
