import { useMemo, type ReactNode } from "react";
import type { ConfigurationItem } from "@/api/queries";
import { extensionDisplay } from "@/forms/extensionDisplay";
import { ExtensionValue } from "@/forms/ExtensionValue";
import { evaluateRecord, type Field, type Rule } from "@/forms/formRules";
import { ciRecord, sourceLabel } from "./cmdbModel";

const none: readonly never[] = [];

function Value({ label, wide = false, children }: { label: string; wide?: boolean; children?: ReactNode }) {
  return (
    <div className={wide ? "col-span-full" : undefined}>
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="text-sm break-words whitespace-pre-wrap">
        {children || (
          <>
            <span aria-hidden="true">—</span>
            <span className="sr-only">Not set</span>
          </>
        )}
      </dd>
    </div>
  );
}

/** Every field the edit form has for this item, with or without a value. A field its rules hide there shows only when it has one. */
export function CiFields({ item, type, showSources }: { item: ConfigurationItem; type?: { fields: readonly Field[]; rules?: readonly Rule[] }; showSources: boolean }) {
  const fields = type?.fields ?? none;
  const rules = type?.rules ?? none;
  const hidden = useMemo(() => {
    const record = ciRecord(item);
    return evaluateRecord(fields, rules, record, record).hidden;
  }, [fields, rules, item]);

  return (
    <dl className="grid grid-cols-2 gap-x-4 gap-y-3 sm:grid-cols-3">
      <Value label="Name">{item.name}</Value>
      <Value label="Status">{item.status}</Value>
      <Value label="Support group">{item.ownerGroup?.name}</Value>
      <Value label="Description" wide>
        {item.description}
      </Value>
      {extensionDisplay(fields, item.ext ?? null, (f) => !hidden.has(f.key)).map((value) => (
        <Value key={value.key} label={value.label}>
          {value.text !== "" && (
            <>
              <ExtensionValue value={value} />
              {showSources && item.fieldSources[`ext.${value.key}`] && (
                <span className="block text-xs text-muted-foreground">Set by {sourceLabel(item.fieldSources[`ext.${value.key}`])}</span>
              )}
            </>
          )}
        </Value>
      ))}
    </dl>
  );
}
