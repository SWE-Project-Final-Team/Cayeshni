import { describe, expect, it } from "vitest";
import type { GroupBalancesDto } from "@/lib/api/types";
import { createRequestIds } from "./api/request-id";
import { CURRENCY_OPTIONS, currencyApiName, currencyCode, currencyValueFromApi } from "./currency";
import { equalParts, toCents } from "./money-split";
import { paymentChoices } from "./settlements/payment-choices";

const sumCents = (amounts: number[]) => amounts.reduce((sum, n) => sum + toCents(n), 0);

/** The same "random" numbers on every run, so a failure can always be repeated. */
function numbers(seed: number) {
  let state = seed;
  return (max: number) => {
    state = (state * 48271) % 2147483647;
    return state % max;
  };
}

describe("equal split", () => {
  it("gives the extra cents to the first people", () => {
    expect(equalParts(100, 3)).toEqual([33.34, 33.33, 33.33]);
    expect(equalParts(0.01, 2)).toEqual([0.01, 0]);
    expect(equalParts(10, 0)).toEqual([]);
  });

  it("always adds up to the total, and shares differ by one cent at most", () => {
    const next = numbers(1);
    for (let i = 0; i < 2000; i++) {
      const cents = next(100_000_000);
      const parts = equalParts(cents / 100, 1 + next(30));
      expect(sumCents(parts)).toBe(cents);
      expect(toCents(Math.max(...parts)) - toCents(Math.min(...parts))).toBeLessThanOrEqual(1);
    }
  });
});

describe("who can pay whom", () => {
  const people = { ali: 70.1, bob: -100.1, cat: 30, dan: 0 };
  const balances: GroupBalancesDto = {
    groupId: "g",
    currency: "EGP",
    members: Object.entries(people).map(([userId, balance]) => ({
      userId,
      balance,
      paid: 0,
      share: 0,
      sent: 0,
      received: 0,
    })),
    suggestedPayments: [{ payerUserId: "bob", payeeUserId: "cat", amount: 30 }],
  };

  it("offers everyone who is owed to someone who owes, suggested people first", () => {
    expect(paymentChoices(balances, "bob")).toEqual({
      iPay: true,
      choices: [
        { userId: "cat", max: 30, suggested: true },
        { userId: "ali", max: 70.1, suggested: false },
      ],
    });
  });

  it("lets someone who is owed record what they received", () => {
    expect(paymentChoices(balances, "ali")).toEqual({
      iPay: false,
      choices: [{ userId: "bob", max: 70.1, suggested: false }],
    });
  });

  it("offers nobody to a settled person or a stranger", () => {
    expect(paymentChoices(balances, "dan").choices).toEqual([]);
    expect(paymentChoices(balances, "someone else").choices).toEqual([]);
  });
});

describe("sending the same request again", () => {
  it("keeps the id until the details change or it succeeds", () => {
    let count = 0;
    const ids = createRequestIds(() => `id-${++count}`);

    expect(ids.for({ amount: 10 })).toBe("id-1");
    expect(ids.for({ amount: 10 })).toBe("id-1");
    expect(ids.for({ amount: 11 })).toBe("id-2");
    ids.done();
    expect(ids.for({ amount: 11 })).toBe("id-3");
  });
});

describe("currency", () => {
  it("survives the trip to the API and back", () => {
    for (const { value } of CURRENCY_OPTIONS) {
      expect(currencyValueFromApi(currencyApiName(value))).toBe(value);
    }
    expect(currencyApiName(3)).toBe("EGP");
  });

  it("accepts the names that the API sends", () => {
    expect(currencyApiName("EGP")).toBe("EGP");
    expect(currencyCode("EGP")).toBe("EGP");
  });
});
