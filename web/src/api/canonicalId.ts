/**
 * An id the way the server writes it: lower case with hyphens. Fields keep an id as it was sent, which may be in capitals, without
 * hyphens or in braces. Text that isn't an id is returned as it is.
 */
export function canonicalId(id: string): string {
  const digits = /^[{(]?([0-9a-f]{8})-?([0-9a-f]{4})-?([0-9a-f]{4})-?([0-9a-f]{4})-?([0-9a-f]{12})[)}]?$/i.exec(id.trim());
  return digits ? digits.slice(1).join("-").toLowerCase() : id;
}
