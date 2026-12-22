import { NextResponse, type NextRequest } from "next/server";

export const config = { matcher: "/api/:path*" };

/** Sends /api to the backend, so the browser sees one site and sends the sign-in cookie. */
export function proxy(request: NextRequest) {
  const backend = process.env.INTERNAL_API_URL || "http://localhost:8080";
  const target = new URL(request.nextUrl.pathname + request.nextUrl.search, backend);

  // The backend only sees this server, so tell it who the visitor is. The secret proves it comes from here.
  const headers = new Headers(request.headers);
  headers.set("x-visitor-address", headers.get("x-forwarded-for")?.split(",")[0].trim() ?? "");
  headers.set("x-proxy-secret", process.env.API_PROXY_SECRET ?? "");

  return NextResponse.rewrite(target, { request: { headers } });
}
