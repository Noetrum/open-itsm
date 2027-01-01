import { useRouterState } from "@tanstack/react-router";
import { PanelLeftClose, PanelLeftOpen, X } from "lucide-react";
import { useEffect, useState } from "react";
import { useModalDialog } from "@/components/ui/useModalDialog";
import { cn } from "@/lib/utils";
import { Brand } from "./Brand";
import { readCollapsed, saveCollapsed } from "./collapsed";
import { NavList } from "./NavList";
import type { Navigation } from "./navigation";
import { t } from "@/i18n/i18n";

const iconButton = "grid size-9 cursor-pointer place-items-center rounded-md text-nav-foreground/85 hover:bg-white/10 hover:text-nav-foreground [&_svg]:size-4";

/** The console's navigation on wide screens; narrower ones get NavDrawer. */
export function Sidebar({ navigation }: { navigation: Navigation }) {
  const [collapsed, setCollapsed] = useState(readCollapsed);
  return (
    <div className={cn("sticky top-0 hidden h-screen shrink-0 flex-col bg-nav text-nav-foreground lg:flex", collapsed ? "w-18" : "w-60")}>
      <div className={cn("flex h-14 shrink-0 items-center border-b border-white/15 px-5", collapsed && "justify-center px-0")}>
        <Brand compact={collapsed} />
      </div>
      <div className="min-h-0 flex-1 overflow-y-auto">
        <NavList navigation={navigation} compact={collapsed} />
      </div>
      <div className="flex shrink-0 justify-center border-t border-white/15 p-2">
        <button
          type="button"
          className={cn(iconButton, !collapsed && "ml-auto")}
          aria-label={collapsed ? t("Expand the sidebar") : t("Collapse the sidebar")}
          title={collapsed ? t("Expand the sidebar") : t("Collapse the sidebar")}
          onClick={() => {
            saveCollapsed(!collapsed);
            setCollapsed(!collapsed);
          }}
        >
          {collapsed ? <PanelLeftOpen aria-hidden="true" /> : <PanelLeftClose aria-hidden="true" />}
        </button>
      </div>
    </div>
  );
}

/** The same links on small screens, over the page. Following one closes it. */
export function NavDrawer({ navigation, onClose }: { navigation: Navigation; onClose: () => void }) {
  const dialog = useModalDialog();
  const path = useRouterState({ select: (s) => s.location.pathname });
  const [openedAt] = useState(path);

  useEffect(() => {
    if (path !== openedAt) onClose();
  }, [path, openedAt, onClose]);

  return (
    <dialog
      ref={dialog}
      aria-label={t("Navigation")}
      className="m-0 h-dvh max-h-none w-72 max-w-[85vw] overflow-y-auto bg-nav text-nav-foreground backdrop:bg-black/50"
      // Escape. Not onClose, which the effect's own clean-up fires too.
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
      onClick={(e) => {
        // Outside the panel, or a link: one to the page you're on changes no path.
        if (e.target === e.currentTarget || (e.target as Element).closest("a")) onClose();
      }}
    >
      <div className="flex h-14 items-center justify-between border-b border-white/15 pr-2 pl-5">
        <Brand />
        <button type="button" className={iconButton} aria-label={t("Close navigation")} onClick={onClose}>
          <X aria-hidden="true" />
        </button>
      </div>
      <NavList navigation={navigation} />
    </dialog>
  );
}
