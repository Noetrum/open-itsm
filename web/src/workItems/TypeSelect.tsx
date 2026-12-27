import { useTypes } from "@/api/queries";
import { Select } from "@/components/ui/input";
import { creatableTypes } from "./creatableTypes";

interface TypeSelectProps {
  id: string;
  value: string;
  onChange: (key: string) => void;
  /** Also offers types that only group others, such as "Work item" for every type. */
  includeAbstract?: boolean;
}

/** Picks a work item type by name. A type that's no longer offered stays selected until another is chosen. */
export function TypeSelect({ id, value, onChange, includeAbstract = false }: TypeSelectProps) {
  const types = useTypes();
  const all = types.data ?? [];
  const offered = [...(includeAbstract ? all.filter((t) => t.family === "WorkItem" && t.isAbstract) : []), ...creatableTypes(all)];
  return (
    <Select id={id} value={value} onChange={(e) => onChange(e.target.value)}>
      {value === "" && <option value="">Choose…</option>}
      {value !== "" && !offered.some((t) => t.key === value) && <option value={value}>{value}</option>}
      {offered.map((t) => (
        <option key={t.key} value={t.key}>
          {t.name}
        </option>
      ))}
    </Select>
  );
}
