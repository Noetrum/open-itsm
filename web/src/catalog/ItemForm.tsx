import { CircleHelp, FileText, ListChecks, Workflow } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FormSection } from "@/forms/FormSection";
import { useId, useState, type FormEvent } from "react";
import type { CatalogItem, SaveCatalogItem } from "@/api/catalog";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { FormRow } from "@/forms/FormRow";
import { iconFor, iconLabel, iconNames } from "./catalogModel";
import { buildItem, describePath, itemLimits, moveRow, newQuestion, newTask, removeQuestion, toInput, type ItemInput } from "./itemModel";
import { QuestionEditor, type Choice } from "./QuestionEditor";
import { TaskEditor } from "./TaskEditor";
import { t } from "@/i18n/i18n";

interface Props {
  initial?: CatalogItem;
  categories: readonly Choice[];
  /** Service request types. */
  types: readonly Choice[];
  /** Groups by id. */
  groups: readonly Choice[];
  policies: readonly Choice[];
  lists: readonly Choice[];
  /** Whether the caller may change or remove an existing item's approval policy (approvals.manage). */
  canManageApprovals: boolean;
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (key: string, item: SaveCatalogItem) => void;
}

/** Choices plus the current value when it isn't among them, such as a category since deactivated. */
function Options({ choices, current }: { choices: readonly Choice[]; current: string }) {
  return (
    <>
      {current !== "" && !choices.some((c) => c.key === current) && <option value={current}>{t("{name} (inactive)", { name: current })}</option>}
      {choices.map((c) => (
        <option key={c.key} value={c.key}>
          {c.label}
        </option>
      ))}
    </>
  );
}

