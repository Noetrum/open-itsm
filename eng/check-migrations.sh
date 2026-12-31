#!/usr/bin/env bash
# Fails if any module's EF Core model has changes that no migration captures, for PostgreSQL or SQL Server.
# Usage: eng/check-migrations.sh [Debug|Release]   (expects a prior `dotnet build` in that configuration)
set -euo pipefail

configuration="${1:-Debug}"
cd "$(dirname "$0")/.."

contexts=(
  "src/Noetrum.Persistence/Noetrum.Persistence.csproj OutboxDbContext"
  "src/Noetrum.Api.Conventions/Noetrum.Api.Conventions.csproj IdempotencyDbContext"
  "src/Modules/Noetrum.Modules.Access/Noetrum.Modules.Access.csproj AccessDbContext"
  "src/Modules/Noetrum.Modules.Audit/Noetrum.Modules.Audit.csproj AuditDbContext"
  "src/Modules/Noetrum.Modules.Automation/Noetrum.Modules.Automation.csproj AutomationDbContext"
  "src/Modules/Noetrum.Modules.Cmdb/Noetrum.Modules.Cmdb.csproj CmdbDbContext"
  "src/Modules/Noetrum.Modules.EmailIntake/Noetrum.Modules.EmailIntake.csproj EmailIntakeDbContext"
  "src/Modules/Noetrum.Modules.Integrations/Noetrum.Modules.Integrations.csproj IntegrationsDbContext"
  "src/Modules/Noetrum.Modules.Knowledge/Noetrum.Modules.Knowledge.csproj KnowledgeDbContext"
  "src/Modules/Noetrum.Modules.Metadata/Noetrum.Modules.Metadata.csproj MetadataDbContext"
  "src/Modules/Noetrum.Modules.Notifications/Noetrum.Modules.Notifications.csproj NotificationsDbContext"
  "src/Modules/Noetrum.Modules.People/Noetrum.Modules.People.csproj PeopleDbContext"
  "src/Modules/Noetrum.Modules.ServiceDesk/Noetrum.Modules.ServiceDesk.csproj ServiceDeskDbContext"
  "src/Modules/Noetrum.Modules.Settings/Noetrum.Modules.Settings.csproj SettingsDbContext"
  "src/Modules/Noetrum.Modules.Sla/Noetrum.Modules.Sla.csproj SlaDbContext"
)

# SQL Server's migrations of every context are in one project.
sqlserver="src/Noetrum.Migrations.SqlServer/Noetrum.Migrations.SqlServer.csproj"

# Every context with a model snapshot must be listed above, and have one for each database.
snapshots=$(git ls-files '*ModelSnapshot.cs' | wc -l)
if [[ "$snapshots" -ne $((2 * ${#contexts[@]})) ]]; then
  echo "Found $snapshots model snapshots but ${#contexts[@]} contexts are listed in $0; expected two for each." >&2
  exit 1
fi

dotnet tool restore >/dev/null
for entry in "${contexts[@]}"; do
  read -r project context <<<"$entry"
  for target in "$project" "$sqlserver"; do
    echo "Checking $context in $(basename "$target" .csproj)"
    dotnet tool run dotnet-ef migrations has-pending-model-changes \
      --project "$target" --startup-project "$target" --context "$context" --configuration "$configuration" --no-build
  done
done
