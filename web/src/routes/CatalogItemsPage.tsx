import { Link, useNavigate } from "@tanstack/react-router";
import { useCatalogCategories, useCatalogItem, useCatalogItems, useCatalogPolicies, useDeleteCatalogItem, useSaveCatalogItem, useValueLists, type CatalogItem } from "@/api/catalog";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useGroups, useMe, useTypes } from "@/api/queries";
import { iconFor } from "@/catalog/catalogModel";
import { ItemForm } from "@/catalog/ItemForm";
import { Badge } from "@/components/ui/badge";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { requestTypes } from "@/portal/portalModel";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { shipped, t } from "@/i18n/i18n";

const linkButton = buttonVariants();

/** Every catalog item, for the people who maintain the catalog. */
export function CatalogItemsPage() {
  const items = useCatalogItems();
  const policies = useCatalogPolicies();
  const categoryLabels = new Map(useCatalogCategories().map((c) => [c.key, c.label]));
  const policyNames = new Map((policies.data ?? []).map((p) => [p.key, p.name]));

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <div>
          <PageTitle>
            {t("Service catalog")} <HelpLink topic="catalog" />
          </PageTitle>
          <p className="text-sm text-muted-foreground">{t("What people can request from the portal, what they're asked, who approves it and which team handles it.")}</p>
        </div>
        <Link to="/catalog-items/new" className={linkButton}>
          {t("New item")}
        </Link>
      </div>
      {items.isPending ? (
        <Loading />
      ) : items.isError ? (
        <ErrorMessage onRetry={() => void items.refetch()}>{items.error.message}</ErrorMessage>
      ) : items.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("The catalog is empty. People can still raise plain service requests.")}</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t("Item")}</TableHead>
              <TableHead>{t("Category")}</TableHead>
              <TableHead>{t("Approval")}</TableHead>
              <TableHead>{t("Handled by")}</TableHead>
              <TableHead>{t("Status")}</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {items.data.map((item) => (
              <TableRow key={item.key}>
                <TableCell>
                  <span aria-hidden="true" className="mr-2">
                    {iconFor(item.icon)}
                  </span>
                  <Link to="/catalog-items/$key" params={{ key: item.key }} className="font-medium underline-offset-4 hover:underline">
                    {item.name}
                  </Link>
                  <div className="font-mono text-xs text-muted-foreground">{item.key}</div>
                </TableCell>
                <TableCell>{item.category ? shipped(categoryLabels.get(item.category) ?? item.category) : "—"}</TableCell>
                <TableCell>{item.approvalPolicyKey ? (policyNames.get(item.approvalPolicyKey) ?? item.approvalPolicyKey) : t("Not needed")}</TableCell>
                <TableCell>{item.assignmentGroup?.name ?? "—"}</TableCell>
                <TableCell>
                  <Badge tone={item.isActive ? "success" : "neutral"}>{item.isActive ? t("Offered") : t("Hidden")}</Badge>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return t("Someone else changed this item. Reload it to see their changes, then save again.");
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}

function Editor({ existing }: { existing?: { item: CatalogItem; etag: string | undefined } }) {
  const navigate = useNavigate();
  const me = useMe();
  const has = (permission: string) => me.data?.permissions.some((p) => p.permission === permission) ?? false;
  const groups = useGroups({ enabled: has("people.read") });
  const types = useTypes();
  const policies = useCatalogPolicies();
  const lists = useValueLists();
  const categories = useCatalogCategories();
  const save = useSaveCatalogItem();
  const remove = useDeleteCatalogItem();
  const general = generalError(save.error) ?? generalError(remove.error);
  const failed = types.error ?? policies.error;

  if (failed) {
    return (
      <p role="alert" className="text-destructive">
        {failed.message}
      </p>
    );
  }
  if (me.isPending || !types.data || !policies.data) return <Loading />;

  // The item's own group stays choosable when the directory can't be read.
  const current = existing?.item.assignmentGroup;
  const groupChoices = (groups.data ?? []).map((g) => ({ key: g.id, label: g.name }));
  if (current && !groupChoices.some((g) => g.key === current.id)) groupChoices.push({ key: current.id, label: current.name });

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <div>
          <Link to="/catalog-items" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            {t("← Service catalog")}
          </Link>
          <PageTitle className="mt-1">{existing ? existing.item.name : t("New catalog item")}</PageTitle>
        </div>
        {existing && (
          <Button
            variant="destructive-outline"
            disabled={remove.isPending}
            onClick={async () => {
              if (!(await confirmAction({ title: t("Delete '{name}'?", { name: existing.item.name }), description: t("Requests already made keep their answers and still need their approval."), action: t("Delete item") }))) return;
              remove.mutate({ key: existing.item.key, etag: existing.etag }, { onSuccess: () => void navigate({ to: "/catalog-items" }) });
            }}
          >
            {t("Delete")}
          </Button>
        )}
      </div>
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      <Card>
        <ItemForm
          initial={existing?.item}
          categories={categories.filter((c) => c.isActive).map((c) => ({ key: c.key, label: shipped(c.label) }))}
          types={requestTypes(types.data).map((t) => ({ key: t.key, label: shipped(t.name) }))}
          groups={groupChoices}
          policies={policies.data.map((p) => ({ key: p.key, label: p.name }))}
          lists={(lists.data ?? []).map((l) => ({ key: l.key, label: shipped(l.name) }))}
          canManageApprovals={has("approvals.manage")}
          submitting={save.isPending}
          serverErrors={fieldErrors(save.error)}
          onSubmit={(key, item) =>
            save.mutate({ key, item, existing: existing && { etag: existing.etag } }, { onSuccess: (saved) => void navigate({ to: "/catalog-items/$key", params: { key: saved.key } }) })
          }
        />
      </Card>
    </section>
  );
}

export function NewCatalogItemPage() {
  return <Editor />;
}

export function CatalogItemPage({ itemKey }: { itemKey: string }) {
  const item = useCatalogItem(itemKey);
  if (item.isPending) return <Loading />;
  if (item.isError) {
    return (
      <ErrorMessage onRetry={() => void item.refetch()}>{item.error.message}</ErrorMessage>
    );
  }
  // Keyed by ETag so a reload after a conflict starts from the saved item.
  return <Editor key={item.data.etag ?? itemKey} existing={item.data} />;
}
