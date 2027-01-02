import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { useState } from "react";
import { fieldErrors } from "@/api/problems";
import {
  useCiCommand,
  useCiCommands,
  useDeleteCiCommand,
  useDeleteWorkItemCommand,
  useSaveCiCommand,
  useSaveWorkItemCommand,
  useTypes,
  useWorkItemCommand,
  useWorkItemCommandRoles,
  useWorkItemCommands,
  type CiCommand,
  type NoteVisibility,
  type WorkItemCommand,
} from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { isValidActionKey, parseCiPatch, parsePatch, workItemCommandError, workItemCommandLimits } from "@/workItemCommands/workItemCommandModel";
import { PatchBuilder } from "@/workItemCommands/PatchBuilder";
import { ciCommandPatch, commandPatch } from "@/workItemCommands/patchRows";
import { PatchSummary } from "@/workItemCommands/PatchSummary";
import { HelpLink } from "@/help/HelpLink";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Terminal } from "lucide-react";
import { locale, shipped, t } from "@/i18n/i18n";

/** Commands for work items and for configuration items are kept apart, so a key alone doesn't tell which one is meant. */
type Family = "WorkItem" | "ConfigurationItem";

const familyLabels: Readonly<Record<Family, string>> = { WorkItem: t("Work items"), ConfigurationItem: t("Configuration items") };
const families: readonly Family[] = ["WorkItem", "ConfigurationItem"];

/** Tick boxes for the roles a command is limited to. Roles that no longer exist stay listed, so they can be unticked. */
function RolesField({ value, onChange }: { value: string[]; onChange: (roles: string[]) => void }) {
  const roles = useWorkItemCommandRoles();
  const known = roles.data ?? [];
  const missing = roles.data ? value.filter((key) => !known.some((r) => r.key === key)) : [];
  const choices = [...known.map((r) => ({ key: r.key, label: shipped(r.name) })), ...missing.map((key) => ({ key, label: t("{key} (no longer exists)", { key }) }))];
  return (
    <fieldset className="grid gap-1.5 text-sm">
      <legend className="mb-1.5 font-semibold text-label">{t("Roles")}</legend>
      <p className="text-xs text-muted-foreground">
        {value.length === 0 ? t("Everyone who can edit the item can run it. Tick roles to limit it to them.") : t("Only people with a ticked role see it and can run it.")}{" "}
        {t("Roles limit the command, not the edit: someone who can change an item can still make the same change by hand.")}
      </p>
      {roles.isPending && <Loading />}
      {roles.isError && <ErrorMessage onRetry={() => void roles.refetch()}>{roles.error.message}</ErrorMessage>}
      <div className="flex flex-wrap gap-x-4 gap-y-1.5">
        {choices.map((r) => (
          <label key={r.key} className="flex items-center gap-2">
            <input type="checkbox" checked={value.includes(r.key)} onChange={(e) => onChange(e.target.checked ? [...value, r.key] : value.filter((k) => k !== r.key))} />
            {r.label}
          </label>
        ))}
      </div>
    </fieldset>
  );
}

type FormProps = { family?: Family; initial?: CiCommand & Partial<Pick<WorkItemCommand, "noteTemplate" | "noteVisibility">>; etag?: string; onDone: () => void };

