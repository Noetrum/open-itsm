import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { exportMetadataPackage, useImportMetadataPackage, type MetadataImportResult, type MetadataPackage } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { canApply, countOutcomes, kindLabels, maxPackageBytes, outcomeLabels, packageFileName, parsePackage } from "@/metadataPackages/packageModel";
import { HelpLink } from "@/help/HelpLink";

const outcomeStyles: Record<string, string> = {
  Conflict: "text-destructive",
  Invalid: "text-destructive",
  Unchanged: "text-muted-foreground",
};

function errorText(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  const fields = Object.values(fieldErrors(error));
  return fields.length > 0 ? fields.join(" ") : error.message;
}

function download(pkg: MetadataPackage) {
  const url = URL.createObjectURL(new Blob([JSON.stringify(pkg, null, 2)], { type: "application/json" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = packageFileName(new Date());
  link.click();
  // Revoking at once can cancel the download in some browsers.
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

function Summary({ result }: { result: MetadataImportResult }) {
  const counts = countOutcomes(result);
  const parts = (["Created", "Updated", "Unchanged", "Conflict", "Invalid"] as const).filter((o) => counts[o] > 0).map((o) => `${counts[o]} ${outcomeLabels[o].toLowerCase()}`);
  return <span className="text-sm text-muted-foreground">{parts.join(" · ") || "The package is empty."}</span>;
}

/**
 * Moves admin-defined metadata (value lists, types, fields, rules, lifecycles) between environments. Imports only
 * add: anything the target already has differently is reported and left alone, and then nothing is imported.
 */
export function MetadataPackagePage() {
  const check = useImportMetadataPackage();
  const save = useImportMetadataPackage();
  const [exporting, setExporting] = useState(false);
  const [exportError, setExportError] = useState<string | null>(null);
  const [fileName, setFileName] = useState<string | null>(null);
  const [pkg, setPkg] = useState<MetadataPackage | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [update, setUpdate] = useState(false);

  const runExport = async () => {
    setExporting(true);
    setExportError(null);
    try {
      download(await exportMetadataPackage());
    } catch (error) {
      setExportError(errorText(error) ?? "The export failed.");
    } finally {
      setExporting(false);
    }
  };

  const load = async (file: File) => {
    setFileName(file.name);
    setPkg(null);
    setProblem(null);
    check.reset();
    save.reset();
    if (file.size > maxPackageBytes) {
      setProblem("The file is larger than 5 MB.");
      return;
    }
    const parsed = parsePackage(await file.text());
    if ("error" in parsed) {
      setProblem(parsed.error);
      return;
    }
    setPkg(parsed.pkg);
    check.mutate({ pkg: parsed.pkg, dryRun: true, update });
  };

  // The check must match the import, so changing the mode checks the package again.
  const changeMode = (next: boolean) => {
    setUpdate(next);
    save.reset();
    if (pkg) check.mutate({ pkg, dryRun: true, update: next });
  };

  const done = save.data;
  const report = done ?? check.data;
  const failure = errorText(check.error) ?? errorText(save.error);

  return (
    <section className="mx-auto grid max-w-5xl gap-4">
      <div>
        <h1 className="text-xl font-semibold">Metadata package <HelpLink topic="metadataPackage" /></h1>
        <p className="text-sm text-muted-foreground">
          Copy configuration from one environment to another, such as from test to production: value lists, types, and the fields, rules and lifecycles declared
          on them, including those added to built-in types.
        </p>
      </div>

      <Card className="grid gap-2">
        <h2 className="font-medium">Export</h2>
        <p className="text-sm text-muted-foreground">Download this environment&apos;s admin-defined metadata as a JSON file.</p>
        <div>
          <Button variant="outline" disabled={exporting} onClick={() => void runExport()}>
            {exporting ? "Exporting…" : "Download package"}
          </Button>
        </div>
        {exportError && (
          <p role="alert" className="text-sm text-destructive">
            {exportError}
          </p>
        )}
      </Card>

      <Card className="grid gap-2">
        <h2 className="font-medium">Import</h2>
        <p className="text-sm text-muted-foreground">
          The package is checked first and nothing changes until you import it. Imports only add: new lists, types, fields, rules and lifecycles, and new
          values and labels on existing lists. Values are never removed or deactivated. If anything else differs here, nothing is imported.
        </p>
        <label className="flex items-start gap-2 text-sm">
          <input type="checkbox" className="mt-1" checked={update} onChange={(e) => changeMode(e.target.checked)} />
          <span>
            Update existing definitions
            <span className="block text-xs text-muted-foreground">
              Lists, rules and lifecycles that differ here take the package&apos;s version, including deactivated values. Nothing is deleted, and types and
              fields still can&apos;t change.
            </span>
          </span>
        </label>
        <Label htmlFor="package-file">Package file</Label>
        <input
          id="package-file"
          type="file"
          accept=".json,application/json"
          className="w-full min-w-0 text-sm"
          onChange={(e) => {
            const file = e.target.files?.[0];
            if (file) void load(file);
            e.target.value = "";
          }}
        />
        {fileName && <p className="text-xs text-muted-foreground">{fileName}</p>}
      </Card>

      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {problem}
        </p>
      )}
      {failure && (
        <p role="alert" className="text-sm text-destructive">
          {failure}
        </p>
      )}
      {check.isPending && <p className="text-sm text-muted-foreground">Checking…</p>}

      {report && (
        <>
          {done ? (
            <p role="status" className="text-sm">
              {done.applied ? "Imported." : "Nothing was imported: something changed since the check. Choose the file again."} <Summary result={done} />
            </p>
          ) : (
            <div className="flex flex-wrap items-center gap-3">
              {canApply(report) ? (
                <Button disabled={save.isPending || !pkg} onClick={() => pkg && save.mutate({ pkg, dryRun: false, update })}>
                  {save.isPending ? "Importing…" : "Import"}
                </Button>
              ) : (
                <p role="alert" className="text-sm">
                  {countOutcomes(report).Conflict + countOutcomes(report).Invalid > 0
                    ? "This package can't be imported. Fix the entries marked below."
                    : "Everything in this package is already here."}
                </p>
              )}
              <Summary result={report} />
            </div>
          )}
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>What</TableHead>
                <TableHead>Key</TableHead>
                <TableHead>Result</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {report.items.map((item, i) => (
                // Keys can repeat (several package-level problems), so the position keeps rows apart.
                <TableRow key={`${i}:${item.kind}:${item.key}`}>
                  <TableCell>{kindLabels[item.kind] ?? item.kind}</TableCell>
                  <TableCell>
                    <code className="text-xs">{item.key}</code>
                  </TableCell>
                  <TableCell className={outcomeStyles[item.outcome]}>
                    {done?.applied && item.outcome === "Created" ? "Added" : done?.applied && item.outcome === "Updated" ? "Values or labels added" : outcomeLabels[item.outcome]}
                    {item.messages.map((m) => (
                      <span key={m} className="block text-xs">
                        {m}
                      </span>
                    ))}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </>
      )}
    </section>
  );
}
