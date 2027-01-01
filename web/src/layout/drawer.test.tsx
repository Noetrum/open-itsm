import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { LifeBuoy } from "lucide-react";
import { StrictMode, useState } from "react";
import { expect, it } from "vitest";
import { renderWithRouter } from "@/test/renderWithRouter";
import { NavDrawer } from "./Sidebar";

function Page() {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button onClick={() => setOpen(true)}>Menu</button>
      {open && <NavDrawer navigation={{ main: [{ title: "Main", links: [{ to: "/portal", label: "Portal", icon: LifeBuoy }] }], admin: [], portalOnly: false, staff: false }} onClose={() => setOpen(false)} />}
    </>
  );
}

it("closes with its button, Escape or a followed link", async () => {
  renderWithRouter(
    <StrictMode>
      <Page />
    </StrictMode>,
  );
  const user = userEvent.setup();
  const open = async () => {
    await user.click(await screen.findByRole("button", { name: "Menu" }));
    return screen.getByRole("dialog", { name: "Navigation" });
  };
  const gone = () => waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());

  await user.click(within(await open()).getByRole("button", { name: "Close navigation" }));
  await gone();
  (await open()).dispatchEvent(new Event("cancel", { cancelable: true }));
  await gone();
  await user.click(within(await open()).getByRole("link", { name: "Portal" }));
  await gone();
});
