import { NextRequest } from "next/server";
import { afterEach, expect, it, vi } from "vitest";
import { proxy } from "@/proxy";

afterEach(() => vi.unstubAllEnvs());

function forward(headers: Record<string, string>) {
  vi.stubEnv("INTERNAL_API_URL", "https://api.test");
  vi.stubEnv("API_PROXY_SECRET", "the secret");
  const response = proxy(new NextRequest("https://web.test/api/groups?page=2", { headers }));
  return {
    target: response.headers.get("x-middleware-rewrite"),
    sent: (name: string) => response.headers.get("x-middleware-request-" + name),
  };
}

it("forwards the path, the query and the cookie to the backend", () => {
  const { target, sent } = forward({ cookie: "refreshToken=abc" });
  expect(target).toBe("https://api.test/api/groups?page=2");
  expect(sent("cookie")).toBe("refreshToken=abc");
});

it("tells who the visitor is, and ignores what the visitor claims", () => {
  const { sent } = forward({
    "x-forwarded-for": "203.0.113.9, 10.0.0.1",
    "x-visitor-address": "198.51.100.7",
    "x-proxy-secret": "a guess",
  });
  expect(sent("x-visitor-address")).toBe("203.0.113.9");
  expect(sent("x-proxy-secret")).toBe("the secret");
});
