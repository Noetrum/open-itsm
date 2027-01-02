import { Filter } from "lucide-react";
import { FormSection } from "@/forms/FormSection";
import { useTypes, type ReportDefinition } from "@/api/queries";
import { Select } from "@/components/ui/input";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { FormRow } from "@/forms/FormRow";
import { FilterEditor } from "@/search/FilterEditor";
import { lastDays } from "./reportModel";
import { t } from "@/i18n/i18n";
import { fieldsFor, fits, formsFor, intervalLabels, intervals, measures, periods, settle, type Interval, type Measure } from "./savedReportModel";

interface DefinitionInputProps {
  value: ReportDefinition;
  errors: Record<string, string>;
  onChange: (definition: ReportDefinition) => void;
  /** What still stops the filter from being one, if anything. */
  onFilterProblem: (problem: string | null) => void;
}

const overTime = "over time: ";

/** What a report counts, which tickets, and how it's shown. Choices that can't go together aren't offered. */
export function DefinitionInput({ value, errors, onChange, onFilterProblem }: DefinitionInputProps) {
  const types = useTypes();
  const change = (part: Partial<ReportDefinition>) => onChange(settle({ ...value, ...part }));
  const fields = fieldsFor(value.measure);
  const broken = value.groupBy !== null || value.interval !== null;
  const { days } = value;
  const shownBy = value.interval ? `${overTime}${value.interval}` : (value.groupBy ?? "");

  return (
    <div className="grid gap-4">
      <div className="grid gap-4 sm:grid-cols-2">
        <FormRow id="report-measure" label={t("Show")} message={errors.definition}>
          <Select id="report-measure" value={value.measure} onChange={(e) => {
              const measure = e.target.value as Measure;
              // The filter editor starts again from the last complete filter, so its problem goes too.
              if ((measure === "Tickets") !== (value.measure === "Tickets")) onFilterProblem(null);
              change({ measure });
            }}>
            {measures.map((m) => (
              <option key={m.key} value={m.key}>
                {m.label}
              </option>
            ))}
          </Select>
        </FormRow>
        <FormRow id="report-by" label={t("By|report")} message={errors["definition.groupBy"] ?? errors["definition.interval"]}>
          <Select
            id="report-by"
            value={shownBy}
            onChange={(e) => {
              const by = e.target.value;
              change(by.startsWith(overTime) ? { interval: by.slice(overTime.length) as Interval, groupBy: null, form: value.interval ? value.form : "Lines" } : { interval: null, groupBy: by || null });
            }}
          >
            <option value="">{t("Nothing, just one number")}</option>
            <optgroup label={t("Field")}>
              {fields.map((f) => (
                <option key={f.key} value={f.key}>
                  {f.label}
                </option>
              ))}
            </optgroup>
            <optgroup label={t("Over time")}>
              {intervals.map((i) => (
                <option key={i} value={`${overTime}${i}`}>
                  {intervalLabels[i]}
                </option>
              ))}
            </optgroup>
          </Select>
        </FormRow>
        <FormRow id="report-days" label={t("Period")} message={errors["definition.days"]}>
          <Select id="report-days" value={days ?? ""} onChange={(e) => change({ days: e.target.value === "" ? null : Number(e.target.value) })}>
            {!value.interval && <option value="">{t("Any time|period")}</option>}
            {days !== null && !periods.some((p) => p.days === days) && <option value={days}>{lastDays(days)}</option>}
            {periods.map((p) => (
              <option key={p.days} value={p.days} disabled={value.interval !== null && !fits(p.days, value.interval)}>
                {p.label}
              </option>
            ))}
          </Select>
        </FormRow>
        {value.measure === "Tickets" && (
          <FormRow id="report-on" label={t("Tickets that were")}>
            <Select id="report-on" value={value.on} onChange={(e) => change({ on: e.target.value as ReportDefinition["on"] })}>
              <option value="Created">{t("Created in that period")}</option>
              <option value="Resolved">{t("Resolved in that period")}</option>
            </Select>
          </FormRow>
        )}
        {value.measure === "Tickets" && broken && (
          <FormRow id="report-split" label={t("Split by")} message={errors["definition.splitBy"]}>
            <Select id="report-split" value={value.splitBy ?? ""} onChange={(e) => change({ splitBy: e.target.value || null })}>
              <option value="">{t("Nothing|split by")}</option>
              {fields
                .filter((f) => f.key !== value.groupBy)
                .map((f) => (
                  <option key={f.key} value={f.key}>
                    {f.label}
                  </option>
                ))}
            </Select>
          </FormRow>
        )}
        {broken && (
          <FormRow id="report-form" label={t("As|chart")} message={errors["definition.form"]}>
            <Select id="report-form" value={value.form} onChange={(e) => change({ form: e.target.value as ReportDefinition["form"] })}>
              {formsFor(value).map((f) => (
                <option key={f.key} value={f.key}>
                  {f.label}
                </option>
              ))}
            </Select>
          </FormRow>
        )}
      </div>
      <FormSection title={t("Which tickets")} icon={Filter}>
        {types.isPending ? (
          <Loading />
        ) : types.isError ? (
          <ErrorMessage onRetry={() => void types.refetch()}>{types.error.message}</ErrorMessage>
        ) : (
          <FilterEditor
            // Starts again when the fields it may use change.
            key={String(value.measure === "Tickets")}
            initial={value.filter}
            types={types.data}
            title={t("Tickets")}
            allows={(path) => value.measure === "Tickets" || path !== "assigneeId"}
            onChange={(result) => {
              if ("error" in result) onFilterProblem(result.error);
              else {
                onFilterProblem(null);
                change({ filter: result.filter });
              }
            }}
          />
        )}
        {errors["definition.filter"] && (
          <p role="alert" className="text-sm text-destructive">
            {errors["definition.filter"]}
          </p>
        )}
      </FormSection>
    </div>
  );
}
