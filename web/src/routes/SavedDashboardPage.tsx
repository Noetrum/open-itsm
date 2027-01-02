import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FormSection } from "@/forms/FormSection";
import { Link, useNavigate } from "@tanstack/react-router";
import { ArrowDown, ArrowUp, ChartColumn, X } from "lucide-react";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteDashboard, useSavedDashboard, useSavedReports, useSaveDashboard, type SavedDashboard } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { confirmAction } from "@/components/ui/confirm";
import { Input, Select } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { HomePageButton } from "@/reports/HomePageButton";
import { ReportCard } from "@/reports/ReportCard";
import { SharingInput } from "@/reports/SharingInput";

const maxTiles = 12;
const back = (
  <Link to="/reports" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
    ← Reports
  </Link>
);

interface Tile {
  reportId: string;
  isWide: boolean;
  /** Undefined when this person can't see the report. */
  name: string | undefined;
  isPrivate: boolean;
}

function Editor({ start, onDone }: { start?: SavedDashboard; onDone: () => void }) {
  const navigate = useNavigate();
  const save = useSaveDashboard();
  const reports = useSavedReports();
  // The version shown when the form opened: a refetch mustn't pair these values with a newer one.
  const [existing] = useState(start && { id: start.id, version: start.version });
  const [name, setName] = useState(start?.name ?? "");
  const [description, setDescription] = useState(start?.description ?? "");
  const [sharing, setSharing] = useState(start?.sharing ?? { audience: "Private" as const, roles: [] });
  const [tiles, setTiles] = useState<readonly Tile[]>(
    () => start?.tiles.map((t) => ({ reportId: t.reportId, isWide: t.isWide, name: t.report?.name, isPrivate: t.report?.sharing.audience === "Private" })) ?? [],
  );
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);

  const changeTiles = (next: readonly Tile[]) => {
    setTiles(next);
    setDirty(true);
  };
  const move = (index: number, by: -1 | 1) => {
    const next = [...tiles];
    const [moved] = next.splice(index, 1);
    if (moved) next.splice(index + by, 0, moved);
    changeTiles(next);
  };
  const errors = fieldErrors(save.error);
  const problem =
    save.error instanceof ApiError && save.error.status === 412
      ? "Someone else changed this dashboard. Reload the page to see their change, then save again."
      : save.error && Object.keys(errors).length === 0
        ? save.error.message
        : undefined;
  const offered = reports.data?.filter((r) => !tiles.some((t) => t.reportId === r.id)) ?? [];

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    save.mutate(
      { request: { name, description: description || null, sharing, tiles: tiles.map(({ reportId, isWide }) => ({ reportId, isWide })) }, ...(existing && { existing }) },
      {
        onSuccess: (saved) => {
          setDirty(false);
          if (existing) onDone();
          else void navigate({ to: "/dashboards/$id", params: { id: saved.id }, ignoreBlocker: true });
        },
      },
    );
  };

  return (
    <section className="mx-auto grid w-full max-w-3xl gap-4">
      <PageHeader back={back} title={start ? `Edit ${start.name}` : "New dashboard"} />
      <Card>
        <form noValidate aria-label="Dashboard" className="grid gap-4" onSubmit={submit} onChange={() => setDirty(true)}>
          <FormRow id="dashboard-name" label="Name" required message={errors.name}>
            <Input id="dashboard-name" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} {...invalidProps("dashboard-name", errors.name)} />
          </FormRow>
          <FormRow id="dashboard-description" label="Description" message={errors.description}>
            <Input id="dashboard-description" value={description} maxLength={500} onChange={(e) => setDescription(e.target.value)} {...invalidProps("dashboard-description", errors.description)} />
          </FormRow>
          <FormSection title="Reports" icon={ChartColumn}>
            {tiles.length > 0 && (
              <ol className="grid gap-2">
                {tiles.map((t, i) => {
                  const label = t.name ?? "A report you can't see";
                  return (
                    <li key={t.reportId} className="flex flex-wrap items-center gap-2 rounded-md border px-3 py-2 text-sm">
                      <span className="min-w-0 flex-1 basis-40">
                        {label}
                        {t.isPrivate && sharing.audience !== "Private" && <span className="block text-xs text-muted-foreground">Only you see this one until you share the report too.</span>}
                      </span>
                      <label className="flex items-center gap-2">
                        <input type="checkbox" aria-label={`Show ${label} full width`} checked={t.isWide} onChange={(e) => changeTiles(tiles.map((x) => (x === t ? { ...t, isWide: e.target.checked } : x)))} />
                        Full width
                      </label>
                      <Button size="sm" variant="ghost" aria-label={`Move ${label} up`} disabled={i === 0} onClick={() => move(i, -1)}>
                        <ArrowUp aria-hidden="true" />
                      </Button>
                      <Button size="sm" variant="ghost" aria-label={`Move ${label} down`} disabled={i === tiles.length - 1} onClick={() => move(i, 1)}>
                        <ArrowDown aria-hidden="true" />
                      </Button>
                      <Button size="sm" variant="ghost" aria-label={`Remove ${label}`} onClick={() => changeTiles(tiles.filter((x) => x !== t))}>
                        <X aria-hidden="true" />
                      </Button>
                    </li>
                  );
                })}
              </ol>
            )}
            {reports.isError ? (
              <ErrorMessage onRetry={() => void reports.refetch()}>{reports.error.message}</ErrorMessage>
            ) : tiles.length >= maxTiles ? (
              <p className="text-sm text-muted-foreground">A dashboard shows at most {maxTiles} reports.</p>
            ) : (
              <Select
                aria-label="Add a report"
                value=""
                disabled={offered.length === 0}
                onChange={(e) => {
                  const report = offered.find((r) => r.id === e.target.value);
                  if (report) changeTiles([...tiles, { reportId: report.id, isWide: report.definition.interval !== null, name: report.name, isPrivate: report.sharing.audience === "Private" }]);
                }}
              >
                <option value="">{reports.data?.length === 0 ? "Save a report first" : "Add a report…"}</option>
                {offered.map((r) => (
                  <option key={r.id} value={r.id}>
                    {r.name}
                  </option>
                ))}
              </Select>
            )}
            {errors.tiles && (
              <p role="alert" className="text-sm text-destructive">
                {errors.tiles}
              </p>
            )}
          </FormSection>
          <SharingInput value={sharing} error={errors["sharing.roles"] ?? errors.sharing} onChange={setSharing} />
          {problem && (
            <FormAlert>
              {problem}
            </FormAlert>
          )}
          <FormActions>
            <Button type="submit" disabled={save.isPending}>
              {save.isPending ? "Saving…" : "Save dashboard"}
            </Button>
            <Button variant="outline" disabled={save.isPending} onClick={onDone}>
              Cancel
            </Button>
          </FormActions>
        </form>
      </Card>
    </section>
  );
}

