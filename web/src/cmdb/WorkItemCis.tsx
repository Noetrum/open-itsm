import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useLinkConfigurationItem, useWorkItemConfigurationItems } from "@/api/queries";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { ciStatusName } from "@/workItems/fieldCatalog";
import { CiPicker } from "./CiPicker";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

/** The configuration items a work item is about. Linking needs edit rights on the work item; the API decides. */
export function WorkItemCis({ workItemId, canEdit }: { workItemId: string; canEdit: boolean }) {
  const items = useWorkItemConfigurationItems(workItemId);
  const link = useLinkConfigurationItem(workItemId);
  const [adding, setAdding] = useState(false);

  return (
    <Card className="grid gap-3">
      <div className="flex items-center justify-between gap-2">
        <CardTitle className="mr-auto">{t("Configuration items")}</CardTitle>
        {items.data && items.data.length > 0 && (
          <Link to="/work-items/$id/impact" params={{ id: workItemId }} className={buttonVariants({ size: "sm", variant: "outline" })}>
            {t("Impact map")}
          </Link>
        )}
        {canEdit && !adding && (
          <Button size="sm" variant="outline" onClick={() => setAdding(true)}>
            {t("Add")}
          </Button>
        )}
      </div>
      {items.isError ? (
        <ErrorMessage onRetry={() => void items.refetch()}>{items.error.message}</ErrorMessage>
      ) : items.isPending ? (
        <Loading />
      ) : items.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("None linked.")}</p>
      ) : (
        <ul className="grid gap-1">
          {items.data.map((item) => (
            <li key={item.id} className="flex items-center justify-between gap-2 text-sm">
              <span>
                <Link to="/cmdb/$id" params={{ id: item.id }} className="underline-offset-4 hover:underline">
                  {item.name}
                </Link>{" "}
                <span className="text-xs text-muted-foreground">
                  ({item.typeKey}
                  {item.status !== "Active" ? `, ${ciStatusName(item.status)}` : ""})
                </span>
              </span>
              {canEdit && (
                <Button size="sm" variant="ghost" disabled={link.isPending} onClick={() => link.mutate({ itemId: item.id, link: false })}>
                  {t("Remove")}
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      {adding && (
        <CiPicker
          id={`ci-picker-${workItemId}`}
          busy={link.isPending}
          exclude={items.data?.map((i) => i.id)}
          onPick={(item) => link.mutate({ itemId: item.id, link: true }, { onSuccess: () => setAdding(false) })}
        />
      )}
      {link.isError && (
        <ErrorMessage>{link.error.message}</ErrorMessage>
      )}
    </Card>
  );
}
