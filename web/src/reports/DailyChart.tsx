import { useState } from "react";
import type { WorkItemReport } from "@/api/queries";
import { niceMax } from "@/reports/reportModel";
import { locale, t } from "@/i18n/i18n";

type Day = WorkItemReport["daily"][number];

const height = 160;
const dayFormat = new Intl.DateTimeFormat(locale(), { month: "short", day: "numeric", timeZone: "UTC" });
const fullFormat = new Intl.DateTimeFormat(locale(), { weekday: "short", month: "short", day: "numeric", timeZone: "UTC" });
// The server sends calendar days, so they're shown as they are, whatever the time zone.
const asDate = (d: Day) => new Date(`${d.date}T00:00:00Z`);

/** Items created and resolved per day where the viewer is: paired thin bars, a legend, a hover tooltip per day, and a table view. */
export function DailyChart({ daily }: { daily: readonly Day[] }) {
  const [hover, setHover] = useState<number | null>(null);
  const [asTable, setAsTable] = useState(false);
  const max = niceMax(Math.max(1, ...daily.map((d) => Math.max(d.created, d.resolved))));
  const slot = 100 / Math.max(1, daily.length);
  // A day's pair sits close together (a small surface gap), with clearly more space between days.
  const bar = Math.min(slot * 0.3, 3);
  const gap = Math.min(slot * 0.04, 0.4);
  const y = (n: number) => (n / max) * height;
  const labelEvery = Math.ceil(daily.length / 8);
  const shown = hover === null ? null : daily[hover];

  return (
    <div className="grid gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <ul className="flex gap-4 text-sm" aria-label={t("Legend")}>
          <li className="flex items-center gap-1.5">
            <span aria-hidden className="inline-block size-2.5 rounded-sm bg-series-1" /> {t("Created|tickets")}
          </li>
          <li className="flex items-center gap-1.5">
            <span aria-hidden className="inline-block size-2.5 rounded-sm bg-series-2" /> {t("Resolved|tickets")}
          </li>
        </ul>
        <button type="button" className="text-sm text-primary underline-offset-4 hover:underline" onClick={() => setAsTable(!asTable)}>
          {asTable ? t("Show chart") : t("Show table")}
        </button>
      </div>
      {asTable ? (
        <div className="max-h-72 overflow-auto">
          <table className="w-full text-sm">
            <thead>
              <tr className="text-left text-muted-foreground">
                <th className="py-1 font-medium">{t("Day")}</th>
                <th className="py-1 text-right font-medium">{t("Created|tickets")}</th>
                <th className="py-1 text-right font-medium">{t("Resolved|tickets")}</th>
              </tr>
            </thead>
            <tbody className="tabular-nums">
              {daily.map((d) => (
                <tr key={d.date} className="border-t even:bg-muted/70">
                  <td className="py-1">{fullFormat.format(asDate(d))}</td>
                  <td className="py-1 text-right">{d.created}</td>
                  <td className="py-1 text-right">{d.resolved}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <div className="relative">
          <div className="flex gap-2">
            <div className="flex flex-col justify-between text-right text-xs tabular-nums text-muted-foreground" style={{ height }}>
              <span>{max}</span>
              <span>0</span>
            </div>
            <svg role="img" aria-label={t("Work items created and resolved per day")} viewBox={`0 0 100 ${height}`} preserveAspectRatio="none" className="w-full" style={{ height }} onMouseLeave={() => setHover(null)}>
              <line x1={0} x2={100} y1={0} y2={0} className="stroke-border" strokeWidth={1} vectorEffect="non-scaling-stroke" />
              <line x1={0} x2={100} y1={height / 2} y2={height / 2} className="stroke-border" strokeWidth={1} vectorEffect="non-scaling-stroke" strokeDasharray="2 3" />
              {daily.map((d, i) => {
                const center = slot * i + slot / 2;
                return (
                  <g key={d.date} onMouseEnter={() => setHover(i)}>
                    {hover === i && <rect x={slot * i} y={0} width={slot} height={height} className="fill-muted" />}
                    <rect x={center - bar - gap / 2} y={height - y(d.created)} width={bar} height={y(d.created)} rx={0.6} className="fill-series-1" />
                    <rect x={center + gap / 2} y={height - y(d.resolved)} width={bar} height={y(d.resolved)} rx={0.6} className="fill-series-2" />
                    {/* The hit target spans the whole day, wider than the bars. */}
                    <rect x={slot * i} y={0} width={slot} height={height} fill="transparent" />
                  </g>
                );
              })}
              <line x1={0} x2={100} y1={height} y2={height} className="stroke-muted-foreground" strokeWidth={1} vectorEffect="non-scaling-stroke" />
            </svg>
          </div>
          <div className="ml-8 flex justify-between text-xs text-muted-foreground">
            {daily
              .filter((_, i) => i % labelEvery === 0)
              .map((d) => (
                <span key={d.date}>{dayFormat.format(asDate(d))}</span>
              ))}
          </div>
          {shown && hover !== null && (
            <div
              role="status"
              className="pointer-events-none absolute top-0 rounded-md border bg-background px-3 py-2 text-sm shadow-md"
              style={{ left: `calc(2rem + ${Math.min(slot * hover, 70)}%)` }}
            >
              <p className="font-medium">{fullFormat.format(asDate(shown))}</p>
              <p className="tabular-nums">
                {t("Created|tickets")} {shown.created}
              </p>
              <p className="tabular-nums">
                {t("Resolved|tickets")} {shown.resolved}
              </p>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
