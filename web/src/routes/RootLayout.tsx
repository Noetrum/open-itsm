import { Outlet, useRouterState } from "@tanstack/react-router";
import { useRef } from "react";
import { focusFirstError } from "@/a11y/focusFirstError";
import { usePageAnnouncements } from "@/a11y/usePageAnnouncements";
import { useMe, useMyApprovals, useMyChats } from "@/api/queries";
import { useAuth } from "@/auth/authContext";
import { Button } from "@/components/ui/button";
import { ConfirmDialog } from "@/components/ui/ConfirmDialog";
import { Toaster } from "@/components/ui/Toaster";
import { Announcements } from "@/announcements/Announcements";
import { ChatDuty } from "@/chat/ChatAvailability";
import { canAnswerChats } from "@/chat/chatModel";
import { NotificationLanguage } from "@/i18n/LanguageSelect";
import { pageLanguage } from "@/i18n/translatedPages";
import { Logo } from "@/layout/Brand";
import { navigationFor } from "@/layout/navigation";
import { Sidebar } from "@/layout/Sidebar";
import { TopBar } from "@/layout/TopBar";
import { cn } from "@/lib/utils";
import { t } from "@/i18n/i18n";

/** The page area: where the skip link goes, and where a new page or a form's mistakes are announced. */
function Main({ wide }: { wide: boolean }) {
  const main = useRef<HTMLElement>(null);
  // The resolved location, not the requested one: the old page stays up while the new one's code loads.
  const path = useRouterState({ select: (s) => s.resolvedLocation?.pathname });
  usePageAnnouncements(main, path);
  return (
    <main id="main" ref={main} lang={pageLanguage(path)} tabIndex={-1} onSubmit={focusFirstError} className={cn("mx-auto w-full px-4 py-6 sm:px-6", wide ? "max-w-[100rem]" : "max-w-6xl")}>
      <Outlet />
    </main>
  );
}

function SignedOut({ error, onSignIn }: { error: string | undefined; onSignIn: () => void }) {
  return (
    <main className="grid min-h-screen place-items-center bg-gradient-to-br from-nav to-primary p-6">
      <div className="grid w-full max-w-sm gap-6 rounded-xl bg-background p-8 text-center shadow-xl">
        <div className="grid justify-items-center gap-3">
          <Logo className="size-12" />
          <div>
            <h1 className="text-2xl font-semibold tracking-tight">Noetrum</h1>
            <p className="text-sm text-muted-foreground">{t("IT service management")}</p>
          </div>
        </div>
        {error && (
          <p role="alert" className="text-sm text-destructive">
            {error}
          </p>
        )}
        <Button className="h-10 w-full" onClick={onSignIn}>
          {t("Sign in")}
        </Button>
        <p className="text-xs text-muted-foreground">{t("You'll continue on your organization's sign-in page.")}</p>
      </div>
    </main>
  );
}

function SignedIn({ userName, onSignOut }: { userName: string; onSignOut: () => void }) {
  const me = useMe();
  const approvals = useMyApprovals();
  const chats = useMyChats(canAnswerChats(me.data));
  const navigation = me.isPending ? undefined : navigationFor(me.data, approvals.data?.length ?? 0, chats.data);
  const sidebar = navigation !== undefined && !navigation.portalOnly;
  return (
    <div className="flex min-h-screen">
      {/* A button rather than a #main link, which the router would treat as navigation. */}
      <button
        type="button"
        className="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-md focus:bg-background focus:px-4 focus:py-2 focus:text-sm focus:font-medium focus:text-foreground"
        onClick={() => document.getElementById("main")?.focus()}
      >
        {t("Skip to content")}
      </button>
      {sidebar && <Sidebar navigation={navigation} />}
      <div className="min-w-0 flex-1">
        <TopBar navigation={navigation} userName={userName} onSignOut={onSignOut} />
        <Announcements />
        <Main wide={sidebar} />
      </div>
      <NotificationLanguage />
      <ChatDuty />
      <ConfirmDialog />
      <Toaster />
    </div>
  );
}

export function RootLayout() {
  const { state, signIn, signOut } = useAuth();

  if (state.status === "loading") {
    return (
      <p role="status" className="grid min-h-screen place-items-center text-muted-foreground">
        {t("Signing in…")}
      </p>
    );
  }
  if (state.status === "signedOut") return <SignedOut error={state.error} onSignIn={() => void signIn()} />;
  const { name, preferred_username } = state.user.profile;
  return <SignedIn userName={name ?? preferred_username ?? t("Account")} onSignOut={() => void signOut()} />;
}
