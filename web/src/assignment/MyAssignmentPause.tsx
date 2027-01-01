import { useChangeMyAssignmentPause, useMyAssignmentPause } from "@/api/queries";
import { Select } from "@/components/ui/input";
import { formatDateTime } from "@/lib/dates";
import { startOfDayIn } from "./startOfDay";
import { t } from "@/i18n/i18n";

/** Lets staff step out of automatic assignment, for a day off or longer. */
export function MyAssignmentPause() {
  const pause = useMyAssignmentPause();
  const change = useChangeMyAssignmentPause();
  if (!pause.data) return null;
  const { isPaused, until } = pause.data;

  const choose = (choice: string) => {
    if (choice === "on") change.mutate(undefined);
    else if (choice === "day") change.mutate(startOfDayIn(1));
    else if (choice === "week") change.mutate(startOfDayIn(7));
    else if (choice === "always") change.mutate(null);
  };

  return (
    <div className="grid gap-1 px-3 py-2 text-sm">
      <label className="grid gap-1">
        {t("Automatic assignment")}
        <Select className="h-8 py-1" value={isPaused ? "paused" : "on"} disabled={change.isPending} onChange={(e) => choose(e.target.value)}>
          {isPaused && <option value="paused">{until ? t("Paused until {when}", { when: formatDateTime(until) }) : t("Paused")}</option>}
          <option value="on">{isPaused ? t("Turn on") : t("On")}</option>
          <option value="day">{t("Pause until tomorrow")}</option>
          <option value="week">{t("Pause for a week")}</option>
          <option value="always">{t("Pause until I turn it on")}</option>
        </Select>
      </label>
      {change.error && (
        <p role="alert" className="text-xs text-destructive">
          {change.error.message}
        </p>
      )}
    </div>
  );
}
