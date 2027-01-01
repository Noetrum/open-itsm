import { useMemo, useState } from "react";
import { useCatalog } from "@/api/catalog";
import { useMyPerson, useTypes, useWorkItems } from "@/api/queries";
import { CatalogCards } from "@/catalog/CatalogCards";
import { Button } from "@/components/ui/button";
import { Catalog } from "@/portal/Catalog";
import { HelpArticles } from "@/portal/HelpArticles";
import { MyRequests } from "@/portal/MyRequests";
import { portalCatalog, requestedByFilter } from "@/portal/portalModel";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

/** Self-service home: find help, follow the requests you raised, and raise a new one. */
export function PortalPage() {
  const [showAll, setShowAll] = useState(false);
  const person = useMyPerson();
  const types = useTypes();
  const catalog = useCatalog();
  const filter = person.data ? requestedByFilter(person.data.id) : undefined;
  const requests = useWorkItems(filter, undefined, { enabled: filter !== undefined });
  const sections = useMemo(() => portalCatalog(types.data ?? []), [types.data]);
  const items = requests.data?.pages.flatMap((page) => page.items) ?? [];

  const shown = showAll ? items : items.slice(0, 5);

  return (
    <section className="grid gap-10">
      <div className="grid gap-5 rounded-xl bg-accent px-5 py-8 sm:px-8">
        <div>
          <PageTitle className="text-3xl">{t("How can we help?")}</PageTitle>
          <p className="mt-1 text-sm text-muted-foreground">{t("Search the help articles, or choose what you need below.")}</p>
        </div>
        <HelpArticles />
      </div>

      {/* Someone who has asked before is most likely back to see how it's going. */}
      {(items.length > 0 || person.isError || requests.isError) && (
        <div className="grid gap-3">
          <h2 className="text-lg font-semibold">{t("My requests")}</h2>
          {person.isError || requests.isError ? (
            <ErrorMessage onRetry={() => void (person.isError ? person.refetch() : requests.refetch())}>{(person.error ?? requests.error)?.message}</ErrorMessage>
          ) : (
            <>
              <MyRequests items={shown} />
              {items.length > shown.length ? (
                <Button variant="outline" className="justify-self-start" onClick={() => setShowAll(true)}>
                  {t("Show all my requests")}
                </Button>
              ) : (
                requests.hasNextPage && (
                  <Button variant="outline" className="justify-self-start" onClick={() => void requests.fetchNextPage()} disabled={requests.isFetchingNextPage}>
                    {requests.isFetchingNextPage ? t("Loading…") : t("Load more")}
                  </Button>
                )
              )}
            </>
          )}
        </div>
      )}

      {types.isError ? (
        <ErrorMessage onRetry={() => void types.refetch()}>{types.error.message}</ErrorMessage>
      ) : types.isPending ? (
        <Loading />
      ) : (
        <Catalog sections={sections} />
      )}

      {catalog.isError ? (
        <ErrorMessage onRetry={() => void catalog.refetch()}>{catalog.error.message}</ErrorMessage>
      ) : (
        (catalog.data?.length ?? 0) > 0 && (
          <div className="grid gap-3">
            <h2 className="text-lg font-semibold">{t("Service catalog")}</h2>
            <CatalogCards offers={catalog.data ?? []} />
          </div>
        )
      )}
    </section>
  );
}
