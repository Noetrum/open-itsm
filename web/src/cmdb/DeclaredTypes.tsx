import { Button } from "@/components/ui/button";

interface DeclaredTypesProps {
  /** Says what they have, such as "Types with their own rules". */
  label: string;
  typeKeys: readonly string[] | undefined;
  types: readonly { key: string; name: string }[];
  selected: string;
  onPick: (typeKey: string) => void;
}

/** The types that declare something of their own, each a way to open it. */
export function DeclaredTypes({ label, typeKeys, types, selected, onPick }: DeclaredTypesProps) {
  if (!typeKeys) return null;
  const names = new Map(types.map((type) => [type.key, type.name]));
  const shown = typeKeys.map((key) => ({ key, name: names.get(key) ?? key })).sort((a, b) => a.name.localeCompare(b.name));
  return (
    <div role="group" aria-label={label} className="flex flex-wrap items-center gap-2 text-sm">
      <span className="text-muted-foreground">{label}:</span>
      {shown.length === 0 && <span>none yet</span>}
      {shown.map((type) => (
        <Button key={type.key} type="button" size="sm" variant={type.key === selected ? "outline" : "ghost"} aria-pressed={type.key === selected} onClick={() => onPick(type.key)}>
          {type.name}
        </Button>
      ))}
    </div>
  );
}
