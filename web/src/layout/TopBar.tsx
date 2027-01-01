import { Link } from "@tanstack/react-router";
import { Bell, CircleUserRound, LogOut, Menu } from "lucide-react";
import { useCallback, useState } from "react";
import { useUnreadNotificationCount } from "@/api/queries";
import { DisclosureMenu } from "@/components/DisclosureMenu";
import { Button, buttonVariants } from "@/components/ui/button";
import { cn } from "@/lib/utils";
import { LanguageSelect } from "@/i18n/LanguageSelect";
import { ThemeSelect } from "@/theme/ThemeSelect";
import { ChatAvailability } from "@/chat/ChatAvailability";
import { MyAssignmentPause } from "@/assignment/MyAssignmentPause";
import { Brand } from "./Brand";
import { Count } from "./NavList";
import { NavDrawer } from "./Sidebar";
import type { Navigation } from "./navigation";
import { t } from "@/i18n/i18n";

function NotificationsLink() {
  const count = useUnreadNotificationCount().data ?? 0;
  return (
    <Link to="/notifications" title={t("Notifications")} className={cn(buttonVariants({ variant: "ghost", size: "icon" }), "relative [&_svg]:size-5 [&.active]:bg-accent")}>
      <Bell aria-hidden="true" />
      <span className="sr-only">{t("Notifications")}</span>
      {count > 0 && <Count count={count} label={t("unread")} className="absolute -top-0.5 -right-0.5" />}
    </Link>
  );
}

function UserMenu({ name, isStaff, onSignOut }: { name: string; isStaff: boolean; onSignOut: () => void }) {
  return (
    <DisclosureMenu
      variant="ghost"
      className="px-2 [&_svg]:first:size-5"
      ariaLabel={t("Account: {name}", { name })}
      label={
        <>
          <CircleUserRound aria-hidden="true" />
          <span className="hidden max-w-48 truncate font-normal sm:block">{name}</span>
        </>
      }
      panelClassName="right-0 w-60"
    >
      <p className="truncate border-b px-3 py-2 text-sm font-medium">{name}</p>
      <div className="flex items-center justify-between gap-3 px-3 py-2 text-sm">
        <span aria-hidden="true">{t("Theme")}</span>
        <ThemeSelect />
      </div>
      <div className="flex items-center justify-between gap-3 px-3 py-2 text-sm">
        <span aria-hidden="true">{t("Language")}</span>
        <LanguageSelect />
      </div>
      {isStaff && <ChatAvailability />}
      {isStaff && <MyAssignmentPause />}
      <Button variant="ghost" className="w-full justify-start px-3 font-normal" onClick={onSignOut}>
        <LogOut aria-hidden="true" />
        {t("Sign out")}
      </Button>
    </DisclosureMenu>
  );
}

interface TopBarProps {
  /** Undefined until it's known what this person may see. */
  navigation: Navigation | undefined;
  userName: string;
  onSignOut: () => void;
}

/** Notifications and the account, plus navigation where there's no sidebar: a menu button, or the portal's few links. */
export function TopBar({ navigation, userName, onSignOut }: TopBarProps) {
  const [drawer, setDrawer] = useState(false);
  const close = useCallback(() => setDrawer(false), []);
  const sidebar = navigation !== undefined && !navigation.portalOnly;
  return (
    <header className="sticky top-0 z-30 border-b bg-background">
      <div className={cn("mx-auto flex min-h-14 flex-wrap items-center gap-x-2 gap-y-1 px-4 sm:px-6", !sidebar && "max-w-6xl")}>
        {sidebar && (
          <Button variant="ghost" size="icon" className="-ml-2 lg:hidden [&_svg]:size-5" aria-label={t("Open navigation")} aria-haspopup="dialog" onClick={() => setDrawer(true)}>
            <Menu aria-hidden="true" />
          </Button>
        )}
        <div className={sidebar ? "lg:hidden" : "mr-4"}>
          <Brand />
        </div>
        {navigation?.portalOnly && (
          <nav aria-label={t("Main")} className="order-last flex w-full gap-1 pb-2 sm:order-none sm:w-auto sm:pb-0">
            {navigation.main
              .flatMap((s) => s.links)
              .map((l) => (
                <Link key={l.to} to={l.to} className={cn(buttonVariants({ variant: "ghost", size: "sm" }), "font-normal [&.active]:bg-accent [&.active]:font-medium [&.active]:text-accent-foreground")}>
                  {l.label}
                  {(l.count ?? 0) > 0 && <Count count={l.count ?? 0} label={t("waiting")} />}
                </Link>
              ))}
          </nav>
        )}
        <div className="ml-auto flex items-center gap-1">
          <NotificationsLink />
          <UserMenu name={userName} isStaff={navigation?.staff ?? false} onSignOut={onSignOut} />
        </div>
      </div>
      {drawer && sidebar && <NavDrawer navigation={navigation} onClose={close} />}
    </header>
  );
}
