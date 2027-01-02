import { weekdayName } from "@/lib/dates";
import { CalendarDays, Clock, FileText } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FormSection } from "@/forms/FormSection";
import { useId, useState, type FormEvent } from "react";
import type { Schemas } from "@/api/client";
import type { SlaCalendar, SlaCalendarRequest } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { zoneSuggestions } from "@/lib/timeZones";
import { buildCalendarRequest, days, officeHours, type HolidayRow, type HoursRow } from "./slaModel";
import { t } from "@/i18n/i18n";

interface Props {
  initial?: SlaCalendar;
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (request: SlaCalendarRequest) => void;
}

export function CalendarForm({ initial, submitting, serverErrors, onSubmit }: Props) {
  const id = useId();
  const [key, setKey] = useState(initial?.key ?? "");
  const [name, setName] = useState(initial?.name ?? "");
  const [description, setDescription] = useState(initial?.description ?? "");
  const [timeZone, setTimeZone] = useState(initial?.timeZone ?? "UTC");
  const [alwaysOpen, setAlwaysOpen] = useState(initial?.alwaysOpen ?? false);
  const [hours, setHours] = useState<HoursRow[]>(() => (initial ? initial.hours.map((h) => ({ ...h })) : officeHours));
  const [holidays, setHolidays] = useState<HolidayRow[]>(() => (initial?.holidays ?? []).map((h) => ({ date: h.date, name: h.name ?? "" })));
  const [attempted, setAttempted] = useState(false);

  const built = buildCalendarRequest({ key, name, description, timeZone, alwaysOpen, hours, holidays });
  const localError = attempted && "error" in built ? built.error : undefined;
  const serverMessages = Object.entries(serverErrors);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if ("request" in built) onSubmit(built.request);
  };

  const updateHours = (index: number, change: Partial<HoursRow>) => setHours((rows) => rows.map((row, i) => (i === index ? { ...row, ...change } : row)));
  const updateHoliday = (index: number, change: Partial<HolidayRow>) =>
    setHolidays((rows) => rows.map((row, i) => (i === index ? { ...row, ...change } : row)));

  return (
    <form className="grid gap-4" onSubmit={submit} noValidate>
      <FormSection title={t("Basics")} icon={FileText} className="sm:grid-cols-2">
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-key`}>{t("Key")}</Label>
          <Input id={`${id}-key`} value={key} disabled={initial !== undefined} onChange={(e) => setKey(e.target.value)} placeholder="uk_office" />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-name`}>{t("Name")}</Label>
          <Input id={`${id}-name`} value={name} onChange={(e) => setName(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-zone`}>{t("Time zone")}</Label>
          <Input id={`${id}-zone`} list={`${id}-zones`} value={timeZone} onChange={(e) => setTimeZone(e.target.value)} placeholder="Europe/London" />
          <datalist id={`${id}-zones`}>
            {zoneSuggestions().map((zone) => (
              <option key={zone} value={zone} />
            ))}
          </datalist>
        </div>
        <label className="flex items-center gap-2 self-end text-sm">
          <input type="checkbox" checked={alwaysOpen} onChange={(e) => setAlwaysOpen(e.target.checked)} />
          {t("24x7 (every minute counts, no holidays)")}
        </label>
        <div className="grid gap-1.5 sm:col-span-2">
          <Label htmlFor={`${id}-description`}>{t("Description")}</Label>
          <Textarea id={`${id}-description`} className="min-h-16" value={description} onChange={(e) => setDescription(e.target.value)} />
        </div>
      </FormSection>

      {!alwaysOpen && (
        <>
          <FormSection title={t("Working hours")} icon={Clock}>
            <p className="text-xs text-muted-foreground">{t("Local times, HH:mm; 24:00 is the end of the day. Split overnight hours into two rows.")}</p>
            {hours.map((row, i) => (
              <div key={i} className="flex flex-wrap items-center gap-2">
                <Select aria-label={t("Day {n}", { n: i + 1 })} className="w-40" value={row.day} onChange={(e) => updateHours(i, { day: e.target.value as Schemas["DayOfWeek"] })}>
                  {days.map((day) => (
                    <option key={day} value={day}>
                      {weekdayName(day)}
                    </option>
                  ))}
                </Select>
                <Input aria-label={t("Start {n}", { n: i + 1 })} className="w-24" value={row.start} onChange={(e) => updateHours(i, { start: e.target.value })} placeholder="09:00" />
                <span className="text-sm text-muted-foreground">{t("to|times")}</span>
                <Input aria-label={t("End {n}", { n: i + 1 })} className="w-24" value={row.end} onChange={(e) => updateHours(i, { end: e.target.value })} placeholder="17:00" />
                <Button variant="ghost" size="sm" onClick={() => setHours((rows) => rows.filter((_, j) => j !== i))}>
                  {t("Remove")}
                </Button>
              </div>
            ))}
            <div className="flex flex-wrap gap-2">
              <Button variant="outline" size="sm" onClick={() => setHours((rows) => [...rows, { day: "Monday", start: "09:00", end: "17:00" }])}>
                {t("Add hours")}
              </Button>
              <Button variant="outline" size="sm" onClick={() => setHours(officeHours)}>
                {t("Monday to Friday, 09:00-17:00")}
              </Button>
            </div>
          </FormSection>

          <FormSection title={t("Holidays")} icon={CalendarDays}>
            {holidays.map((row, i) => (
              <div key={i} className="flex flex-wrap items-center gap-2">
                <Input aria-label={t("Holiday date {n}", { n: i + 1 })} type="date" className="w-44" value={row.date} onChange={(e) => updateHoliday(i, { date: e.target.value })} />
                <Input aria-label={t("Holiday name {n}", { n: i + 1 })} className="w-64" value={row.name} onChange={(e) => updateHoliday(i, { name: e.target.value })} placeholder={t("New Year's Day")} />
                <Button variant="ghost" size="sm" onClick={() => setHolidays((rows) => rows.filter((_, j) => j !== i))}>
                  {t("Remove")}
                </Button>
              </div>
            ))}
            <div>
              <Button variant="outline" size="sm" onClick={() => setHolidays((rows) => [...rows, { date: "", name: "" }])}>
                {t("Add holiday")}
              </Button>
            </div>
          </FormSection>
        </>
      )}

      {(localError || serverMessages.length > 0) && (
        <FormAlert>
          {localError && <p>{localError}</p>}
          {serverMessages.map(([path, message]) => (
            <p key={path}>
              {path ? `${path}: ` : ""}
              {message}
            </p>
          ))}
        </FormAlert>
      )}

      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? t("Saving…") : initial ? t("Save calendar") : t("Create calendar")}
        </Button>
      </FormActions>
    </form>
  );
}
