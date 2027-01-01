import { useId } from "react";
import type { Recurrence } from "@/api/queries";
import { Input, Select } from "@/components/ui/input";
import { FieldError } from "@/forms/FieldError";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { zoneSuggestions } from "@/lib/timeZones";
import { weekdays, weeks, withUnit, type Weekday } from "./recurringModel";

interface Props {
  value: Recurrence;
  errors: Readonly<Record<string, string>>;
  onChange: (value: Recurrence) => void;
}

/** How often, on which days and at what time. */
export function RecurrenceInput({ value, errors, onChange }: Props) {
  const id = useId();
  const set = (change: Partial<Recurrence>) => onChange({ ...value, ...change });
  const error = (field: string) => errors[`recurrence.${field}`];
  const byWeekday = value.weekOfMonth !== null && value.weekOfMonth !== undefined;
  const toggle = (day: Weekday, on: boolean) => set({ weekdays: weekdays.filter((d) => (d === day ? on : value.weekdays?.includes(d))) });

  return (
    <div className="grid gap-4">
      <div className="grid gap-4 sm:grid-cols-3">
        <FormRow id={`${id}-every`} label="Every" message={error("every")}>
          <Input id={`${id}-every`} type="number" min={1} max={99} value={value.every || ""} onChange={(e) => set({ every: Number(e.target.value) })} {...invalidProps(`${id}-every`, error("every"))} />
        </FormRow>
        <FormRow id={`${id}-unit`} label="Unit" message={error("unit")}>
          <Select id={`${id}-unit`} value={value.unit} onChange={(e) => onChange(withUnit(value, e.target.value as Recurrence["unit"]))}>
            <option value="Day">{value.every === 1 ? "Day" : "Days"}</option>
            <option value="Week">{value.every === 1 ? "Week" : "Weeks"}</option>
            <option value="Month">{value.every === 1 ? "Month" : "Months"}</option>
          </Select>
        </FormRow>
        <FormRow id={`${id}-time`} label="At" message={error("time")}>
          <Input id={`${id}-time`} type="time" value={value.time} onChange={(e) => set({ time: e.target.value })} {...invalidProps(`${id}-time`, error("time"))} />
        </FormRow>
      </div>

      {value.unit === "Week" && (
        <fieldset className="grid gap-2" aria-describedby={error("weekdays") ? `${id}-weekdays-error` : undefined}>
          <legend className="mb-1.5 text-sm font-semibold text-label">On</legend>
          <div className="flex flex-wrap gap-x-4 gap-y-2">
            {weekdays.map((day) => (
              <label key={day} className="flex items-center gap-2 text-sm">
                <input type="checkbox" checked={value.weekdays?.includes(day) ?? false} onChange={(e) => toggle(day, e.target.checked)} />
                {day}
              </label>
            ))}
          </div>
          <FieldError id={`${id}-weekdays`} message={error("weekdays")} />
        </fieldset>
      )}

      {value.unit === "Month" && (
        <div className="grid gap-4 sm:grid-cols-3">
          <FormRow id={`${id}-by`} label="On">
            <Select
              id={`${id}-by`}
              value={byWeekday ? "weekday" : "day"}
              onChange={(e) => set(e.target.value === "day" ? { dayOfMonth: 1, weekOfMonth: null, weekdays: [] } : { dayOfMonth: null, weekOfMonth: 1, weekdays: ["Monday"] })}
            >
              <option value="day">A day of the month</option>
              <option value="weekday">A weekday of the month</option>
            </Select>
          </FormRow>
          {byWeekday ? (
            <>
              <FormRow id={`${id}-week`} label="Which" message={error("weekOfMonth")}>
                <Select id={`${id}-week`} value={value.weekOfMonth ?? 1} onChange={(e) => set({ weekOfMonth: Number(e.target.value) })}>
                  {weeks.map((w) => (
                    <option key={w.value} value={w.value}>
                      The {w.label}
                    </option>
                  ))}
                </Select>
              </FormRow>
              <FormRow id={`${id}-weekday`} label="Weekday" message={error("weekdays")}>
                <Select id={`${id}-weekday`} value={value.weekdays?.[0] ?? "Monday"} onChange={(e) => set({ weekdays: [e.target.value as Weekday] })}>
                  {weekdays.map((day) => (
                    <option key={day}>{day}</option>
                  ))}
                </Select>
              </FormRow>
            </>
          ) : (
            <FormRow id={`${id}-day`} label="Day" hint="Shorter months use their last day." message={error("dayOfMonth")}>
              <Input id={`${id}-day`} type="number" min={1} max={31} value={value.dayOfMonth || ""} onChange={(e) => set({ dayOfMonth: Number(e.target.value) })} {...invalidProps(`${id}-day`, error("dayOfMonth"))} />
            </FormRow>
          )}
        </div>
      )}

      <div className="grid gap-4 sm:grid-cols-3">
        <FormRow id={`${id}-zone`} label="Time zone" message={error("timeZone")}>
          <Input id={`${id}-zone`} list={`${id}-zones`} value={value.timeZone} onChange={(e) => set({ timeZone: e.target.value })} {...invalidProps(`${id}-zone`, error("timeZone"))} />
          <datalist id={`${id}-zones`}>
            {zoneSuggestions().map((zone) => (
              <option key={zone} value={zone} />
            ))}
          </datalist>
        </FormRow>
        <FormRow id={`${id}-from`} label="First day" message={error("startsOn")}>
          <Input id={`${id}-from`} type="date" required value={value.startsOn} onChange={(e) => e.target.value !== "" && set({ startsOn: e.target.value })} {...invalidProps(`${id}-from`, error("startsOn"))} />
        </FormRow>
        <FormRow id={`${id}-until`} label="Last day" hint="Empty goes on." message={error("endsOn")}>
          <Input id={`${id}-until`} type="date" value={value.endsOn ?? ""} onChange={(e) => set({ endsOn: e.target.value || null })} {...invalidProps(`${id}-until`, error("endsOn"))} />
        </FormRow>
      </div>
    </div>
  );
}
