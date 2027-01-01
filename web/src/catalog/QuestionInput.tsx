import type { CatalogOfferQuestion } from "@/api/catalog";
import { Input, Select, Textarea } from "@/components/ui/input";
import { PersonPicker } from "@/workItems/PersonPicker";
import type { Draft } from "./catalogModel";
import { t } from "@/i18n/i18n";

interface QuestionInputProps {
  id: string;
  question: CatalogOfferQuestion;
  value: Draft;
  invalid: boolean;
  /** Whether people can be looked up (people.read); otherwise their names are typed. */
  canReadPeople: boolean;
  onChange: (value: Draft) => void;
}

/** The input for one catalog question. Types added later are asked as text. */
export function QuestionInput({ id, question, value, invalid, canReadPeople, onChange }: QuestionInputProps) {
  const text = typeof value === "string" ? value : "";
  const common = { id, "aria-invalid": invalid || undefined, "aria-describedby": invalid ? `${id}-message` : undefined, "aria-required": question.required || undefined };

  switch (question.type) {
    case "LongText":
      return <Textarea {...common} value={text} maxLength={4000} onChange={(e) => onChange(e.target.value)} />;
    case "WholeNumber":
      return <Input {...common} type="number" step={1} value={text} onChange={(e) => onChange(e.target.value)} />;
    case "Date":
      return <Input {...common} type="date" value={text} onChange={(e) => onChange(e.target.value)} />;
    case "YesNo":
    case "Choice": {
      const options = question.type === "YesNo" ? [{ value: "true", label: t("Yes") }, { value: "false", label: t("No") }] : question.options;
      return (
        <Select {...common} value={text} onChange={(e) => onChange(e.target.value)}>
          <option value="">{t("Choose…")}</option>
          {options.map((o) => (
            <option key={o.value} value={o.value}>
              {o.label}
            </option>
          ))}
        </Select>
      );
    }
    case "MultiChoice": {
      const chosen = Array.isArray(value) ? value : [];
      return (
        <div id={id} role="group" aria-label={question.label} className="grid gap-1">
          {question.options.map((o) => (
            <label key={o.value} className="flex items-center gap-2 text-sm">
              <input
                type="checkbox"
                checked={chosen.includes(o.value)}
                onChange={(e) => onChange(e.target.checked ? [...chosen, o.value] : chosen.filter((v) => v !== o.value))}
              />
              {o.label}
            </label>
          ))}
        </div>
      );
    }
    case "Person":
      if (canReadPeople) {
        return (
          <PersonPicker
            id={id}
            value={value && typeof value === "object" && !Array.isArray(value) ? value : null}
            invalid={invalid}
            describedBy={invalid ? `${id}-message` : undefined}
            onChange={onChange}
          />
        );
      }
      return <Input {...common} value={text} maxLength={200} placeholder={t("Their name")} onChange={(e) => onChange(e.target.value)} />;
    default:
      return <Input {...common} value={text} maxLength={200} onChange={(e) => onChange(e.target.value)} />;
  }
}
