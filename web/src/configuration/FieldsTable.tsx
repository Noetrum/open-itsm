import { Link } from "@tanstack/react-router";
import type { ReactNode } from "react";
import type { ResolvedType } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { fieldTypeLabel } from "./typeModel";
import { locale, rich, shipped, t } from "@/i18n/i18n";

const link = "underline underline-offset-4";

const coreKindLabels: Readonly<Record<string, string>> = {
  Choice: t("One choice"),
  Level: t("Level"),
  Boolean: t("Yes or no"),
  LongText: t("Long text"),
  Person: t("Person"),
  DateTime: t("Date and time"),
};

/** What a field holds, with the list its values come from. */
function Holds({ kind, listKey }: { kind: string; listKey?: string | null }) {
  if (!listKey) return kind;
  return rich("{kind} from {list}", {
    kind,
    list: (
      <Link to="/lists/$key" params={{ key: listKey }} className={link}>
        {listKey}
      </Link>
    ),
  });
}

interface Row {
  path: string;
  label: string;
  description?: string | null;
  holds: ReactNode;
  required: string;
  from: ReactNode;
  /** The type's own field, which can be changed here. */
  isOwn: boolean;
}

function customField(type: ResolvedType, field: ResolvedType["fields"][number], typeName: (key: string) => string): Row {
  const own = field.declaredOn === type.key;
  return {
    isOwn: own,
    path: field.key,
    label: shipped(field.label),
    description: field.description && shipped(field.description),
    holds: (
      <>
        <Holds kind={fieldTypeLabel(field.type)} listKey={field.listKey} />
        {field.options.length > 0 && t(": {values}", { values: field.options.join(", ") })}
        {field.referenceTypeKey && t(": {values}", { values: typeName(field.referenceTypeKey) })}
        {field.maxLength && t(", up to {maxLength} characters", { maxLength: field.maxLength.toLocaleString(locale()) })}
      </>
    ),
    required: field.isRequired ? t("Always") : field.requiredWhen ? t("Sometimes") : "—",
    from: own ? (
      <Badge tone="accent">{t("This type")}</Badge>
    ) : (
      <Link to="/types/$key" params={{ key: field.declaredOn }} className={link}>
        {typeName(field.declaredOn)}
      </Link>
    ),
  };
}

/** A type's fields: the ones built into it, then the ones added to it or to a type it's derived from. */
export function FieldsTable({ type, typeName, onEdit }: { type: ResolvedType; typeName: (key: string) => string; onEdit?: (fieldKey: string) => void }) {
  const rows: Row[] = [
    ...type.coreFields.map((f): Row => ({
      isOwn: false,
      path: f.path,
      label: shipped(f.label),
      holds: <Holds kind={coreKindLabels[f.kind] ?? f.kind} listKey={f.listKey} />,
      required: f.requiredToResolve ? t("To resolve") : "—",
      from: <Badge>{t("Built in")}</Badge>,
    })),
    ...type.fields.map((f) => customField(type, f, typeName)),
  ];
  if (rows.length === 0) return <p className="text-sm text-muted-foreground">{t("No fields besides the ones every record has.")}</p>;
  return (
    <Table aria-label={t("Fields")}>
      <TableHeader>
        <TableRow>
          <TableHead>{t("Field")}</TableHead>
          <TableHead>{t("Holds")}</TableHead>
          <TableHead>{t("Required|field")}</TableHead>
          <TableHead>{t("From|origin")}</TableHead>
          {onEdit && (
            <TableHead>
              <span className="sr-only">{t("Actions")}</span>
            </TableHead>
          )}
        </TableRow>
      </TableHeader>
      <TableBody>
        {rows.map((row) => (
          <TableRow key={row.path}>
            <TableCell>
              <div className="font-medium">{row.label}</div>
              <div className="font-mono text-xs text-muted-foreground">{row.path}</div>
              {row.description && <div className="text-xs text-muted-foreground">{row.description}</div>}
            </TableCell>
            <TableCell>{row.holds}</TableCell>
            <TableCell>{row.required}</TableCell>
            <TableCell>{row.from}</TableCell>
            {onEdit && (
              <TableCell className="text-right">
                {row.isOwn && (
                  <Button size="sm" variant="ghost" aria-label={t("Edit {label}", { label: row.label })} onClick={() => onEdit(row.path)}>
                    {t("Edit")}
                  </Button>
                )}
              </TableCell>
            )}
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
