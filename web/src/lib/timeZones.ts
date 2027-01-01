/** IANA zones the browser knows, as suggestions; any id the server knows is accepted. */
export function zoneSuggestions(): string[] {
  try {
    return Intl.supportedValuesOf("timeZone");
  } catch {
    return [];
  }
}

/** The zone this device is set to. */
export const localZone = () => new Intl.DateTimeFormat().resolvedOptions().timeZone;
