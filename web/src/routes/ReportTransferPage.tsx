import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { exportReports, useImportReports, useMe, useReportRoles, type ReportExportLevel, type ReportFile, type ReportImportItem, type ReportImportSharing } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Select } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { ErrorMessage } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { FormRow } from "@/forms/FormRow";
import { toLocalInput } from "@/forms/localDateTime";
import { HelpLink } from "@/help/HelpLink";
import { shipped, t } from "@/i18n/i18n";
import { saveBlob } from "@/lib/saveBlob";
import { canImport, describeCounts, entriesOf, entryId, exportLevels, isRefused, maxReportFileBytes, outcomeLabels, parseReportFile, selectFrom } from "@/reports/reportFileModel";
import { describeSharing } from "@/reports/savedReportModel";
import { refusal } from "@/i18n/refusals/refusals";

function errorText(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  const fields = Object.values(fieldErrors(error));
  return fields.length > 0 ? fields.join(" ") : error.message;
}

function ExportCard() {
  const [level, setLevel] = useState<ReportExportLevel>("Everyone");
  const [isExporting, setIsExporting] = useState(false);
  const [result, setResult] = useState<{ text: string } | { error: string } | null>(null);

  const run = async () => {
    setIsExporting(true);
    setResult(null);
    try {
      const file = await exportReports(level);
      const entries = entriesOf(file);
      if (entries.length === 0) {
        setResult({ text: t("There's nothing to export at this level.") });
        return;
      }
      saveBlob(new Blob([JSON.stringify(file, null, 2)], { type: "application/json" }), `noetrum-reports-${toLocalInput(new Date().toISOString()).slice(0, 10)}.json`);
      const missing = (file.dashboards ?? []).reduce((sum, d) => sum + (d.missingReports ?? 0), 0);
      setResult({ text: [t("Downloaded {what}.", { what: describeCounts(entries) }), missing > 0 && t("Left out of dashboards, because they're shared less widely or you can't see them: {count}.", { count: missing })].filter(Boolean).join(" ") });
    } catch (error) {
      setResult({ error: errorText(error) ?? t("The export failed.") });
    } finally {
      setIsExporting(false);
    }
  };

  return (
    <Card className="grid gap-3">
      <CardTitle>{t("Export")}</CardTitle>
      <p className="max-w-prose text-sm text-muted-foreground">
        {t("The file has no figures. It does have names, descriptions and conditions as they are, and conditions can name people and teams: check it before you pass it on.")}
      </p>
      <FormRow id="export-level" label={t("Which reports and dashboards")}>
        <Select id="export-level" value={level} onChange={(e) => setLevel(e.target.value as ReportExportLevel)}>
          {exportLevels.map((l) => (
            <option key={l.key} value={l.key}>
              {l.label}
            </option>
          ))}
        </Select>
      </FormRow>
      <div>
        <Button disabled={isExporting} onClick={() => void run()}>
          {isExporting ? t("Exporting…") : t("Download")}
        </Button>
      </div>
      {result &&
        ("error" in result ? (
          <ErrorMessage>{result.error}</ErrorMessage>
        ) : (
          <p role="status" className="text-sm">
            {result.text}
          </p>
        ))}
    </Card>
  );
}

function Result({ item, done }: { item: ReportImportItem; done: boolean }) {
  return (
    <>
      <span className={isRefused(item) ? "text-destructive" : undefined}>{done && item.outcome === "Created" ? t("Added") : outcomeLabels[item.outcome]}</span>
      {item.messages.map((message) => (
        <span key={message} className="block text-xs text-muted-foreground">
          {refusal(message)}
        </span>
      ))}
    </>
  );
}

