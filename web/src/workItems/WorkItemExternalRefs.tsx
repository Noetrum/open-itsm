import { useExternalRefs } from "@/api/queries";
import { sourceLabel } from "@/cmdb/cmdbModel";
import { Card, CardTitle } from "@/components/ui/card";
import { Detail, DetailList } from "@/components/ui/details";
import { t } from "@/i18n/i18n";

/** What integrations call this ticket. Hidden when none does, or only email intake, whose ids are message ids that help nobody. */
export function WorkItemExternalRefs({ workItemId }: { workItemId: string }) {
  const refs = (useExternalRefs(workItemId).data ?? []).filter((r) => !r.source.startsWith("email:"));
  if (refs.length === 0) return null;
  return (
    <Card className="grid gap-3">
      <CardTitle>{t("Ids in other systems")}</CardTitle>
      <DetailList>
        {refs.map((r) => (
          <Detail key={`${r.source} ${r.externalId}`} label={sourceLabel(r.source)}>
            <span className="font-mono text-xs break-all">{r.externalId}</span>
          </Detail>
        ))}
      </DetailList>
    </Card>
  );
}
