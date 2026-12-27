import { useMemo } from "react";
import { useCatalog } from "@/api/catalog";
import { useMyPerson, useTypes, useWorkItems } from "@/api/queries";
import { CatalogCards } from "@/catalog/CatalogCards";
import { Button } from "@/components/ui/button";
import { Catalog } from "@/portal/Catalog";
import { HelpArticles } from "@/portal/HelpArticles";
import { MyRequests } from "@/portal/MyRequests";
import { portalCatalog, requestedByFilter } from "@/portal/portalModel";

/** Self-service home: raise a request, and follow the ones you raised. */
export function PortalPage() {
  const person = useMyPerson();
  const types = useTypes();
  const catalog = useCatalog();
  const filter = person.data ? requestedByFilter(person.data.id) : undefined;
  const requests = useWorkItems(filter, undefined, { enabled: filter !== undefined });
  const sections = useMemo(() => portalCatalog(types.data ?? []), [types.data]);
  const items = requests.data?.pages.flatMap((page) => page.items) ?? [];

  return (
    <section className="grid gap-8">
      <div className="grid gap-3">
        <h1 className="text-xl font-semibold">How can we help?</h1>
        {types.isError ? (
          <p role="alert" className="text-destructive">
            {types.error.message}
          </p>
        ) : types.isPending ? (
          <p role="status" className="text-muted-foreground">Loading…</p>
        ) : (
          <Catalog sections={sections} />
        )}
      </div>

      {catalog.isError ? (
        <p role="alert" className="text-destructive">
          {catalog.error.message}
        </p>
      ) : (
        (catalog.data?.length ?? 0) > 0 && (
          <div className="grid gap-3">
            <h2 className="text-lg font-semibold">Service catalog</h2>
            <CatalogCards offers={catalog.data ?? []} />
          </div>
        )
      )}

      <HelpArticles />

      <div className="grid gap-3">
        <h2 className="text-lg font-semibold">My requests</h2>
        {person.isError || requests.isError ? (
          <p role="alert" className="text-destructive">
            {(person.error ?? requests.error)?.message}
          </p>
        ) : requests.isPending ? (
          <p role="status" className="text-muted-foreground">Loading…</p>
        ) : (
          <>
            <MyRequests items={items} />
            {requests.hasNextPage && (
              <Button variant="outline" onClick={() => void requests.fetchNextPage()} disabled={requests.isFetchingNextPage}>
                {requests.isFetchingNextPage ? "Loading…" : "Load more"}
              </Button>
            )}
          </>
        )}
      </div>
    </section>
  );
}
