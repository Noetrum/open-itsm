import { Link, useNavigate } from "@tanstack/react-router";
import { useCatalogCategories, useCatalogItem, useCatalogItems, useCatalogPolicies, useDeleteCatalogItem, useSaveCatalogItem, useValueLists, type CatalogItem } from "@/api/catalog";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useGroups, useMe, useTypes } from "@/api/queries";
import { iconFor } from "@/catalog/catalogModel";
import { ItemForm } from "@/catalog/ItemForm";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { requestTypes } from "@/portal/portalModel";

const linkButton = "inline-flex h-9 items-center rounded-md bg-primary px-4 text-sm font-medium text-primary-foreground";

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
          <h1 className="text-xl font-semibold">
            Service catalog <HelpLink topic="catalog" />
          </h1>
          <p className="text-sm text-muted-foreground">What people can request from the portal, what they&apos;re asked, who approves it and which team handles it.</p>
        </div>
        <Link to="/catalog-items/new" className={linkButton}>
          New item
        </Link>
      </div>
      {items.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : items.isError ? (
        <p role="alert" className="text-destructive">
          {items.error.message}
        </p>
      ) : items.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">The catalog is empty. People can still raise plain service requests.</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Item</TableHead>
              <TableHead>Category</TableHead>
              <TableHead>Approval</TableHead>
              <TableHead>Handled by</TableHead>
              <TableHead>Status</TableHead>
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
                <TableCell>{item.category ? (categoryLabels.get(item.category) ?? item.category) : "—"}</TableCell>
                <TableCell>{item.approvalPolicyKey ? (policyNames.get(item.approvalPolicyKey) ?? item.approvalPolicyKey) : "Not needed"}</TableCell>
                <TableCell>{item.assignmentGroup?.name ?? "—"}</TableCell>
                <TableCell>
                  <Badge tone={item.isActive ? "success" : "neutral"}>{item.isActive ? "Offered" : "Hidden"}</Badge>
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
  if (error.status === 412) return "Someone else changed this item. Reload it to see their changes, then save again.";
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
  if (me.isPending || !types.data || !policies.data) return <p role="status" className="text-muted-foreground">Loading…</p>;

  // The item's own group stays choosable when the directory can't be read.
  const current = existing?.item.assignmentGroup;
  const groupChoices = (groups.data ?? []).map((g) => ({ key: g.id, label: g.name }));
  if (current && !groupChoices.some((g) => g.key === current.id)) groupChoices.push({ key: current.id, label: current.name });

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <div>
          <Link to="/catalog-items" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            ← Service catalog
          </Link>
          <h1 className="mt-1 text-xl font-semibold">{existing ? existing.item.name : "New catalog item"}</h1>
        </div>
        {existing && (
          <Button
            variant="outline"
            disabled={remove.isPending}
            onClick={() => {
              if (!window.confirm(`Delete '${existing.item.name}'? Requests already made keep their answers and still need their approval.`)) return;
              remove.mutate({ key: existing.item.key, etag: existing.etag }, { onSuccess: () => void navigate({ to: "/catalog-items" }) });
            }}
          >
            Delete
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
          categories={categories.filter((c) => c.isActive).map((c) => ({ key: c.key, label: c.label }))}
          types={requestTypes(types.data).map((t) => ({ key: t.key, label: t.name }))}
          groups={groupChoices}
          policies={policies.data.map((p) => ({ key: p.key, label: p.name }))}
          lists={(lists.data ?? []).map((l) => ({ key: l.key, label: l.name }))}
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
  if (item.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (item.isError) {
    return (
      <p role="alert" className="text-destructive">
        {item.error.message}
      </p>
    );
  }
  // Keyed by ETag so a reload after a conflict starts from the saved item.
  return <Editor key={item.data.etag ?? itemKey} existing={item.data} />;
}
