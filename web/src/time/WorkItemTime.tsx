import { X } from "lucide-react";
import { useState, type FormEvent } from "react";
import { fieldErrors } from "@/api/problems";
import { useChangeWorkItemTime, useWorkItemTime } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { ErrorMessage } from "@/components/ui/states";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { formatDay } from "@/lib/dates";
import { formatDuration, parseDuration } from "./duration";
import { t } from "@/i18n/i18n";

function LogTime({ workItemId }: { workItemId: string }) {
  const change = useChangeWorkItemTime(workItemId);
  const [duration, setDuration] = useState("");
  const [day, setDay] = useState("");
  const [comment, setComment] = useState("");
  const [attempted, setAttempted] = useState(false);
  const errors = fieldErrors(change.error);
  const minutes = parseDuration(duration);
  const durationError = attempted && minutes === undefined ? t("Enter a time such as 45, 1h 30m or 1:30, up to 24 hours.") : errors.minutes;

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setAttempted(true);
    if (minutes === undefined) return;
    change.mutate(
      { log: { minutes, workedOn: day || null, comment: comment.trim() === "" ? null : comment } },
      {
        onSuccess: () => {
          setDuration("");
          setComment("");
          setAttempted(false);
        },
      },
    );
  };

  return (
    <form noValidate onSubmit={submit} className="grid gap-3" aria-label={t("Log time")}>
      <div className="grid gap-3 sm:grid-cols-2">
        <FormRow id="time-duration" label={t("Time spent")} message={durationError}>
          <Input id="time-duration" value={duration} placeholder="1h 30m" onChange={(e) => setDuration(e.target.value)} {...invalidProps("time-duration", durationError)} />
        </FormRow>
        <FormRow id="time-day" label={t("Day")} hint={t("Empty is today.")} message={errors.workedOn}>
          <Input id="time-day" type="date" value={day} onChange={(e) => setDay(e.target.value)} {...invalidProps("time-day", errors.workedOn)} />
        </FormRow>
      </div>
      <FormRow id="time-comment" label={t("What you did")} message={errors.comment}>
        <Input id="time-comment" value={comment} maxLength={500} onChange={(e) => setComment(e.target.value)} {...invalidProps("time-comment", errors.comment)} />
      </FormRow>
      <Button type="submit" size="sm" variant="outline" className="justify-self-start" disabled={change.isPending}>
        {change.isPending ? t("Saving…") : t("Log time")}
      </Button>
      {change.error && Object.keys(errors).length === 0 && <ErrorMessage>{change.error.message}</ErrorMessage>}
    </form>
  );
}

/** Time people spent on a ticket, for staff. Shows nothing to others. */
export function WorkItemTime({ workItemId }: { workItemId: string }) {
  const time = useWorkItemTime(workItemId);
  const remove = useChangeWorkItemTime(workItemId);
  if (!time.data || (!time.data.canLog && !time.data.entries?.length)) return null;
  const { canLog, entries, totalMinutes } = time.data;

  return (
    <Card className="grid gap-3">
      <div className="flex items-baseline justify-between gap-2">
        <CardTitle>{t("Time")}</CardTitle>
        {totalMinutes !== null && totalMinutes > 0 && <span className="text-sm font-medium tabular-nums">{formatDuration(totalMinutes)}</span>}
      </div>
      {entries && entries.length > 0 && (
        <ul className="grid max-h-64 gap-2 overflow-y-auto">
          {entries.map((e) => (
            <li key={e.id} className="flex items-start justify-between gap-2 text-sm">
              <div className="min-w-0">
                <span className="tabular-nums">{formatDuration(e.minutes)}</span>, {e.person.displayName}
                {e.comment && <p className="break-words">{e.comment}</p>}
                <p className="text-xs text-muted-foreground">{formatDay(e.workedOn)}</p>
              </div>
              {e.canRemove && (
                <Button size="sm" variant="ghost" disabled={remove.isPending} aria-label={t("Remove {time} on {day}", { time: formatDuration(e.minutes), day: formatDay(e.workedOn) })} onClick={() => remove.mutate({ remove: e.id })}>
                  <X aria-hidden="true" />
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      {remove.error && <ErrorMessage>{remove.error.message}</ErrorMessage>}
      {canLog && <LogTime workItemId={workItemId} />}
    </Card>
  );
}