function CommandForm({ family: fixedFamily, initial, etag: shownEtag, onDone }: FormProps) {
  // The version the form's values came from, fixed when it opens: a refetch mustn't pair old values with a newer
  // ETag, or saving would silently overwrite someone else's change instead of failing with 412.
  const [etag] = useState(shownEtag);
  const types = useTypes().data ?? [];
  const saveWorkItem = useSaveWorkItemCommand();
  const saveCi = useSaveCiCommand();
  const [key, setKey] = useState(initial?.key ?? "");
  const [name, setName] = useState(initial?.name ?? "");
  const [typeKey, setTypeKey] = useState(initial?.typeKey ?? "incident");
  const [patchText, setPatchText] = useState(initial ? JSON.stringify(initial.patch, null, 2) : "{}");
  // A field added in the builder that has no value yet.
  const [incomplete, setIncomplete] = useState<string | null>(null);
  const [order, setOrder] = useState(initial?.order ?? 0);
  const [isActive, setIsActive] = useState(initial?.isActive ?? true);
  const [noteTemplate, setNoteTemplate] = useState(initial?.noteTemplate ?? "");
  const [noteVisibility, setNoteVisibility] = useState<NoteVisibility>(initial?.noteVisibility ?? "Internal");
  const [roles, setRoles] = useState<string[]>(initial?.roles ?? []);
  const [problem, setProblem] = useState<string | null>(null);
  // A saved command stays with its family; a new one follows the type chosen.
  const family = fixedFamily ?? (types.find((t) => t.key === typeKey)?.family === "ConfigurationItem" ? "ConfigurationItem" : "WorkItem");
  const isCi = family === "ConfigurationItem";
  const save = isCi ? saveCi : saveWorkItem;
  const server = fieldErrors(save.error);
  const message = problem ?? (save.isError ? (server.patch ?? server.key ?? server.typeKey ?? server.name ?? server.noteTemplate ?? server.roles ?? workItemCommandError(save.error)) : null);

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const note = isCi ? "" : noteTemplate.trim();
    if (note.length > workItemCommandLimits.note) return setProblem(t("The note can be at most {max} characters.", { max: workItemCommandLimits.note.toLocaleString(locale()) }));
    if (incomplete !== null) return setProblem(t("Choose a value for {field}, or remove it.", { field: incomplete }));
    const parsed = isCi ? parseCiPatch(patchText) : parsePatch(patchText, { hasNote: note !== "" });
    if ("error" in parsed) return setProblem(parsed.error);
    if (!initial && !isValidActionKey(key)) return setProblem(t("The key must be 2 to 63 lowercase letters, digits and underscores, starting with a letter."));
    if (name.trim() === "") return setProblem(t("A name is required."));
    setProblem(null);
    const request = { key, name: name.trim(), typeKey, patch: parsed.patch, order, isActive, roles };
    const existing = initial ? { etag } : undefined;
    if (isCi) saveCi.mutate({ request, existing }, { onSuccess: onDone });
    else saveWorkItem.mutate({ request: { ...request, noteTemplate: note === "" ? null : note, noteVisibility }, existing }, { onSuccess: onDone });
  };

  return (
    <form onSubmit={submit} className="grid gap-3" aria-label={initial ? t("Edit {name}", { name: initial.name }) : t("New command")}>
      <div className="flex flex-wrap gap-3">
        {!initial && (
          <label className="grid gap-1.5 text-sm font-semibold text-label">
            {t("Key")}
            <Input value={key} onChange={(e) => setKey(e.target.value)} maxLength={63} />
          </label>
        )}
        <label className="grid gap-1.5 text-sm font-semibold text-label">
          {t("Name")}
          <Input value={name} onChange={(e) => setName(e.target.value)} maxLength={workItemCommandLimits.name} />
        </label>
        <label className="grid gap-1.5 text-sm font-semibold text-label">
          {t("Type")}
          <Select value={typeKey} onChange={(e) => setTypeKey(e.target.value)}>
            {families
              .filter((f) => fixedFamily === undefined || f === fixedFamily)
              .map((f) => (
                <optgroup key={f} label={familyLabels[f]}>
                  {types
                    .filter((t) => t.family === f)
                    .map((t) => (
                      <option key={t.key} value={t.key}>
                        {shipped(t.name)}
                      </option>
                    ))}
                </optgroup>
              ))}
          </Select>
        </label>
        <label className="grid gap-1.5 text-sm font-semibold text-label">
          {t("Order|sequence")}
          <Input className="w-24" type="number" min={0} max={10000} value={order} onChange={(e) => setOrder(Number(e.target.value))} />
        </label>
        <label className="flex items-center gap-2 self-end pb-2 text-sm">
          <input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />
          {t("Active")}
        </label>
      </div>
      <PatchBuilder
        dialect={isCi ? ciCommandPatch : commandPatch}
        typeKey={typeKey}
        text={patchText}
        onChange={(text, waiting) => {
          setPatchText(text);
          setIncomplete(waiting);
        }}
      />
      {!isCi && (
        <div className="flex flex-wrap gap-3">
          <label className="grid min-w-72 flex-1 gap-1.5 text-sm">
            {t("Note (optional)")}
            <Textarea
              className="min-h-20"
              value={noteTemplate}
              onChange={(e) => setNoteTemplate(e.target.value)}
              maxLength={workItemCommandLimits.note}
              placeholder={t("Waiting on the vendor; next update by Friday.")}
            />
            <span className="text-xs text-muted-foreground">
              {t("Offered when someone runs the command; they can edit or clear it. It's posted as their note, so they need permission to add notes (and, for internal notes, to read them).")}
            </span>
          </label>
          <label className="grid h-fit gap-1.5 text-sm">
            {t("Note visibility")}
            <Select value={noteVisibility} onChange={(e) => setNoteVisibility(e.target.value as NoteVisibility)}>
              <option value="Internal">{t("Internal")}</option>
              <option value="Public">{t("Public (the requester sees it)")}</option>
            </Select>
          </label>
        </div>
      )}
      <RolesField value={roles} onChange={setRoles} />
      {message && (
        <FormAlert>
          {message}
        </FormAlert>
      )}
      <FormActions>
        <Button type="submit" disabled={save.isPending}>
          {save.isPending ? t("Saving…") : t("Save")}
        </Button>
        <Button type="button" variant="outline" onClick={onDone}>
          {t("Cancel")}
        </Button>
      </FormActions>
    </form>
  );
}

interface EditProps {
  actionKey: string;
  onDone: () => void;
}

