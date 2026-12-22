import { API_BASE } from "@/lib/api/config";

export type AuthResponse = {
  accessToken: string;
  emailConfirmed: boolean;
};

export class ServerUnavailableError extends Error {
  constructor() {
    super("We can't reach Cayeshni right now. Check your connection and try again.");
    this.name = "ServerUnavailableError";
  }
}

/** The backend may be asleep and need a few seconds to start. */
const RETRY_AFTER_MS = [1000, 2000, 4000, 8000];

const wait = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));

/**
 * Returns null only when the server says the session is over.
 * A lost connection or a sleeping server is not a sign-out, so that throws instead.
 */
export async function renewSession(pause = wait): Promise<AuthResponse | null> {
  for (let attempt = 0; ; attempt++) {
    const res = await fetch(`${API_BASE}/api/auth/refresh`, {
      method: "POST",
      credentials: "include",
    }).catch(() => null);

    if (res?.ok) return (await res.json()) as AuthResponse;
    if (res?.status === 401) return null;
    if (attempt === RETRY_AFTER_MS.length) throw new ServerUnavailableError();

    await pause(RETRY_AFTER_MS[attempt]);
  }
}
