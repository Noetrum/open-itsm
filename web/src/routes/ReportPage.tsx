import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteReport, useReportFigures, useReportPreview, useSavedReport, useSaveReport, type ReportDefinition, type SavedReport } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { confirmAction } from "@/components/ui/confirm";
import { Input } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { t } from "@/i18n/i18n";
import { formatDay } from "@/lib/dates";
import { useSettled } from "@/lib/useSettled";
import { DefinitionInput } from "@/reports/DefinitionInput";
import { ReportChart } from "@/reports/ReportChart";
import { describeReport, newReport } from "@/reports/savedReportModel";
import { SharingInput } from "@/reports/SharingInput";

const back = (
  <Link to="/reports" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
    {t("← Reports")}
  </Link>
);

/** What the report shows now, kept up to date while it's being changed. */
function Preview({ definition }: { definition: ReportDefinition }) {
  const settled = useSettled(definition);
  const preview = useReportPreview(settled);
  return (
    <Card className="grid content-start gap-3">
      <CardTitle>{t("Preview")}</CardTitle>
      <p className="text-xs text-muted-foreground">{describeReport(definition)}</p>
      {preview.isError ? (
        <ErrorMessage onRetry={() => void preview.refetch()}>{Object.values(fieldErrors(preview.error))[0] ?? preview.error.message}</ErrorMessage>
      ) : !preview.data || preview.isPlaceholderData || settled !== definition ? (
        <Loading />
      ) : (
        <ReportChart label={t("Preview")} definition={settled} figures={preview.data} />
      )}
    </Card>
  );
}

interface EditorProps {
  /** The report to start from. */
  start?: SavedReport;
  /** Saves a new one rather than changing it. */
  copy?: boolean;
  onDone: () => void;
}

function Editor({ start, copy = false, onDone }: EditorProps) {
  const navigate = useNavigate();
  const save = useSaveReport();
  // The version shown when the form opened: a refetch mustn't pair these values with a newer one.
  const [existing] = useState(start && !copy ? { id: start.id, version: start.version } : undefined);
  const [name, setName] = useState(start ? (copy ? t("{name} (copy)", { name: start.name }).slice(0, 100) : start.name) : "");
  const [description, setDescription] = useState(start?.description ?? "");
  const [definition, setDefinition] = useState<ReportDefinition>(start?.definition ?? newReport);
  const [sharing, setSharing] = useState(start && !copy ? start.sharing : { audience: "Private" as const, roles: [] });
  const [filterProblem, setFilterProblem] = useState<string | null>(null);
  const [attempted, setAttempted] = useState(false);
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);

  const errors = fieldErrors(save.error);
  const problem =
    save.error instanceof ApiError && save.error.status === 412
      ? t("Someone else changed this report. Reload the page to see their change, then save again.")
      : save.error && Object.keys(errors).length === 0
        ? save.error.message
        : undefined;

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if (filterProblem) return;
    save.mutate(
      { request: { name, description: description || null, definition, sharing }, ...(existing && { existing }) },
      {
        onSuccess: (saved) => {
          setDirty(false);
          if (existing) onDone();
          else void navigate({ to: "/reports/$id", params: { id: saved.id }, ignoreBlocker: true });
        },
      },
    );
  };

  return (
    <section className="grid gap-4">
      <PageHeader back={back} title={existing ? t("Edit {name}", { name: start?.name ?? "" }) : t("New report")} />
      <div className="grid items-start gap-4 lg:grid-cols-2">
        <Card>
          <form noValidate aria-label={t("Report")} className="grid gap-4" onSubmit={submit} onChange={() => setDirty(true)}>
            <FormRow id="report-name" label={t("Name")} required message={errors.name}>
              <Input id="report-name" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} {...invalidProps("report-name", errors.name)} />
            </FormRow>
            <FormRow id="report-description" label={t("Description")} message={errors.description}>
              <Input id="report-description" value={description} maxLength={500} onChange={(e) => setDescription(e.target.value)} {...invalidProps("report-description", errors.description)} />
            </FormRow>
            <DefinitionInput value={definition} errors={errors} onChange={setDefinition} onFilterProblem={setFilterProblem} />
            <SharingInput value={sharing} error={errors["sharing.roles"] ?? errors.sharing} onChange={setSharing} />
            {(problem ?? (attempted ? filterProblem : null)) && (
              <FormAlert>
                {problem ?? filterProblem}
              </FormAlert>
            )}
            <FormActions>
              <Button type="submit" disabled={save.isPending}>
                {save.isPending ? t("Saving…") : t("Save report")}
              </Button>
              <Button variant="outline" disabled={save.isPending} onClick={onDone}>
                {t("Cancel")}
              </Button>
            </FormActions>
          </form>
        </Card>
        <div className="lg:sticky lg:top-20">
          <Preview definition={definition} />
        </div>
      </div>
    </section>
  );
}

export function NewReportPage() {
  const navigate = useNavigate();
  return <Editor onDone={() => void navigate({ to: "/reports" })} />;
}

function View({ report, onEdit, onCopy }: { report: SavedReport; onEdit: () => void; onCopy: () => void }) {
  const navigate = useNavigate();
  const figures = useReportFigures(report.id);
  const remove = useDeleteReport();
  const askToDelete = async () => {
    const description = report.sharing.audience === "Private" ? t("It also disappears from your dashboards.") : t("It also disappears for everyone it's shared with, and from dashboards.");
    if (!(await confirmAction({ title: t("Delete “{name}”?", { name: report.name }), description, action: t("Delete report") }))) return;
    remove.mutate({ id: report.id, version: report.version }, { onSuccess: () => void navigate({ to: "/reports" }) });
  };
  return (
    <section className="grid gap-4">
      <PageHeader
        back={back}
        title={report.name}
        description={report.description}
        actions={
          <>
            {report.canEdit && (
              <Button variant="outline" onClick={onEdit}>
                {t("Edit")}
              </Button>
            )}
            <Button variant="outline" onClick={onCopy}>
              {t("Make a copy")}
            </Button>
            {report.canEdit && (
              <Button variant="destructive-outline" disabled={remove.isPending} onClick={() => void askToDelete()}>
                {t("Delete")}
              </Button>
            )}
          </>
        }
      />
      {remove.error && <ErrorMessage>{remove.error.message}</ErrorMessage>}
      <Card className="grid gap-4">
        <p className="text-sm text-muted-foreground">
          {describeReport(report.definition)}
          {figures.data?.from && ` (${t("{from} to {until}", { from: formatDay(figures.data.from), until: formatDay(figures.data.to) })})`}. {t("Covers tickets you can report on and read.")}
          {!report.isMine && ` ${t("Made by {name}.", { name: report.owner.displayName })}`}
        </p>
        {figures.isPending ? (
          <Loading rows={6} />
        ) : figures.isError ? (
          <ErrorMessage onRetry={() => void figures.refetch()}>{figures.error.message}</ErrorMessage>
        ) : (
          <ReportChart label={report.name} definition={report.definition} figures={figures.data} />
        )}
      </Card>
    </section>
  );
}

export function ReportPage({ id }: { id: string }) {
  const report = useSavedReport(id);
  const [mode, setMode] = useState<"view" | "edit" | "copy">("view");
  if (report.isPending) return <Loading />;
  if (report.isError) return <ErrorMessage onRetry={() => void report.refetch()}>{report.error.message}</ErrorMessage>;
  if (mode === "view") return <View report={report.data} onEdit={() => setMode("edit")} onCopy={() => setMode("copy")} />;
  return <Editor key={mode} start={report.data} copy={mode === "copy"} onDone={() => setMode("view")} />;
}
