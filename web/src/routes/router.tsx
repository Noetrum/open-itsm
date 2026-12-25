import { createRootRoute, createRoute, createRouter, redirect } from "@tanstack/react-router";
import { AutomationRulePage, NewAutomationRulePage } from "./AutomationRulePage";
import { AutomationRulesPage } from "./AutomationRulesPage";
import { NewWorkItemPage } from "./NewWorkItemPage";
import { RootLayout } from "./RootLayout";
import { WorkItemsPage } from "./WorkItemsPage";

const rootRoute = createRootRoute({ component: RootLayout });

const indexRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/",
  beforeLoad: () => {
    throw redirect({ to: "/work-items" });
  },
});

const workItemsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/work-items", component: WorkItemsPage });

const typeKeyPattern = /^[a-z][a-z0-9_]{0,63}$/;

const newWorkItemRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/work-items/new",
  validateSearch: (search: Record<string, unknown>): { type: string } => ({
    type: typeof search.type === "string" && typeKeyPattern.test(search.type) ? search.type : "incident",
  }),
  component: function NewWorkItemRoute() {
    const { type } = newWorkItemRoute.useSearch();
    return <NewWorkItemPage typeKey={type} />;
  },
});

const automationRoute = createRoute({ getParentRoute: () => rootRoute, path: "/automation", component: AutomationRulesPage });

const newAutomationRuleRoute = createRoute({ getParentRoute: () => rootRoute, path: "/automation/new", component: NewAutomationRulePage });

const automationRuleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/automation/$key",
  component: function AutomationRuleRoute() {
    const { key } = automationRuleRoute.useParams();
    return <AutomationRulePage ruleKey={key} />;
  },
});

export const router = createRouter({
  routeTree: rootRoute.addChildren([indexRoute, workItemsRoute, newWorkItemRoute, automationRoute, newAutomationRuleRoute, automationRuleRoute]),
});

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router;
  }
}
