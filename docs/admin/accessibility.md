# Accessibility and themes

Noetrum's web app is built to meet [WCAG 2.1](https://www.w3.org/TR/WCAG21/) level AA, the level the ADA's web rule for
state and local government names. It hasn't been audited independently, and there is no conformance report (VPAT)
yet; the [roadmap](../ROADMAP.md) lists what remains.

What's in place:

- **Keyboard:** controls are standard buttons, links and fields with a visible focus outline. The first Tab on a page offers **Skip to content**.
- **Screen readers:** each page has its own title and heading, and focus moves to that heading after navigation. A form
  with mistakes moves to the first one and reads its message.
- **Confirmations and messages:** deleting and revoking ask first, in a dialog that starts on **Cancel** and closes with
  Escape. Messages such as "Rule saved." are announced without moving focus; errors stay next to what caused them.
- **Contrast:** text keeps at least 4.5:1 against its background, and body and secondary text 7:1, in both themes.
- **Zoom and small screens:** pages reflow down to 320 pixels wide. The navigation moves behind a menu button. Wide tables scroll sideways within the page.

What you write matters too: use headings and descriptive link text in knowledge articles, and give fields and catalog
questions labels that make sense on their own.

## Theme

The **Theme** list in the account menu, at the top right of every page, switches between light and dark. **System**, the default, follows the
operating system. The choice is kept in that browser, not with the account, so it's set once per device.
