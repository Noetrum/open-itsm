import type { TypeSummary } from "@/api/configuration";
import { familyLabels, typeTree } from "./typeModel";
import { shipped } from "@/i18n/i18n";

/** Every type as `<option>`s, grouped by family and indented under the type each is derived from. */
export function TypeOptions({ types }: { types: readonly TypeSummary[] }) {
  return (Object.keys(familyLabels) as TypeSummary["family"][]).map((family) => {
    const rows = typeTree(types, family);
    return rows.length === 0 ? null : (
      <optgroup key={family} label={familyLabels[family]}>
        {rows.map(({ type, depth }) => (
          <option key={type.key} value={type.key}>
            {"\u00a0\u00a0".repeat(depth)}
            {shipped(type.name)}
          </option>
        ))}
      </optgroup>
    );
  });
}
