import { CiStatusBadge } from "./CiStatusBadge";
import { useMemo } from "react";
import type { ConfigurationItem } from "@/api/queries";
import { Detail, DetailList } from "@/components/ui/details";
import { extensionDisplay } from "@/forms/extensionDisplay";
import { ExtensionValue } from "@/forms/ExtensionValue";
import { evaluateRecord, type Field, type Rule } from "@/forms/formRules";
import { ciRecord, sourceLabel } from "./cmdbModel";
import { t } from "@/i18n/i18n";

const none: readonly never[] = [];

const notSet = (
  <>
    <span aria-hidden="true">—</span>
    <span className="sr-only">{t("Not set")}</span>
  </>
);

/** Every field the edit form has for this item, with or without a value. A field its rules hide there shows only when it has one. */
export function CiFields({ item, type, showSources }: { item: ConfigurationItem; type?: { fields: readonly Field[]; rules?: readonly Rule[] }; showSources: boolean }) {
  const fields = type?.fields ?? none;
  const rules = type?.rules ?? none;
  const hidden = useMemo(() => {
    const record = ciRecord(item);
    return evaluateRecord(fields, rules, record, record).hidden;
  }, [fields, rules, item]);

  return (
    <DetailList className="sm:grid-cols-2">
      <Detail label={t("Name")}>{item.name}</Detail>
      <Detail label={t("Status")}>
        <CiStatusBadge status={item.status} />
      </Detail>
      <Detail label={t("Support group")}>{item.ownerGroup?.name ?? notSet}</Detail>
      <Detail label={t("Description")} wide>
        {item.description || notSet}
      </Detail>
      {extensionDisplay(fields, item.ext ?? null, (f) => !hidden.has(f.key)).map((value) => (
        <Detail key={value.key} label={value.label}>
          {value.text === "" ? (
            notSet
          ) : (
            <>
              <ExtensionValue value={value} />
              {showSources && item.fieldSources[`ext.${value.key}`] && (
                <span className="block text-xs text-muted-foreground">{t("Set by {source}", { source: sourceLabel(item.fieldSources[`ext.${value.key}`]) })}</span>
              )}
            </>
          )}
        </Detail>
      ))}
    </DetailList>
  );
}
