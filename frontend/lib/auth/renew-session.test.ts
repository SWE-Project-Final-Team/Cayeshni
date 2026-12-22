import { afterEach, expect, it, vi } from "vitest";
import { renewSession, ServerUnavailableError } from "./renew-session";

const session = { accessToken: "token", emailConfirmed: true };
const signedIn = () => Response.json(session);
const status = (code: number) => () => new Response("", { status: code });
const offline = () => Promise.reject(new TypeError("Failed to fetch"));

/** Answers the calls one after another, and repeats the last answer. */
function server(...answers: (() => Response | Promise<Response>)[]) {
  const fetch = vi.fn(async () => (answers.length > 1 ? answers.shift()! : answers[0])());
  vi.stubGlobal("fetch", fetch);
  return fetch;
}

const noPause = async () => {};

afterEach(() => vi.unstubAllGlobals());

it("returns the new session", async () => {
  server(signedIn);
  expect(await renewSession(noPause)).toEqual(session);
});

it("returns null at once when the session is over", async () => {
  const fetch = server(status(401));
  expect(await renewSession(noPause)).toBeNull();
  expect(fetch).toHaveBeenCalledTimes(1);
});

it("waits for a sleeping server or a lost connection", async () => {
  server(status(502), offline, status(500), signedIn);
  expect(await renewSession(noPause)).toEqual(session);
});

it("never calls it a sign-out when the server does not answer", async () => {
  for (const answer of [status(502), status(429), offline]) {
    server(answer);
    await expect(renewSession(noPause)).rejects.toBeInstanceOf(ServerUnavailableError);
  }
});