export function NewDashboardPage() {
  const navigate = useNavigate();
  return <Editor onDone={() => void navigate({ to: "/reports" })} />;
}

export function SavedDashboardPage({ id }: { id: string }) {
  const navigate = useNavigate();
  const dashboard = useSavedDashboard(id);
  const remove = useDeleteDashboard();
  const [editing, setEditing] = useState(false);
  if (dashboard.isPending) return <Loading />;
  if (dashboard.isError) return <ErrorMessage onRetry={() => void dashboard.refetch()}>{dashboard.error.message}</ErrorMessage>;
  const d = dashboard.data;
  if (editing) return <Editor start={d} onDone={() => setEditing(false)} />;

  const hidden = d.tiles.filter((t) => t.report === null).length;
  const askToDelete = async () => {
    if (!(await confirmAction({ title: `Delete “${d.name}”?`, description: "The reports on it stay.", action: "Delete dashboard" }))) return;
    remove.mutate({ id: d.id, version: d.version }, { onSuccess: () => void navigate({ to: "/reports" }) });
  };
  return (
    <section className="grid gap-4">
      <PageHeader
        back={back}
        title={d.name}
        description={d.description}
        actions={
          <>
            <HomePageButton page="Dashboard" dashboardId={d.id} />
            {d.canEdit && (
              <>
                <Button variant="outline" onClick={() => setEditing(true)}>
                  Edit
                </Button>
                <Button variant="destructive-outline" disabled={remove.isPending} onClick={() => void askToDelete()}>
                  Delete
                </Button>
              </>
            )}
          </>
        }
      />
      {remove.error && <ErrorMessage>{remove.error.message}</ErrorMessage>}
      {d.tiles.length === hidden && <EmptyState>{hidden === 0 ? "There are no reports on this dashboard yet." : "None of the reports on this dashboard are shared with you."}</EmptyState>}
      <div className="grid gap-4 md:grid-cols-2">{d.tiles.map((t) => t.report && <ReportCard key={t.reportId} report={t.report} {...(t.isWide && { className: "md:col-span-2" })} />)}</div>
      {hidden > 0 && hidden < d.tiles.length && (
        <p className="text-sm text-muted-foreground">
          {hidden === 1 ? "1 report isn't" : `${hidden} reports aren't`} shown, because {hidden === 1 ? "it was" : "they were"} deleted or {hidden === 1 ? "isn't" : "aren't"} shared with you.
        </p>
      )}
    </section>
  );
}
