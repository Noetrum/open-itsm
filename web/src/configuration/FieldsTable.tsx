import { Link } from "@tanstack/react-router";
import type { ReactNode } from "react";
import type { ResolvedType } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { fieldTypeLabel } from "./typeModel";

const link = "underline underline-offset-4";

const coreKindLabels: Readonly<Record<string, string>> = {
  Choice: "One choice",
  Level: "Level",
  Boolean: "Yes or no",
  LongText: "Long text",
  Person: "Person",
  DateTime: "Date and time",
};

function ListLink({ listKey }: { listKey: string }) {
  return (
    <>
      {" "}
      from{" "}
      <Link to="/lists/$key" params={{ key: listKey }} className={link}>
        {listKey}
      </Link>
    </>
  );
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
    label: field.label,
    description: field.description,
    holds: (
      <>
        {fieldTypeLabel(field.type)}
        {field.listKey && <ListLink listKey={field.listKey} />}
        {field.options.length > 0 && `: ${field.options.join(", ")}`}
        {field.referenceTypeKey && `: ${typeName(field.referenceTypeKey)}`}
        {field.maxLength && `, up to ${field.maxLength} characters`}
      </>
    ),
    required: field.isRequired ? "Always" : field.requiredWhen ? "Sometimes" : "—",
    from: own ? (
      <Badge tone="accent">This type</Badge>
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
      label: f.label,
      holds: (
        <>
          {coreKindLabels[f.kind] ?? f.kind}
          {f.listKey && <ListLink listKey={f.listKey} />}
        </>
      ),
      required: f.requiredToResolve ? "To resolve" : "—",
      from: <Badge>Built in</Badge>,
    })),
    ...type.fields.map((f) => customField(type, f, typeName)),
  ];
  if (rows.length === 0) return <p className="text-sm text-muted-foreground">No fields besides the ones every record has.</p>;
  return (
    <Table aria-label="Fields">
      <TableHeader>
        <TableRow>
          <TableHead>Field</TableHead>
          <TableHead>Holds</TableHead>
          <TableHead>Required</TableHead>
          <TableHead>From</TableHead>
          {onEdit && (
            <TableHead>
              <span className="sr-only">Actions</span>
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
                  <Button size="sm" variant="ghost" aria-label={`Edit ${row.label}`} onClick={() => onEdit(row.path)}>
                    Edit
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