export function ItemForm({ initial, categories, types, groups, policies, lists, canManageApprovals, submitting, serverErrors, onSubmit }: Props) {
  const id = useId();
  const [input, setInput] = useState<ItemInput>(() => toInput(initial));
  const [attempted, setAttempted] = useState(false);
  const set = (change: Partial<ItemInput>) => setInput({ ...input, ...change });
  const built = buildItem(input);
  const localError = attempted && "error" in built ? built.error : undefined;
  const serverMessages = Object.entries(serverErrors);
  const policyLocked = Boolean(initial?.approvalPolicyKey) && !canManageApprovals;

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if ("item" in built) onSubmit(built.key, built.item);
  };

  return (
    <form className="grid gap-5" onSubmit={submit} noValidate>
      <FormSection title={t("Basics")} icon={FileText} className="sm:grid-cols-2">
        <FormRow id={`${id}-name`} label={t("Name")} required hint={t("Also the title of requests for it.")}>
          <Input id={`${id}-name`} value={input.name} maxLength={itemLimits.name} placeholder={t("New laptop")} onChange={(e) => set({ name: e.target.value })} />
        </FormRow>
        <FormRow id={`${id}-key`} label={t("Key")} required hint={t("It can't change later.")}>
          <Input id={`${id}-key`} value={input.key} disabled={initial !== undefined} placeholder="new_laptop" className="font-mono" onChange={(e) => set({ key: e.target.value })} />
        </FormRow>
        <div className="sm:col-span-2">
          <FormRow id={`${id}-summary`} label={t("Summary")} hint={t("One line on the catalog card.")}>
            <Input id={`${id}-summary`} value={input.summary} maxLength={itemLimits.summary} onChange={(e) => set({ summary: e.target.value })} />
          </FormRow>
        </div>
        <div className="sm:col-span-2">
          <FormRow id={`${id}-description`} label={t("Description")} hint={t("Shown above the questions. Plain text.")}>
            <Textarea id={`${id}-description`} value={input.description} maxLength={itemLimits.description} onChange={(e) => set({ description: e.target.value })} />
          </FormRow>
        </div>
        <FormRow id={`${id}-category`} label={t("Category")}>
          <Select id={`${id}-category`} value={input.category} onChange={(e) => set({ category: e.target.value })}>
            <option value="">{t("None")}</option>
            <Options choices={categories} current={input.category} />
          </Select>
        </FormRow>
        <FormRow id={`${id}-icon`} label={t("Icon")}>
          <Select id={`${id}-icon`} value={input.icon} onChange={(e) => set({ icon: e.target.value })}>
            <option value="">{iconFor(null)} {t("Default")}</option>
            {input.icon !== "" && !iconNames.includes(input.icon) && <option value={input.icon}>{input.icon}</option>}
            {iconNames.map((name) => (
              <option key={name} value={name}>
                {iconFor(name)} {iconLabel(name)}
              </option>
            ))}
          </Select>
        </FormRow>
      </FormSection>

      <FormSection title={t("What happens when it's requested")} icon={Workflow} className="sm:grid-cols-2">
        <FormRow
          id={`${id}-policy`}
          label={t("Approval")}
          hint={policyLocked ? t("Changing this needs the approvals.manage permission.") : t("Asked for when it's requested; work can't start until it's given.")}
        >
          <Select id={`${id}-policy`} value={input.approvalPolicyKey} disabled={policyLocked} onChange={(e) => set({ approvalPolicyKey: e.target.value })}>
            <option value="">{t("Not needed")}</option>
            <Options choices={policies} current={input.approvalPolicyKey} />
          </Select>
        </FormRow>
        <FormRow id={`${id}-group`} label={t("Assignment group")} hint={t("The team that handles requests for it.")}>
          <Select id={`${id}-group`} value={input.assignmentGroupId} onChange={(e) => set({ assignmentGroupId: e.target.value })}>
            <option value="">{t("None|group")}</option>
            <Options choices={groups} current={input.assignmentGroupId} />
          </Select>
        </FormRow>
        <FormRow id={`${id}-type`} label={t("Created as")}>
          <Select id={`${id}-type`} value={input.typeKey} onChange={(e) => set({ typeKey: e.target.value })}>
            <Options choices={types} current={input.typeKey} />
          </Select>
        </FormRow>
        <FormRow id={`${id}-priority`} label={t("Priority")}>
          <Select id={`${id}-priority`} value={input.priority} onChange={(e) => set({ priority: Number(e.target.value) })}>
            {[1, 2, 3, 4, 5].map((p) => (
              <option key={p} value={p}>
                P{p}
              </option>
            ))}
          </Select>
        </FormRow>
        <label className="flex items-center gap-2 text-sm sm:col-span-2">
          <input type="checkbox" checked={input.requiresJustification} onChange={(e) => set({ requiresJustification: e.target.checked })} />
          {t("The requester has to say why they need it")}
        </label>
      </FormSection>

      <FormSection title={t("Questions")} icon={CircleHelp}>
        <p className="text-xs text-muted-foreground">{t("Asked in this order. Requests already made keep the questions and answers they were submitted with.")}</p>
        <ol className="grid gap-3 empty:hidden">
          {input.questions.map((row, index) => (
            <QuestionEditor
              key={row.id}
              row={row}
              index={index}
              count={input.questions.length}
              above={input.questions.slice(0, index)}
              lists={lists}
              onChange={(next) => set({ questions: input.questions.map((q) => (q.id === row.id ? next : q)) })}
              onMove={(delta) => set({ questions: moveRow(input.questions, index, delta) })}
              onRemove={() => set({ questions: removeQuestion(input.questions, row.id) })}
            />
          ))}
        </ol>
        <div>
          <Button type="button" variant="outline" size="sm" disabled={input.questions.length >= itemLimits.questions} onClick={() => set({ questions: [...input.questions, newQuestion(input.questions)] })}>
            {t("Add question")}
          </Button>
        </div>
      </FormSection>

      <FormSection title={t("Tasks")} icon={ListChecks}>
        <p className="text-xs text-muted-foreground">
          {t("The work each request takes, one task at a time: the first opens when the request is approved (or right away if it needs no approval), the next when the one before it is done. The requester can read them.")}
        </p>
        <ol className="grid gap-3 empty:hidden">
          {input.tasks.map((row, index) => (
            <TaskEditor
              key={row.id}
              row={row}
              index={index}
              count={input.tasks.length}
              groups={groups}
              onChange={(next) => set({ tasks: input.tasks.map((t) => (t.id === row.id ? next : t)) })}
              onMove={(delta) => set({ tasks: moveRow(input.tasks, index, delta) })}
              onRemove={() => set({ tasks: input.tasks.filter((t) => t.id !== row.id) })}
            />
          ))}
        </ol>
        <div>
          <Button type="button" variant="outline" size="sm" disabled={input.tasks.length >= itemLimits.tasks} onClick={() => set({ tasks: [...input.tasks, newTask(input.tasks)] })}>
            {t("Add task")}
          </Button>
        </div>
      </FormSection>

      <div className="flex flex-wrap items-end gap-6">
        <div className="w-32">
          <FormRow id={`${id}-order`} label={t("Position")}>
            <Input id={`${id}-order`} type="number" min={0} max={10000} value={input.order} onChange={(e) => set({ order: Number(e.target.value) })} />
          </FormRow>
        </div>
        <label className="flex items-center gap-2 pb-2 text-sm">
          <input type="checkbox" checked={input.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
          {t("Offered in the portal")}
        </label>
      </div>

      {(localError || serverMessages.length > 0) && (
        <FormAlert>
          {localError && <p>{localError}</p>}
          {serverMessages.map(([path, message]) => (
            <p key={path}>
              {describePath(path)}
              {message}
            </p>
          ))}
        </FormAlert>
      )}

      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? t("Saving…") : initial ? t("Save item") : t("Create item")}
        </Button>
      </FormActions>
    </form>
  );
}
