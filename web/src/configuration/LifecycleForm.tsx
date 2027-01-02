import { Workflow } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormSection } from "@/forms/FormSection";
import { useId, useState, type FormEvent } from "react";
import { useValueList, type Lifecycle, type SetLifecycle } from "@/api/configuration";
import { Button } from "@/components/ui/button";
import { Select } from "@/components/ui/input";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { buildLifecycle, lifecycleAdvice, lifecycleErrors, startable, toggleTransition, type Status, type Transitions } from "./lifecycleModel";
import { TransitionsTable } from "./TransitionsTable";
import { shipped, t } from "@/i18n/i18n";

interface Props {
  /** The lifecycle to start from: the type's own, or the inherited one it would replace. */
  initial: Lifecycle;
  lists: readonly { key: string; name: string }[];
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (lifecycle: SetLifecycle) => void;
  onCancel: () => void;
}

const none: readonly Status[] = [];

/** Edits a lifecycle: where its statuses come from, where records start, and which moves are allowed. */
export function LifecycleForm({ initial, lists, submitting, serverErrors, onSubmit, onCancel }: Props) {
  const id = useId();
  const [listKey, setListKey] = useState(initial.statusListKey);
  const [initialStatus, setInitialStatus] = useState(initial.initialStatus);
  const [transitions, setTransitions] = useState<Transitions>(initial.transitions);
  const [attempted, setAttempted] = useState(false);
  const other = useValueList(listKey === initial.statusListKey ? null : listKey);
  const statuses: readonly Status[] = listKey === initial.statusListKey ? initial.statuses : (other.data?.list.values ?? none);
  const loading = listKey !== initial.statusListKey && other.isPending;

  const errors = lifecycleErrors(listKey, statuses, initialStatus);
  const messages: Readonly<Record<string, string>> = attempted && Object.keys(errors).length > 0 ? errors : serverErrors;
  const listMessage = messages.statusListKey ?? other.error?.message ?? (loading ? undefined : errors.statusListKey);
  const usable = !loading && !other.error && !errors.statusListKey;
  const advice = usable ? lifecycleAdvice(statuses, initialStatus, transitions) : [];

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if (usable && Object.keys(errors).length === 0) onSubmit(buildLifecycle(listKey, statuses, initialStatus, transitions));
  };

  return (
    <form className="grid gap-4" noValidate onSubmit={submit} aria-label={t("Lifecycle")}>
      <div className="grid items-start gap-4 sm:grid-cols-2">
        <FormRow id={`${id}-list`} label={t("Statuses from")} required hint={t("A value list whose values each have a state. Make one under Admin → Value lists.")} message={listMessage}>
          <Select id={`${id}-list`} value={listKey} {...invalidProps(`${id}-list`, listMessage)} onChange={(e) => setListKey(e.target.value)}>
            {!lists.some((l) => l.key === listKey) && <option value={listKey}>{listKey}</option>}
            {lists.map((l) => (
              <option key={l.key} value={l.key}>
                {shipped(l.name)}
              </option>
            ))}
          </Select>
        </FormRow>
        {usable && (
          <FormRow id={`${id}-initial`} label={t("New records start as")} required message={messages.initialStatus}>
            <Select id={`${id}-initial`} value={initialStatus} {...invalidProps(`${id}-initial`, messages.initialStatus)} onChange={(e) => setInitialStatus(e.target.value)}>
              {!startable(statuses).some((s) => s.key === initialStatus) && <option value={initialStatus}>{t("Choose…")}</option>}
              {startable(statuses).map((s) => (
                <option key={s.key} value={s.key}>
                  {shipped(s.label)}
                </option>
              ))}
            </Select>
          </FormRow>
        )}
      </div>
      <p role="status" className="text-sm text-muted-foreground empty:hidden">{loading ? t("Loading…") : ""}</p>
      {usable && (
        <FormSection title={t("Allowed moves")} icon={Workflow}>
          <p className="text-xs text-muted-foreground">{t("Tick the statuses each status may move to. One with nothing ticked is final.")}</p>
          <TransitionsTable statuses={statuses} transitions={transitions} onChange={(from, to, allowed) => setTransitions((t) => toggleTransition(t, from, to, allowed))} />
          {messages.transitions && (
            <p role="alert" className="text-sm text-destructive">
              {messages.transitions}
            </p>
          )}
          <div role="status" className="grid gap-1 text-sm text-amber-800 empty:hidden dark:text-amber-200">
            {advice.map((a) => (
              <p key={a}>{a}</p>
            ))}
          </div>
        </FormSection>
      )}
      <FormActions>
        <Button type="submit" disabled={submitting || !usable}>
          {submitting ? t("Saving…") : t("Save lifecycle")}
        </Button>
        <Button variant="outline" onClick={onCancel}>
          {t("Cancel")}
        </Button>
      </FormActions>
    </form>
  );
}
