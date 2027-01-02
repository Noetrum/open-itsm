import { Navigate } from "@tanstack/react-router";
import { useHomePage, useMe } from "@/api/queries";
import { isStaff } from "@/portal/portalModel";
import { Loading } from "@/components/ui/states";

/** Opens the dashboard someone chose as their home page; without one, staff get the work item console and everyone else the self-service portal. */
export function HomeRedirect() {
  const me = useMe();
  const canChoose = me.data?.permissions.some((p) => p.permission === "reports.read") ?? false;
  const home = useHomePage({ enabled: canChoose });
  // Waits for a refetch too: the chosen dashboard may have been deleted since.
  if (me.isPending || (canChoose && home.isFetching)) return <Loading />;
  if (canChoose && home.data?.page === "Overview") return <Navigate to="/dashboard" replace />;
  if (canChoose && home.data?.dashboardId) return <Navigate to="/dashboards/$id" params={{ id: home.data.dashboardId }} replace />;
  // If permissions can't be read, the portal is the safe default: it shows only the caller's own requests.
  return <Navigate to={isStaff(me.data) ? "/work-items" : "/portal"} replace />;
}
