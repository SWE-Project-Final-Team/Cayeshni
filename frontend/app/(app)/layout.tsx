"use client";

import { useRouter } from "next/navigation";
import { useEffect } from "react";
import { MoneyLoadingScreen } from "@/components/money-loading-screen";
import { AppShell } from "@/components/layout/AppShell";
import { useAuth } from "@/lib/auth/auth-context";
import { sanitizePostAuthPath } from "@/lib/auth/post-auth-redirect";

export default function AppGroupLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  const { accessToken, emailConfirmed, bootstrapping, serverUnavailable, retryStart } = useAuth();
  const router = useRouter();

  useEffect(() => {
    if (bootstrapping || (serverUnavailable && !accessToken)) return;
    if (typeof window === "undefined") return;
    const path = window.location.pathname + window.location.search;
    const safe = sanitizePostAuthPath(path) ?? "/dashboard";

    if (!accessToken) {
      router.replace(`/login?next=${encodeURIComponent(safe)}`);
      return;
    }

    if (!emailConfirmed) {
      router.replace(
        `/login?pendingVerification=1&next=${encodeURIComponent(safe)}`
      );
    }
  }, [bootstrapping, serverUnavailable, accessToken, emailConfirmed, router]);

  if (bootstrapping) {
    return (
      <MoneyLoadingScreen message="Securing your session and balances…" />
    );
  }

  if (serverUnavailable && !accessToken) {
    return (
      <main className="flex min-h-dvh flex-col items-center justify-center gap-4 px-6 text-center">
        <h1 className="text-xl font-semibold">We can&apos;t reach Cayeshni right now</h1>
        <p>You&apos;re not signed out. Check your connection and try again.</p>
        <button type="button" onClick={retryStart} className="min-h-11 rounded-lg border px-5 font-medium">
          Try again
        </button>
      </main>
    );
  }

  if (!accessToken || !emailConfirmed) {
    return null;
  }

  return <AppShell>{children}</AppShell>;
}
