import { Link, useRouterState } from "@tanstack/react-router";
import { ChevronDown } from "lucide-react";
import { useId, useState } from "react";
import { cn } from "@/lib/utils";
import type { Navigation, NavLink, NavSection } from "./navigation";
import { t } from "@/i18n/i18n";

const item =
  "flex items-center gap-3 rounded-md px-3 py-2 text-sm text-nav-foreground/85 transition-colors hover:bg-white/10 hover:text-nav-foreground [&_svg]:size-4 [&_svg]:shrink-0";

export function Count({ count, label, className }: { count: number; label: string; className?: string }) {
  return (
    <span className={cn("rounded-full bg-amber-400 px-1.5 py-0.5 text-xs leading-none font-semibold text-amber-950", className)} aria-label={`${count} ${label}`}>
      {count > 99 ? "99+" : count}
    </span>
  );
}

function Item({ link, compact }: { link: NavLink; compact: boolean }) {
  const Icon = link.icon;
  return (
    <li>
      <Link
        to={link.to}
        title={compact ? link.label : undefined}
        className={cn(item, "relative [&.active]:bg-white/15 [&.active]:font-medium [&.active]:text-nav-foreground", compact && "justify-center px-0")}
      >
        <Icon aria-hidden="true" />
        <span className={compact ? "sr-only" : "min-w-0 truncate"}>{link.label}</span>
        {(link.count ?? 0) > 0 && <Count count={link.count ?? 0} label={t("waiting")} className={compact ? "absolute top-0 right-0" : "ml-auto"} />}
      </Link>
    </li>
  );
}

function Section({ section, compact }: { section: NavSection; compact: boolean }) {
  return (
    <div>
      <p aria-hidden="true" className={cn("px-3 pb-1 text-xs font-medium text-nav-foreground/75", compact && "sr-only")}>
        {section.title}
      </p>
      <ul aria-label={section.title} className="grid gap-0.5">
        {section.links.map((link) => (
          <Item key={link.to} link={link} compact={compact} />
        ))}
      </ul>
    </div>
  );
}

/** The sidebar's links. Admin pages stay folded away until asked for, or while you're on one. */
export function NavList({ navigation, compact = false }: { navigation: Navigation; compact?: boolean }) {
  const id = useId();
  const path = useRouterState({ select: (s) => s.location.pathname });
  const onAdminPage = navigation.admin.some((s) => s.links.some((l) => path === l.to || path.startsWith(`${l.to}/`)));
  const [chosen, setChosen] = useState<boolean | null>(null);
  const open = chosen ?? onAdminPage;

  return (
    <nav aria-label={t("Main")} className="grid content-start gap-5 px-3 py-4">
      {navigation.main.map((s) => (
        <Section key={s.title} section={s} compact={compact} />
      ))}
      {navigation.admin.length > 0 && (
        <div className="grid gap-3 border-t border-white/15 pt-4">
          <button type="button" aria-expanded={open} aria-controls={open ? id : undefined} className={cn(item, "w-full cursor-pointer", compact && "justify-center gap-1 px-0 text-xs")} onClick={() => setChosen(!open)}>
            <span>{t("Admin")}</span>
            <ChevronDown aria-hidden="true" className={cn("transition-transform", !compact && "ml-auto", open && "rotate-180")} />
          </button>
          {open && (
            <div id={id} className="grid gap-4">
              {navigation.admin.map((s) => (
                <Section key={s.title} section={s} compact={compact} />
              ))}
            </div>
          )}
        </div>
      )}
    </nav>
  );
}
