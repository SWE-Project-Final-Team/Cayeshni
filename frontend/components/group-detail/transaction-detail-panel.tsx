"use client";

import type { TransactionDto } from "@/lib/api/types";
import { currencyCode } from "@/lib/currency";

type Roster = { userId: string; displayName: string }[];

type Props = {
  listRow: TransactionDto | null;
  roster: Roster;
  selfUserId?: string;
  categoryDisplay: string;
};

function rosterName(roster: Roster, userId: string, selfId?: string): string {
  if (selfId && userId === selfId) return "You";
  return roster.find((r) => r.userId === userId)?.displayName ?? userId.slice(0, 8);
}

export function TransactionDetailPanel({
  listRow,
  roster,
  selfUserId,
  categoryDisplay,
}: Props) {
  if (!listRow) {
    return (
      <div className="rounded-2xl border border-outline-variant/90 bg-surface-container-lowest p-xl shadow-[0_8px_28px_rgba(0,0,0,0.08)] dark:shadow-[0_8px_28px_rgba(0,0,0,0.3)] min-h-[220px] w-full flex flex-col items-stretch justify-center gap-sm text-center">
        <span className="material-symbols-outlined text-4xl text-on-surface-variant/50 self-center">
          info
        </span>
        <p className="font-body-md text-on-surface-variant w-full max-w-none">
          Select an expense from the list to see its details.
        </p>
      </div>
    );
  }

  const curLabel = currencyCode(listRow.currency);
  const payerName = rosterName(roster, listRow.paidByUserId, selfUserId);

  return (
    <div className="rounded-2xl border border-outline-variant/90 bg-surface-container-lowest overflow-hidden shadow-[0_8px_28px_rgba(0,0,0,0.08)] dark:shadow-[0_8px_28px_rgba(0,0,0,0.3)] min-h-[320px] flex flex-col">
      <div className="border-t-4 border-secondary bg-gradient-to-br from-surface-container-high/50 to-transparent px-lg pt-md pb-sm">
        <div className="flex items-center gap-sm">
          <span className="material-symbols-outlined text-secondary text-[26px]">receipt</span>
          <h3 className="font-headline-md text-headline-md text-on-surface">
            Transaction details
          </h3>
        </div>
      </div>

      <div className="p-lg space-y-md flex-1">
      <dl className="space-y-sm font-body-md text-on-surface">
        <div className="flex justify-between gap-md">
          <dt className="text-on-surface-variant">Description</dt>
          <dd className="font-semibold text-right min-w-0">
            {listRow.description?.trim() || "—"}
          </dd>
        </div>
        <div className="flex justify-between gap-md">
          <dt className="text-on-surface-variant">Paid by</dt>
          <dd className="font-semibold text-right">{payerName}</dd>
        </div>
        <div className="flex justify-between gap-md">
          <dt className="text-on-surface-variant">Total</dt>
          <dd className="font-financial-xl text-[1.25rem] text-secondary tabular-nums">
            {curLabel} {listRow.totalAmount.toFixed(2)}
          </dd>
        </div>
        <div className="flex justify-between gap-md">
          <dt className="text-on-surface-variant">Category</dt>
          <dd className="text-right">{categoryDisplay}</dd>
        </div>
        <div className="flex justify-between gap-md">
          <dt className="text-on-surface-variant">When</dt>
          <dd className="text-right text-sm tabular-nums">
            {new Date(listRow.createdAt).toLocaleString(undefined, {
              dateStyle: "medium",
              timeStyle: "short",
            })}
          </dd>
        </div>
      </dl>
      </div>
    </div>
  );
}
