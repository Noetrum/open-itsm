import { useMyCiCommands, useRunCiCommand } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { workItemCommandError } from "@/workItemCommands/workItemCommandModel";
import { t } from "@/i18n/i18n";

/** One-click edits configured for the item's type and open to the person's roles, run as them with the item's ETag. */
export function CiCommands({ itemId, typeKey, etag }: { itemId: string; typeKey: string; etag: string | undefined }) {
  const commands = useMyCiCommands({ typeKey });
  const run = useRunCiCommand(itemId);
  if (!commands.data || commands.data.length === 0) return null;
  const last = commands.data.find((c) => c.key === run.variables?.key);
  return (
    <div className="grid gap-2">
      <div role="group" aria-label={t("Commands")} className="flex flex-wrap items-center gap-2">
        <span className="text-xs font-medium text-muted-foreground">{t("Commands")}</span>
        {commands.data.map((command) => (
          <Button key={command.key} variant="outline" size="sm" disabled={run.isPending} onClick={() => run.mutate({ key: command.key, etag })}>
            {run.isPending && last === command ? t("Applying…") : command.name}
          </Button>
        ))}
      </div>
      {run.error && (
        <p role="alert" className="text-sm text-destructive">
          {t("“{name}” wasn't applied. {problem}", { name: last?.name ?? "", problem: workItemCommandError(run.error) })}
        </p>
      )}
    </div>
  );
}
