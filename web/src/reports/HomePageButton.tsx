import { House } from "lucide-react";
import { useHomePage, useSetHomePage, type HomePage } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { t } from "@/i18n/i18n";

/** Makes the dashboard it's on the page Noetrum opens with, or goes back to the usual start page. */
export function HomePageButton({ page, dashboardId }: HomePage) {
  const home = useHomePage();
  const change = useSetHomePage();
  if (!home.data) return null;
  const isHome = home.data.page === page && home.data.dashboardId === dashboardId;
  return (
    <div className="grid gap-1">
      <Button variant="outline" disabled={change.isPending} onClick={() => change.mutate(isHome ? { page: "Default", dashboardId: null } : { page, dashboardId })}>
        <House aria-hidden="true" />
        {isHome ? t("Stop using as home page") : t("Use as home page")}
      </Button>
      {change.error && (
        <p role="alert" className="text-sm text-destructive">
          {change.error.message}
        </p>
      )}
    </div>
  );
}
