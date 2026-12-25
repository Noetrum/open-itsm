/**
 * The post-login destination, restricted to same-origin paths so a crafted sign-in state can't
 * redirect elsewhere (`//evil.example` and `/\evil.example` are protocol-relative in browsers).
 */
export function safeReturnPath(value: unknown): string {
  if (typeof value !== "string" || !value.startsWith("/") || value.startsWith("//") || value.startsWith("/\\")) return "/";
  return value;
}
