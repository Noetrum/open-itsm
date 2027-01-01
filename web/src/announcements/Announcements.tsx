import { Info, OctagonAlert, Wrench, X } from "lucide-react";
import { useState } from "react";
import { useCurrentAnnouncements } from "@/api/queries";
import { formatDateTime } from "@/lib/dates";
import { cn } from "@/lib/utils";
import { hiddenKey, kindOf, readHidden, writeHidden } from "./announcementModel";
import { t } from "@/i18n/i18n";

const looks = {
  Outage: { icon: OctagonAlert, className: "border-red-300 bg-red-50 text-red-900 dark:border-red-800 dark:bg-red-950 dark:text-red-100" },
  Maintenance: { icon: Wrench, className: "border-amber-300 bg-amber-50 text-amber-900 dark:border-amber-800 dark:bg-amber-950 dark:text-amber-100" },
  Information: { icon: Info, className: "border-sky-300 bg-sky-50 text-sky-900 dark:border-sky-800 dark:bg-sky-950 dark:text-sky-100" },
} as const;

/** What everyone should know now, above every page. Hiding one is remembered in this browser until its words change. */
export function Announcements() {
  const current = useCurrentAnnouncements().data ?? [];
  const [hidden, setHidden] = useState(readHidden);
  const shown = current.filter((a) => !hidden.includes(hiddenKey(a)));
  if (shown.length === 0) return null;

  const hide = (key: string) => {
    const next = [...hidden, key];
    setHidden(next);
    writeHidden(next, current.map(hiddenKey));
  };

  return (
    <section aria-label={t("Announcements")} className="grid gap-2 px-4 pt-4 sm:px-6">
      {shown.map((a) => {
        const { icon: Icon, className } = looks[a.kind as keyof typeof looks] ?? looks.Information;
        return (
          <article key={a.id} className={cn("flex items-start gap-3 rounded-lg border px-4 py-3 text-sm", className)}>
            <Icon aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
            <div className="grid min-w-0 flex-1 gap-1">
              <h2 className="font-semibold break-words">
                <span className="sr-only">{kindOf(a.kind).label}:</span> {a.title}
              </h2>
              {a.body && <p className="break-words whitespace-pre-wrap">{a.body}</p>}
              <p className="text-xs">{t("Since {when}", { when: formatDateTime(a.showFrom) })}</p>
            </div>
            <button type="button" aria-label={t("Hide {name}", { name: a.title })} className="rounded p-1 hover:bg-black/10 focus-visible:outline-2 dark:hover:bg-white/10" onClick={() => hide(hiddenKey(a))}>
              <X aria-hidden="true" className="size-4" />
            </button>
          </article>
        );
      })}
    </section>
  );
}
