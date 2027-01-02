/**
 * Admin pages link to the section of the administrator guide (docs/admin in the repo) that covers them. The base URL
 * comes from /app-config.json (WebApp:DocsBaseUrl), so an installation can point at its own copy of the guide.
 */
export const helpTopics = {
  roles: "access.md#built-in-roles",
  customRoles: "access.md#custom-roles",
  roleAssignments: "access.md#assigning-roles",
  auditLog: "access.md#audit-log",
  groups: "people-and-groups.md#groups",
  people: "people-and-groups.md#people",
  catalog: "service-catalog.md",
  approvalPolicies: "change-approval.md#policies",
  automation: "automation.md",
  serviceLevels: "service-levels.md",
  cmdbImport: "cmdb.md#bulk-import",
  cmdbIdentification: "cmdb.md#identification-rules",
  cmdbPrecedence: "cmdb.md#source-precedence",
  contracts: "cmdb.md#contracts-and-orders",
  licences: "cmdb.md#software-licences",
  impactMap: "cmdb.md#impact-map",
  cmdbSoftware: "cmdb.md#installed-software",
  integrations: "integrations.md#integration-clients",
  webhooks: "integrations.md#webhooks",
  types: "configuration.md#types",
  valueLists: "configuration.md#value-lists",
  listColumns: "configuration.md#list-columns",
  lifecycles: "configuration.md#lifecycles",
  rules: "configuration.md#rules",
  commands: "configuration.md#commands",
  metadataPackage: "configuration.md#moving-configuration-between-environments",
  liveChat: "live-chat.md",
  automaticAssignment: "people-and-groups.md#automatic-assignment",
  recurringTickets: "automation.md#recurring-tickets",
  announcements: "email-and-alerts.md#service-announcements",
  settings: "installation.md#settings-changed-in-the-app",
  releases: "change-approval.md#releases",
  savedReports: "reporting.md#reports-and-dashboards-you-put-together",
  reportTransfer: "reporting.md#moving-reports-between-environments",
  emailIntake: "email-and-alerts.md#intake-log",
} as const;

export type HelpTopic = keyof typeof helpTopics;

const defaultBase = "https://github.com/Noetrum/open-itsm/blob/main/docs/admin/";
let docsBaseUrl = defaultBase;

export function setDocsBaseUrl(url: string): void {
  docsBaseUrl = url.endsWith("/") ? url : `${url}/`;
}

export function helpUrl(topic: HelpTopic): string {
  return new URL(helpTopics[topic], docsBaseUrl).toString();
}
