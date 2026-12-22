import { describe, expect, it } from "vitest";
import type { SettlementDto, TransactionDetailDto, TransactionDto } from "@/lib/api/types";
import { CURRENCY_OPTIONS, currencyApiName, currencyCode, currencyValueFromApi } from "./currency";
import { computeMemberNetBalances, simplifyToTransferEdges } from "./group-net-balances";
import { equalParts, toCents } from "./money-split";
import { buildAllocationsFifo, maxSettleableTowardPayee } from "./settlements/build-allocations";

const sumCents = (amounts: number[]) => amounts.reduce((sum, n) => sum + toCents(n), 0);

/** The same "random" numbers on every run, so a failure can always be repeated. */
function numbers(seed: number) {
  let state = seed;
  return (max: number) => {
    state = (state * 48271) % 2147483647;
    return state % max;
  };
}

function expense(paidBy: string, shares: Record<string, number>): TransactionDto {
  const amounts = Object.values(shares);
  return {
    id: "t",
    groupId: "g",
    paidByUserId: paidBy,
    paidByDisplayName: paidBy,
    totalAmount: sumCents(amounts) / 100,
    currency: 3,
    category: 0,
    description: null,
    createdAt: "2026-01-01T00:00:00Z",
    members: Object.entries(shares).map(([userId, amountOwed]) => ({ userId, amountOwed })),
  };
}

function detail(id: string, createdAt: string, remainingOwed: number): TransactionDetailDto {
  return {
    id,
    groupId: "g",
    paidByUserId: "ali",
    totalAmount: 100,
    currency: 3,
    category: 0,
    description: null,
    createdAt,
    members: [{ userId: "bob", totalOwed: 100, settledAmount: 100 - remainingOwed, remainingOwed }],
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

describe("balances", () => {
  it("follow paid − own share + sent − received", () => {
    const paid = { payerUserId: "bob", payeeUserId: "ali", amount: 10 } as SettlementDto;
    const net = computeMemberNetBalances(
      ["ali", "bob", "cat"],
      [expense("ali", { ali: 30, bob: 30, cat: 30 })],
      [paid]
    );
    expect(Object.fromEntries(net)).toEqual({ ali: 50, bob: -20, cat: -30 });
  });

  it("are cleared exactly by the suggested payments", () => {
    const next = numbers(7);
    const people = ["a", "b", "c", "d", "e"];
    for (let round = 0; round < 200; round++) {
      const expenses = Array.from({ length: 1 + next(8) }, () => {
        const parts = equalParts((1 + next(500_000)) / 100, people.length);
        return expense(people[next(5)], Object.fromEntries(people.map((p, i) => [p, parts[i]])));
      });
      const net = computeMemberNetBalances(people, expenses, []);
      expect(sumCents([...net.values()])).toBe(0);

      const left = new Map([...net].map(([id, amount]) => [id, toCents(amount)]));
      const payments = simplifyToTransferEdges(net);
      for (const { from, to, amount } of payments) {
        expect(amount).toBeGreaterThan(0);
        left.set(from, left.get(from)! + toCents(amount));
        left.set(to, left.get(to)! - toCents(amount));
      }
      expect([...left.values()].every((cents) => cents === 0)).toBe(true);
      expect(payments.length).toBeLessThan(people.length);
    }
  });
});

describe("recording a payment", () => {
  const newer = detail("newer", "2026-02-01T00:00:00Z", 20);
  const older = detail("older", "2026-01-01T00:00:00Z", 10.1);

  it("covers the oldest expense first", () => {
    expect(buildAllocationsFifo([newer, older], "bob", 15.15)).toEqual([
      { transactionId: "older", debtorUserId: "bob", allocatedAmount: 10.1 },
      { transactionId: "newer", debtorUserId: "bob", allocatedAmount: 5.05 },
    ]);
  });

  it("never covers more than what is owed", () => {
    const parts = buildAllocationsFifo([newer, older], "bob", 500);
    expect(sumCents(parts.map((p) => p.allocatedAmount))).toBe(3010);
    expect(maxSettleableTowardPayee([newer, older], "bob")).toBe(30.1);
    expect(buildAllocationsFifo([newer], "someone else", 5)).toEqual([]);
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