/** Loads the command with its ETag so the edit or delete applies to the version shown. */
function EditWorkItemCommand(props: EditProps) {
  return <EditCommand {...props} family="WorkItem" action={useWorkItemCommand(props.actionKey)} remove={useDeleteWorkItemCommand()} />;
}

function EditCiCommand(props: EditProps) {
  return <EditCommand {...props} family="ConfigurationItem" action={useCiCommand(props.actionKey)} remove={useDeleteCiCommand()} />;
}

type EditCommandProps = EditProps & {
  family: Family;
  action: ReturnType<typeof useWorkItemCommand> | ReturnType<typeof useCiCommand>;
  remove: ReturnType<typeof useDeleteWorkItemCommand>;
};

function EditCommand({ actionKey, onDone, family, action, remove }: EditCommandProps) {
  if (action.isPending) return <Loading />;
  if (action.isError) return <p role="alert">{action.error.message}</p>;
  return (
    <div className="grid gap-3">
      <CommandForm family={family} initial={action.data.action} etag={action.data.etag} onDone={onDone} />
      <div>
        <Button variant="outline" disabled={remove.isPending} onClick={() => remove.mutate({ key: actionKey, etag: action.data.etag }, { onSuccess: onDone })}>
          {t("Delete")}
        </Button>
        {remove.isError && (
          <p role="alert" className="mt-2 text-sm text-destructive">
            {workItemCommandError(remove.error)}
          </p>
        )}
      </div>
    </div>
  );
}

/** Configuration Admins' list of one-click edits shown on work items and configuration items. */
export function CommandsPage() {
  const workItemCommands = useWorkItemCommands();
  const ciCommands = useCiCommands();
  const types = useTypes().data ?? [];
  const typeNames = new Map(types.map((t) => [t.key, shipped(t.name)]));
  const roles = useWorkItemCommandRoles();
  const roleNames = new Map(roles.data?.map((r) => [r.key, shipped(r.name)]));
  const [editing, setEditing] = useState<{ family: Family; key: string } | "new" | null>(null);
  const done = () => setEditing(null);
  const lists = [
    { family: "WorkItem" as const, query: workItemCommands },
    { family: "ConfigurationItem" as const, query: ciCommands },
  ];

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <div>
          <PageTitle>{t("Commands")} <HelpLink topic="commands" /></PageTitle>
          <p className="text-sm text-muted-foreground">
            {t("One-click edits on work items or configuration items of a type and the types derived from it. They're applied as the person clicking, so they never let anyone change more than they could by editing.")}
          </p>
        </div>
        {editing === null && <Button className="shrink-0" onClick={() => setEditing("new")}>{t("New command")}</Button>}
      </div>
      {editing !== null && (
        <Card>
          {editing === "new" ? (
            <CommandForm onDone={done} />
          ) : editing.family === "WorkItem" ? (
            <EditWorkItemCommand key={editing.key} actionKey={editing.key} onDone={done} />
          ) : (
            <EditCiCommand key={editing.key} actionKey={editing.key} onDone={done} />
          )}
        </Card>
      )}
      {lists.map(({ family, query }) => (
        <section key={family} aria-labelledby={`commands-${family}`} className="grid gap-2">
          <CardTitle id={`commands-${family}`}>
            {familyLabels[family]}
          </CardTitle>
          {query.isPending ? (
            <Loading />
          ) : query.isError ? (
            <ErrorMessage>{query.error.message}</ErrorMessage>
          ) : query.data.length === 0 ? (
            <EmptyState icon={Terminal}>{t("No commands yet.")}</EmptyState>
          ) : (
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>{t("Name")}</TableHead>
                  <TableHead>{t("Type")}</TableHead>
                  <TableHead>{t("Sets")}</TableHead>
                  <TableHead>{t("Roles")}</TableHead>
                  <TableHead>{t("Order|sequence")}</TableHead>
                  <TableHead><span className="sr-only">{t("Actions")}</span></TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {query.data.map((a) => (
                  <TableRow key={a.key}>
                    <TableCell>
                      <span className="font-medium">{a.name}</span> {!a.isActive && <Badge>{t("Inactive")}</Badge>}
                    </TableCell>
                    <TableCell>{typeNames.get(a.typeKey) ?? a.typeKey}</TableCell>
                    <TableCell className="max-w-md truncate"><PatchSummary typeKey={a.typeKey} patch={a.patch} /></TableCell>
                    <TableCell>{a.roles.length === 0 ? t("Everyone") : a.roles.map((r) => roleNames.get(r) ?? r).join(", ")}</TableCell>
                    <TableCell>{a.order}</TableCell>
                    <TableCell>
                      <Button variant="outline" size="sm" disabled={editing !== null} onClick={() => setEditing({ family, key: a.key })} aria-label={t("Edit {name}", { name: a.name })}>
                        {t("Edit")}
                      </Button>
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          )}
        </section>
      ))}
    </section>
  );
}
