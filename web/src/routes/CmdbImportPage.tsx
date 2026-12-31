import { Link } from "@tanstack/react-router";
import { useMemo, useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useImportConfigurationItems, useType, useTypes, type CiImportResult } from "@/api/queries";
import { maxImportRows, parseCsv, prepareImport, rowOf, type ImportRow } from "@/cmdb/csvImport";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { Select } from "@/components/ui/input";

const maxFileBytes = 2 * 1024 * 1024;

const outcomeLabels: Record<string, string> = { Created: "Created", Existing: "Already exists; left alone", WouldCreate: "Will be created" };

/** Errors by row from a refused import or local checks; errors not about a row are kept under -1. */
function errorsByRow(errors: Readonly<Record<string, string>>): Map<number, string[]> {
  const byRow = new Map<number, string[]>();
  for (const [path, message] of Object.entries(errors)) {
    const { row, field } = rowOf(path);
    const key = row ?? -1;
    byRow.set(key, [...(byRow.get(key) ?? []), field ? `${field}: ${message}` : message]);
  }
  return byRow;
}

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}

/**
 * Imports configuration items of one type from a CSV file: a header row naming the columns (name, description,
 * status, and extension fields by key or label), then one item per row. Every row is checked first; nothing is
 * saved unless every row is valid.
 */
export function CmdbImportPage() {
  const types = useTypes();
  const ciTypes = useMemo(() => (types.data ?? []).filter((t) => t.family === "ConfigurationItem" && !t.isAbstract), [types.data]);
  const [typeKey, setTypeKey] = useState("");
  const chosen = typeKey || ciTypes[0]?.key || "";
  const type = useType(chosen);
  const check = useImportConfigurationItems();
  const save = useImportConfigurationItems();
  const [fileName, setFileName] = useState<string | null>(null);
  const [rows, setRows] = useState<ImportRow[]>([]);
  const [ignored, setIgnored] = useState<string[]>([]);
  const [localErrors, setLocalErrors] = useState<Record<string, string>>({});
  const [problem, setProblem] = useState<string | null>(null);
  const [done, setDone] = useState<CiImportResult | null>(null);

  const reset = () => {
    setRows([]);
    setIgnored([]);
    setLocalErrors({});
    setProblem(null);
    setDone(null);
    check.reset();
    save.reset();
  };

  const load = async (file: File) => {
    reset();
    setFileName(file.name);
    if (file.size > maxFileBytes) {
      setProblem("The file is larger than 2 MB. Split it into smaller files.");
      return;
    }
    const prepared = prepareImport(parseCsv(await file.text()), chosen, type.data?.fields ?? []);
    if ("error" in prepared) {
      setProblem(prepared.error);
      return;
    }
    setRows(prepared.rows);
    setIgnored(prepared.ignored);
    setLocalErrors(prepared.errors);
    if (Object.keys(prepared.errors).length === 0) check.mutate({ rows: prepared.rows, dryRun: true });
  };

  const errors = errorsByRow({ ...localErrors, ...fieldErrors(check.error), ...fieldErrors(save.error) });
  const outcomes = new Map((done ?? check.data)?.rows.map((r) => [r.row, r.outcome]) ?? []);
  const ready = check.data !== undefined && errors.size === 0 && !done;
  const general = generalError(check.error) ?? generalError(save.error);

  return (
    <section className="mx-auto grid max-w-5xl gap-4">
      <div>
        <Link to="/cmdb" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
          ← Configuration items
        </Link>
        <PageTitle className="mt-1">Import configuration items <HelpLink topic="cmdbImport" /></PageTitle>
        <p className="text-sm text-muted-foreground">
          A CSV file with a header row: <code>name</code> (required), <code>description</code>, <code>status</code> (Active, Inactive or Retired), and the type&apos;s
          fields by key or label. Separate several choices with semicolons. Up to {maxImportRows} items; items whose type and name already exist are left alone, so
          a file can be imported again.
        </p>
      </div>

      <Card className="grid gap-4 sm:grid-cols-2">
        <div className="grid gap-1.5">
          <Label htmlFor="import-type">Type</Label>
          <Select
            id="import-type"

            value={chosen}
            onChange={(e) => {
              setTypeKey(e.target.value);
              setFileName(null);
              reset();
            }}
          >
            {ciTypes.map((t) => (
              <option key={t.key} value={t.key}>
                {t.name}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="import-file">CSV file</Label>
          <input
            id="import-file"
            type="file"
            accept=".csv,text/csv"
            disabled={!type.data}
            className="w-full min-w-0 text-sm"
            onChange={(e) => {
              const file = e.target.files?.[0];
              if (file) void load(file);
              e.target.value = "";
            }}
          />
          {fileName && <p className="text-xs text-muted-foreground">{fileName}</p>}
        </div>
      </Card>

      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {problem}
        </p>
      )}
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      {ignored.length > 0 && (
        <p className="text-sm text-amber-700">
          These columns match no field of {type.data?.name ?? chosen} and won&apos;t be imported: {ignored.join(", ")}.
        </p>
      )}
      {errors.size > 0 && (
        <p role="alert" className="text-sm text-destructive">
          Nothing was imported. Fix the rows marked below and choose the file again.
          {errors.get(-1)?.map((m) => ` ${m}`)}
        </p>
      )}
      {done && (
        <p role="status" className="text-sm">
          Imported {done.created} new {done.created === 1 ? "item" : "items"}; {done.existing} already existed.{" "}
          <Link to="/cmdb" className="underline underline-offset-4">
            Back to configuration items
          </Link>
        </p>
      )}

      {rows.length > 0 && (
        <>
          {ready && (
            <div className="flex items-center gap-3">
              <Button disabled={save.isPending || check.data.created === 0} onClick={() => save.mutate({ rows, dryRun: false }, { onSuccess: setDone })}>
                {save.isPending ? "Importing…" : `Import ${check.data.created} ${check.data.created === 1 ? "item" : "items"}`}
              </Button>
              <span className="text-sm text-muted-foreground">
                {check.data.existing > 0 ? `${check.data.existing} already exist and will be left alone.` : "All rows are valid."}
              </span>
            </div>
          )}
          {check.isPending && <p className="text-sm text-muted-foreground">Checking…</p>}
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Line</TableHead>
                <TableHead>Name</TableHead>
                <TableHead>Status</TableHead>
                <TableHead>Result</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {rows.map((row, i) => {
                const rowErrors = errors.get(i);
                const outcome = outcomes.get(i);
                return (
                  // Rows have no id of their own; their position is what errors refer to.
                  <TableRow key={i}>
                    <TableCell>{i + 2}</TableCell>
                    <TableCell>{row.name || <span className="text-muted-foreground">(none)</span>}</TableCell>
                    <TableCell>{row.status ?? "Active"}</TableCell>
                    <TableCell>
                      {rowErrors ? (
                        <ul className="text-sm text-destructive">
                          {rowErrors.map((m) => (
                            <li key={m}>{m}</li>
                          ))}
                        </ul>
                      ) : outcome ? (
                        (outcomeLabels[outcome] ?? outcome)
                      ) : (
                        "—"
                      )}
                    </TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        </>
      )}
    </section>
  );
}
