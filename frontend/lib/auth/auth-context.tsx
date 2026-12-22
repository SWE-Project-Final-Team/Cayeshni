"use client";

import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from "react";
import {
  apiJson,
  ApiError,
  isDefaultProfilePicture,
  setAccessTokenRefreshHandler,
  setSessionInvalidationHandler,
} from "@/lib/api/client";
import { clearPostAuthRedirect } from "@/lib/auth/post-auth-redirect";
import {
  renewSession,
  ServerUnavailableError,
  type AuthResponse,
} from "@/lib/auth/renew-session";
import { currencyValueFromApi } from "@/lib/currency";
import { parseEmailConfirmed } from "@/lib/jwt";

const ACCOUNT_EMAIL_KEY = "cayeshni_account_email";
/** Set until the server confirms a sign-out, so a lost request can't bring the session back. */
const SIGNING_OUT_KEY = "cayeshni_signing_out";

export type UserProfile = {
  id: string;
  name: string;
  email: string;
  profilePictureUrl: string;
  preferredCurrency: number;
  createdAt: string;
};

type AuthContextValue = {
  accessToken: string | null;
  emailConfirmed: boolean;
  /** Email from profile or last login/register (for resend when profile is not loaded yet). */
  accountEmail: string | null;
  profile: UserProfile | null;
  bootstrapping: boolean;
  /** The server did not answer at startup, so we don't know yet if the person is signed in. */
  serverUnavailable: boolean;
  retryStart: () => void;
  login: (email: string, password: string) => Promise<void>;
  register: (input: {
    email: string;
    name: string;
    password: string;
    preferredCurrency: number;
  }) => Promise<void>;
  logout: () => Promise<void>;
  /** Throws when the server can't be reached, because then the other devices are still signed in. */
  logoutAll: () => Promise<void>;
  refreshSession: () => Promise<string | null>;
  loadProfile: () => Promise<void>;
  apiErrorMessage: (e: unknown) => string;
};

const AuthContext = createContext<AuthContextValue | null>(null);