function ImportCard() {
  const canShare = useMe().data?.permissions.some((p) => p.permission === "reports.share") ?? false;
  const roles = useReportRoles({ enabled: canShare });
  const roleNames = new Map(roles.data?.map((r) => [r.key, shipped(r.name)]));
  const check = useImportReports();
  const save = useImportReports();
  const [fileName, setFileName] = useState<string | null>(null);
  const [file, setFile] = useState<ReportFile | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set());
  const [sharing, setSharing] = useState<ReportImportSharing>("Private");

  // What's imported must be what was checked, so every change is checked again.
  const runCheck = (from: ReportFile, ids: ReadonlySet<string>, share: ReportImportSharing) => {
    setChosen(ids);
    setSharing(share);
    save.reset();
    if (ids.size === 0) check.reset();
    else check.mutate({ file: selectFrom(from, ids), dryRun: true, sharing: share });
  };

  const load = async (given: File) => {
    setFileName(given.name);
    setFile(null);
    setProblem(null);
    check.reset();
    save.reset();
    if (given.size > maxReportFileBytes) {
      setProblem(t("The file is larger than 1 MB."));
      return;
    }
    const parsed = parseReportFile(await given.text());
    if ("error" in parsed) {
      setProblem(parsed.error);
      return;
    }
    const entries = entriesOf(parsed.file);
    if (entries.length === 0) {
      setProblem(t("The file has no reports or dashboards."));
      return;
    }
    setFile(parsed.file);
    runCheck(parsed.file, new Set(entries.map((e) => e.id)), sharing);
  };

  const done = save.data?.applied === true;
  const report = save.data ?? check.data;
  const results = new Map(report?.items.map((item) => [entryId(item.kind, item.key), item]));
  const refused = new Set([...results].filter(([, item]) => isRefused(item)).map(([id]) => id));
  const failure = errorText(check.error) ?? errorText(save.error);
  const isBusy = check.isPending || save.isPending;

  return (
    <Card className="grid gap-3">
      <CardTitle>{t("Import")}</CardTitle>
      <p className="max-w-prose text-sm text-muted-foreground">
        {t("What you import becomes yours. Nothing that exists is changed, and what you already have is skipped. The file is checked first. Teams and people it names have to exist here.")}
      </p>
      {canShare && (
        <FormRow id="import-sharing" label={t("Who sees them")}>
          <Select id="import-sharing" value={sharing} disabled={isBusy || done} onChange={(e) => (file ? runCheck(file, chosen, e.target.value as ReportImportSharing) : setSharing(e.target.value as ReportImportSharing))}>
            <option value="Private">{t("Only me")}</option>
            <option value="AsFile">{t("As in the file")}</option>
          </Select>
        </FormRow>
      )}
      <FormRow id="report-file" label={t("File")}>
        <input
          id="report-file"
          type="file"
          accept=".json,application/json"
          className="w-full min-w-0 text-sm"
          onChange={(e) => {
            const given = e.target.files?.[0];
            if (given) void load(given);
            e.target.value = "";
          }}
        />
      </FormRow>
      {fileName && <p className="text-xs text-muted-foreground">{fileName}</p>}
      {(problem ?? failure) && <ErrorMessage>{problem ?? failure}</ErrorMessage>}
      {file && (
        <>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t("Import")}</TableHead>
                <TableHead>{t("Kind")}</TableHead>
                <TableHead>{t("Who sees it")}</TableHead>
                <TableHead>{t("Result")}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {entriesOf(file).map((entry) => {
                const item = results.get(entry.id);
                return (
                  <TableRow key={entry.id} className="align-top">
                    <TableCell>
                      <label className="flex items-start gap-2">
                        <input
                          type="checkbox"
                          className="mt-1"
                          checked={chosen.has(entry.id)}
                          disabled={save.isPending || done}
                          onChange={(e) => {
                            const next = new Set(chosen);
                            if (e.target.checked) next.add(entry.id);
                            else next.delete(entry.id);
                            runCheck(file, next, sharing);
                          }}
                        />
                        <span className="min-w-0 break-words">{entry.name}</span>
                      </label>
                    </TableCell>
                    <TableCell>{entry.kind === "report" ? t("Report") : t("Dashboard")}</TableCell>
                    <TableCell>{item && !isRefused(item) && <Badge tone={item.sharing.audience === "Private" ? "neutral" : "info"}>{describeSharing(item.sharing, roleNames)}</Badge>}</TableCell>
                    <TableCell>
                      {item ? <Result item={item} done={done} /> : <span className="text-muted-foreground">{!chosen.has(entry.id) ? t("Left out") : check.isPending ? t("Checking…") : t("Not checked")}</span>}
                    </TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
          {done ? (
            <p role="status" className="text-sm">
              {t("Imported {what}.", { what: describeCounts(report?.items.filter((item) => item.outcome === "Created") ?? []) })}{" "}
              <Link to="/reports" className="text-primary underline-offset-4 hover:underline">
                {t("Go to reports")}
              </Link>
            </p>
          ) : (
            <div className="flex flex-wrap items-center gap-3">
              <Button
                disabled={isBusy || !check.data || !canImport(check.data) || save.data !== undefined}
                onClick={() => save.mutate({ file: selectFrom(file, chosen), dryRun: false, sharing })}
              >
                {save.isPending ? t("Importing…") : t("Import")}
              </Button>
              {refused.size > 0 && (
                <>
                  <Button variant="outline" disabled={isBusy} onClick={() => runCheck(file, new Set([...chosen].filter((id) => !refused.has(id))), sharing)}>
                    {t("Leave out what can't be added")}
                  </Button>
                  <p role="alert" className="text-sm">
                    {save.data ? t("Nothing was imported: something changed since the check.") : t("Nothing is imported while something you selected can't be added.")}
                  </p>
                </>
              )}
              {check.data && refused.size === 0 && !canImport(check.data) && (
                <p role="status" className="text-sm">
                  {t("You already have everything you selected.")}
                </p>
              )}
            </div>
          )}
        </>
      )}
    </Card>
  );
}

/** Moves saved reports and dashboards to another environment, or to another person. */
export function ReportTransferPage() {
  return (
    <section className="mx-auto grid max-w-5xl gap-4">
      <PageHeader
        back={
          <Link to="/reports" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            {t("← Reports")}
          </Link>
        }
        title={
          <>
            {t("Export and import reports")} <HelpLink topic="reportTransfer" />
          </>
        }
        description={t("Copy saved reports and dashboards to another environment as a file.")}
      />
      <ExportCard />
      <ImportCard />
    </section>
  );
}
