import type { ResolvedType } from "@/api/client";
import { ExtensionValue } from "@/forms/ExtensionValue";
import { extensionDisplay } from "@/forms/extensionDisplay";
import { displayItil } from "@/workItems/itilModel";
import { locale } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

interface FieldCellProps {
  /** The field's path: `ext.<key>`, or one of the type's built-in fields. */
  path: string;
  type: Pick<ResolvedType, "coreFields" | "fields"> | undefined;
  ext: Readonly<Record<string, unknown>> | null;
  /** Values of the built-in fields by path. */
  core?: Readonly<Record<string, unknown>>;
}

/** A type's field in a list, reading as it does on the item's page. */
export function FieldCell({ path, type, ext, core = {} }: FieldCellProps) {
  if (!path.startsWith("ext.")) {
    const field = type?.coreFields.find((f) => f.path === path);
    const text = field && displayItil(field, core[path], (iso) => dateFormat.format(new Date(iso)));
    return <Clamped>{text ?? "—"}</Clamped>;
  }
  const key = path.slice("ext.".length);
  const [value] = extensionDisplay(type?.fields.filter((f) => f.key === key) ?? [], { [key]: ext?.[key] });
  return <Clamped>{value ? <ExtensionValue value={value} /> : "—"}</Clamped>;
}

/** Long text takes a few lines at most; the item's page has the rest. */
export const Clamped = ({ children }: { children: React.ReactNode }) => <span className="line-clamp-2 max-w-80 min-w-20 break-words">{children}</span>;
