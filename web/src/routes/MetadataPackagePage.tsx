import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { exportMetadataPackage, useImportMetadataPackage, type ConfigurationPackage, type MetadataImportResult } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Label } from "@/components/ui/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { canApply, countOutcomes, kindLabels, maxPackageBytes, missingSections, outcomeLabels, packageFileName, parsePackage } from "@/metadataPackages/packageModel";
import { PackagePicker } from "@/metadataPackages/PackagePicker";
import { entriesOf, refusedEntries, selectFrom } from "@/metadataPackages/packageSelection";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";

const everything = (pkg: ConfigurationPackage): ReadonlySet<string> => new Set(entriesOf(pkg).map((entry) => entry.id));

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

function download(pkg: ConfigurationPackage) {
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
 * Moves configuration between environments: types and lists, SLAs, approval policies, the catalog, commands and
 * automation. Imports only add unless asked to update: anything the target already has differently is reported and
 * left alone, and then nothing is imported.
 */
export function MetadataPackagePage() {
  const check = useImportMetadataPackage();
  const save = useImportMetadataPackage();
  const [exporting, setExporting] = useState(false);
  const [exportError, setExportError] = useState<string | null>(null);
  const [exported, setExported] = useState<ConfigurationPackage | null>(null);
  const [toExport, setToExport] = useState<ReadonlySet<string>>(new Set());
  const [fileName, setFileName] = useState<string | null>(null);
  const [pkg, setPkg] = useState<ConfigurationPackage | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [update, setUpdate] = useState(false);
  const [toImport, setToImport] = useState<ReadonlySet<string>>(new Set());
  // Whether the selection changed since it was last checked.
  const [isStale, setIsStale] = useState(false);

  const runExport = async () => {
    setExporting(true);
    setExportError(null);
    setExported(null);
    try {
      const all = await exportMetadataPackage();
      setExported(all);
      setToExport(everything(all));
    } catch (error) {
      setExportError(errorText(error) ?? "The export failed.");
    } finally {
      setExporting(false);
    }
  };

  const runCheck = (from: ConfigurationPackage, chosen: ReadonlySet<string>, mode: boolean) => {
    setToImport(chosen);
    setIsStale(false);
    save.reset();
    check.mutate({ pkg: selectFrom(from, chosen), dryRun: true, update: mode });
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
    const all = everything(parsed.pkg);
    setPkg(parsed.pkg);
    runCheck(parsed.pkg, all, update);
  };

  // The check must match the import, so changing the mode checks the package again.
  const changeMode = (next: boolean) => {
    setUpdate(next);
    save.reset();
    if (pkg) runCheck(pkg, toImport, next);
  };

  const done = save.data;
  const report = done ?? check.data;
  const refused = report && !done ? refusedEntries(report) : new Set<string>();
  const canLeaveOut = pkg !== null && entriesOf(pkg).some((entry) => toImport.has(entry.id) && refused.has(entry.id));
  const leftOut = exported ? missingSections(exported) : [];
  const failure = errorText(check.error) ?? errorText(save.error);

  return (
    <section className="mx-auto grid max-w-5xl gap-4">
      <div>
        <PageTitle>Configuration package <HelpLink topic="metadataPackage" /></PageTitle>
        <p className="text-sm text-muted-foreground">
          Copy configuration from one environment to another, such as from test to production: value lists, types with their fields, rules and lifecycles, SLAs,
          approval policies, catalog items, commands and automation rules.
        </p>
      </div>

      <Card className="grid gap-2">
        <CardTitle>Export</CardTitle>
        <p className="text-sm text-muted-foreground">Choose what to include and download it as a JSON file. It holds only what you can manage. Groups, people and webhooks are named by key, email address and name.</p>
        <div>
          <Button variant="outline" disabled={exporting} onClick={() => void runExport()}>
            {exporting ? "Loading…" : exported ? "Load again" : "Choose what to export"}
          </Button>
        </div>
        {exported && (
          <>
            <PackagePicker pkg={exported} chosen={toExport} onChange={setToExport} missingNote="These have to exist already where you import the package." />
            <div>
              <Button disabled={toExport.size === 0} onClick={() => download(selectFrom(exported, toExport))}>
                Download package
              </Button>
            </div>
          </>
        )}
        {leftOut.length > 0 && (
          <p role="status" className="text-sm">
            Not listed: {leftOut.join(", ")}. You don&apos;t have permission to manage them.
          </p>
        )}
        {exportError && (
          <p role="alert" className="text-sm text-destructive">
            {exportError}
          </p>
        )}
      </Card>

      <Card className="grid gap-2">
        <CardTitle>Import</CardTitle>
        <p className="text-sm text-muted-foreground">
          The package is checked first and nothing changes until you import it. Imports only add: new entries, and new values and labels on existing lists. If
          anything else you select differs here, nothing is imported. Groups, people and webhooks the package names must already exist here.
        </p>
        <label className="flex items-start gap-2 text-sm">
          <input type="checkbox" className="mt-1" checked={update} onChange={(e) => changeMode(e.target.checked)} />
          <span>
            Update existing definitions
            <span className="block text-xs text-muted-foreground">
              Entries that differ here take the package&apos;s version, including whether they are active. Nothing is deleted, and types and fields still can&apos;t
              change.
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
      {pkg && !done && entriesOf(pkg).length > 0 && (
        <Card className="grid gap-2">
          <CardTitle>What to import</CardTitle>
          <PackagePicker
            pkg={pkg}
            chosen={toImport}
            disabled={save.isPending}
            onChange={(chosen) => {
              setToImport(chosen);
              setIsStale(true);
              save.reset();
            }}
            missingNote="Unless these are already here, the check will refuse what uses them."
          />
          <div className="flex flex-wrap gap-2">
            {isStale && (
              <Button disabled={toImport.size === 0} onClick={() => runCheck(pkg, toImport, update)}>
                Check selection
              </Button>
            )}
            {canLeaveOut && !isStale && (
              <Button variant="outline" onClick={() => runCheck(pkg, new Set([...toImport].filter((id) => !refused.has(id))), update)}>
                Leave out what can&apos;t be imported
              </Button>
            )}
          </div>
        </Card>
      )}
      {check.isPending && <p className="text-sm text-muted-foreground">Checking…</p>}

      {report && !isStale && (
        <>
          {done ? (
            <p role="status" className="text-sm">
              {done.applied ? "Imported." : "Nothing was imported: something changed since the check. Choose the file again."} <Summary result={done} />
            </p>
          ) : (
            <div className="flex flex-wrap items-center gap-3">
              {canApply(report) ? (
                <Button disabled={save.isPending || !pkg} onClick={() => pkg && save.mutate({ pkg: selectFrom(pkg, toImport), dryRun: false, update })}>
                  {save.isPending ? "Importing…" : "Import"}
                </Button>
              ) : (
                <p role="alert" className="text-sm">
                  {countOutcomes(report).Conflict + countOutcomes(report).Invalid > 0
                    ? "This package can't be imported. Fix the entries marked below, or leave them out."
                    : "Everything you selected is already here."}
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
                    {done?.applied && item.outcome === "Created" ? "Added" : done?.applied && item.outcome === "Updated" ? "Changed" : outcomeLabels[item.outcome]}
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
