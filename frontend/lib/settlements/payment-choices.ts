import type { GroupBalancesDto } from "@/lib/api/types";

export type PaymentChoice = {
  userId: string;
  /** The most that can be recorded with this person. */
  max: number;
  /** One of the payments that the server suggests to settle the whole group. */
  suggested: boolean;
};

/**
 * Who this person can settle with: people who are owed when they owe, and people who owe when
 * they are owed. Suggested people come first.
 */
export function paymentChoices(
  balances: GroupBalancesDto,
  selfId: string
): { iPay: boolean; choices: PaymentChoice[] } {
  const own = balances.members.find((m) => m.userId === selfId)?.balance ?? 0;
  const iPay = own < 0;

  const suggested = new Set(
    balances.suggestedPayments
      .filter((p) => (iPay ? p.payerUserId : p.payeeUserId) === selfId)
      .map((p) => (iPay ? p.payeeUserId : p.payerUserId))
  );

  const choices = balances.members
    .filter((m) => m.balance * own < 0)
    .map((m) => ({
      userId: m.userId,
      max: Math.min(Math.abs(own), Math.abs(m.balance)),
      suggested: suggested.has(m.userId),
    }))
    .sort((a, b) => Number(b.suggested) - Number(a.suggested) || b.max - a.max);

  return { iPay, choices };
}