async function signOutOnServer(): Promise<void> {
  localStorage.setItem(SIGNING_OUT_KEY, "1");
  await apiJson("/api/auth/logout", { method: "POST" });
  localStorage.removeItem(SIGNING_OUT_KEY);
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [accessToken, setAccessToken] = useState<string | null>(null);
  const [emailConfirmed, setEmailConfirmed] = useState(false);
  const [profile, setProfile] = useState<UserProfile | null>(null);
  const [accountEmail, setAccountEmail] = useState<string | null>(null);
  const [bootstrapping, setBootstrapping] = useState(true);
  const [serverUnavailable, setServerUnavailable] = useState(false);
  const [startAttempt, setStartAttempt] = useState(0);

  const persistAccountEmail = useCallback((email: string | null) => {
    if (email) {
      const t = email.trim();
      sessionStorage.setItem(ACCOUNT_EMAIL_KEY, t);
      setAccountEmail(t);
    } else {
      sessionStorage.removeItem(ACCOUNT_EMAIL_KEY);
      setAccountEmail(null);
    }
  }, []);

  useEffect(() => {
    const stored = sessionStorage.getItem(ACCOUNT_EMAIL_KEY);
    if (stored) setAccountEmail(stored);
  }, []);

  const applyToken = useCallback((token: string, confirmed?: boolean) => {
    setAccessToken(token);
    setEmailConfirmed(
      confirmed !== undefined ? confirmed : parseEmailConfirmed(token)
    );
  }, []);

  const clearToken = useCallback(() => {
    sessionStorage.removeItem(ACCOUNT_EMAIL_KEY);
    clearPostAuthRedirect();
    setAccessToken(null);
    setEmailConfirmed(false);
    setProfile(null);
    setAccountEmail(null);
  }, []);

  const renew = useCallback(async (): Promise<string | null> => {
    const data = await renewSession();
    if (!data) return null;
    applyToken(data.accessToken, data.emailConfirmed);
    return data.accessToken;
  }, [applyToken]);

  const refreshSession = useCallback(() => renew().catch(() => null), [renew]);

  useEffect(() => {
    setAccessTokenRefreshHandler(renew);
    return () => setAccessTokenRefreshHandler(null);
  }, [renew]);

  // Global client-side error handlers to prevent unhandled exceptions from
  // bubbling to the Next router and showing the "This page couldn’t load" UI.
  useEffect(() => {
    const onError = (ev: ErrorEvent) => {
      console.error("Unhandled error:", ev.error ?? ev.message, ev);
      // swallow to avoid Next.js full-page crash; ErrorBoundary will show retry UI.
      // Note: still surface to telemetry if available.
      ev.preventDefault();
    };

    const onRejection = (ev: PromiseRejectionEvent) => {
      console.error("Unhandled promise rejection:", ev.reason);
      ev.preventDefault();
    };

    window.addEventListener("error", onError);
    window.addEventListener("unhandledrejection", onRejection as EventListener);
    return () => {
      window.removeEventListener("error", onError);
      window.removeEventListener("unhandledrejection", onRejection as EventListener);
    };
  }, []);

  useEffect(() => {
    setSessionInvalidationHandler(() => {
      clearToken();
    });
    return () => setSessionInvalidationHandler(null);
  }, [clearToken]);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        if (localStorage.getItem(SIGNING_OUT_KEY)) await signOutOnServer();
        else await renew();
      } catch {
        if (!cancelled) setServerUnavailable(true);
      } finally {
        if (!cancelled) setBootstrapping(false);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [renew, startAttempt]);

  const retryStart = useCallback(() => {
    setServerUnavailable(false);
    setBootstrapping(true);
    setStartAttempt((n) => n + 1);
  }, []);

  const loadProfile = useCallback(async () => {
    if (!accessToken) return;
    try {
      const raw = await apiJson<UserProfile & { preferredCurrency?: string | number }>(
        "/api/users/me",
        {
          accessToken,
        }
      );
      const pic = (raw.profilePictureUrl ?? "").trim();
      const me: UserProfile = {
        ...raw,
        preferredCurrency: currencyValueFromApi(raw.preferredCurrency),
        profilePictureUrl: isDefaultProfilePicture(pic) ? "" : pic,
      };
      setProfile(me);
      if (me.email) persistAccountEmail(me.email);
    } catch {
      setProfile(null);
    }
  }, [accessToken, persistAccountEmail]);

  useEffect(() => {
    if (accessToken) {
      void loadProfile();
    } else {
      setProfile(null);
    }
  }, [accessToken, loadProfile]);

  const login = useCallback(
    async (email: string, password: string) => {
      const data = await apiJson<AuthResponse>("/api/auth/login", {
        method: "POST",
        json: { email, password },
      });
      localStorage.removeItem(SIGNING_OUT_KEY);
      applyToken(data.accessToken, data.emailConfirmed);
      persistAccountEmail(email);
    },
    [applyToken, persistAccountEmail]
  );

  const register = useCallback(
    async (input: {
      email: string;
      name: string;
      password: string;
      preferredCurrency: number;
    }) => {
      const data = await apiJson<AuthResponse>("/api/auth/register", {
        method: "POST",
        json: input,
      });
      localStorage.removeItem(SIGNING_OUT_KEY);
      applyToken(data.accessToken, data.emailConfirmed);
      persistAccountEmail(input.email);
    },
    [applyToken, persistAccountEmail]
  );

  const logout = useCallback(async () => {
    clearToken();
    try {
      await signOutOnServer();
    } catch {
      /* tried again at the next start */
    }
  }, [clearToken]);

  const logoutAll = useCallback(async () => {
    await apiJson("/api/auth/logout-all", { method: "POST", accessToken });
    clearToken();
  }, [accessToken, clearToken]);

  const apiErrorMessage = useCallback((e: unknown) => {
    if (e instanceof ApiError) {
      if (e.status >= 500) return new ServerUnavailableError().message;
      const b = e.body as { error?: string; message?: string } | string;
      if (typeof b === "string") return b;
      if (b && typeof b === "object") {
        if (typeof b.error === "string") return b.error;
        if (typeof b.message === "string") return b.message;
      }
      return `Error (${e.status})`;
    }
    if (e instanceof Error) return e.message;
    return "Something went wrong.";
  }, []);

  const value = useMemo(
    () => ({
      accessToken,
      emailConfirmed,
      accountEmail,
      profile,
      bootstrapping,
      serverUnavailable,
      retryStart,
      login,
      register,
      logout,
      logoutAll,
      refreshSession,
      loadProfile,
      apiErrorMessage,
    }),
    [
      accessToken,
      emailConfirmed,
      accountEmail,
      profile,
      bootstrapping,
      serverUnavailable,
      retryStart,
      login,
      register,
      logout,
      logoutAll,
      refreshSession,
      loadProfile,
      apiErrorMessage,
    ]
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth() {
  const ctx = useContext(AuthContext);
  if (!ctx) {
    throw new Error("useAuth must be used within AuthProvider");
  }
  return ctx;
}
