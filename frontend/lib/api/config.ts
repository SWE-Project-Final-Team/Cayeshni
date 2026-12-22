/** Empty means the web app's own address, which forwards /api to the backend (see proxy.ts). */
export const API_BASE = process.env.NEXT_PUBLIC_API_URL ?? "";
