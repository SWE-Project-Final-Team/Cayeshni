"use client";

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { apiJson } from "@/lib/api/client";
import { createRequestIds } from "@/lib/api/request-id";
import type {
  GroupBalancesDto,
  GroupDetailDto,
  GroupDto,
  SettlementDto,
} from "@/lib/api/types";
import { ListboxSelect } from "@/components/listbox-select";
import ErrorBoundary from "@/components/error-boundary";
import { ConfirmDialog } from "@/components/confirm-dialog";
import { owedAmountClass, oweAmountClass } from "@/lib/balance-tone";
import { currencyApiName, currencyCode, currencyValueFromApi } from "@/lib/currency";
import { useAuth } from "@/lib/auth/auth-context";
import { paymentChoices } from "@/lib/settlements/payment-choices";

function displayName(
  members: { userId: string; displayName: string }[] | undefined,
  userId: string
): string {
  const m = members?.find((x) => x.userId === userId);
  return m?.displayName ?? "Former member";
}

export default function SettlementsPage() {
  const {
    accessToken,
    emailConfirmed,
    profile,
    loadProfile,
    apiErrorMessage,
  } = useAuth();
  const [groups, setGroups] = useState<GroupDto[]>([]);
  const [groupId, setGroupId] = useState("");
  const [detail, setDetail] = useState<GroupDetailDto | null>(null);
  const [balances, setBalances] = useState<GroupBalancesDto | null>(null);
  const [rows, setRows] = useState<SettlementDto[]>([]);
  const [err, setErr] = useState<string | null>(null);

  const [otherUserId, setOtherUserId] = useState("");
  const [amountStr, setAmountStr] = useState("");
  const [note, setNote] = useState("");
  const [formErr, setFormErr] = useState<string | null>(null);
  const [formPending, setFormPending] = useState(false);
  const [requestIds] = useState(() => createRequestIds());
  const latestLoad = useRef(0);

  const [editingNoteId, setEditingNoteId] = useState<string | null>(null);
  const [noteDraft, setNoteDraft] = useState("");
  const [notePending, setNotePending] = useState(false);

  const [settlementToDelete, setSettlementToDelete] = useState<SettlementDto | null>(
    null
  );
  const [deletePending, setDeletePending] = useState(false);

  const selfId = profile?.id ?? "";

  useEffect(() => {
    if (accessToken && emailConfirmed) void loadProfile();
  }, [accessToken, emailConfirmed, loadProfile]);

  const loadGroups = useCallback(async () => {
    if (!accessToken || !emailConfirmed) return;
    try {
      const data = await apiJson<GroupDto[]>("/api/groups", { accessToken });
      setGroups(data);
      setGroupId((prev) => prev || data[0]?.id || "");
    } catch (e) {
      setErr(apiErrorMessage(e));
    }
  }, [accessToken, emailConfirmed, apiErrorMessage]);

  const clearGroupContext = useCallback(() => {
    setDetail(null);
    setBalances(null);
    setRows([]);
  }, []);

  const loadGroupContext = useCallback(async () => {
    const load = ++latestLoad.current;
    if (!accessToken || !emailConfirmed || !groupId) {
      clearGroupContext();
      return;
    }
    setErr(null);
    try {
      const [d, b, s] = await Promise.all([
        apiJson<GroupDetailDto>(`/api/groups/${groupId}`, { accessToken }),
        apiJson<GroupBalancesDto>(`/api/groups/${groupId}/balances`, { accessToken }),
        apiJson<SettlementDto[]>(`/api/settlements/${groupId}`, { accessToken }),
      ]);
      if (load !== latestLoad.current) return;
      setDetail(d);
      setBalances(b);
      setRows(s);
      setOtherUserId("");
      setAmountStr("");
      setNote("");
      setFormErr(null);
    } catch (e) {
      if (load !== latestLoad.current) return;
      setErr(apiErrorMessage(e));
      clearGroupContext();
    }
  }, [accessToken, emailConfirmed, groupId, apiErrorMessage, clearGroupContext]);

  const loadSettlementsOnly = useCallback(async () => {
    if (!accessToken || !emailConfirmed || !groupId) return;
    try {
      const s = await apiJson<SettlementDto[]>(`/api/settlements/${groupId}`, {
        accessToken,
      });
      setRows(s);
    } catch {
      /* keep list stale on silent refresh */
    }
  }, [accessToken, emailConfirmed, groupId]);

  useEffect(() => {
    void loadGroups();
  }, [loadGroups]);

  useEffect(() => {
    void loadGroupContext();
  }, [loadGroupContext]);

  const own = balances?.members.find((m) => m.userId === selfId);

  const { iPay, choices } = useMemo(
    () => (balances ? paymentChoices(balances, selfId) : { iPay: false, choices: [] }),
    [balances, selfId]
  );

  const ownSuggestions = useMemo(
    () =>
      (balances?.suggestedPayments ?? []).filter(
        (p) => p.payerUserId === selfId || p.payeeUserId === selfId
      ),
    [balances, selfId]
  );

  const maxAmount = choices.find((c) => c.userId === otherUserId)?.max ?? 0;

  const money = (amount: number) =>
    `${currencyCode(detail?.defaultCurrency ?? 0)} ${amount.toFixed(2)}`;

  const groupListboxOptions = useMemo(
    () => groups.map((g) => ({ value: g.id, label: g.name })),
    [groups]
  );

  const personOptions = choices.map((c) => ({
    value: c.userId,
    label: displayName(detail?.members, c.userId),
    description: `${c.suggested ? "Suggested, up to" : "Up to"} ${money(c.max)}`,
  }));

  async function submitSettlement(e: React.FormEvent) {
    e.preventDefault();
    if (!accessToken || !selfId || !detail) return;
    setFormErr(null);
    if (!otherUserId) {
      setFormErr(iPay ? "Choose who you paid." : "Choose who paid you.");
      return;
    }
    const amount = Number.parseFloat(amountStr.replace(",", "."));
    if (!Number.isFinite(amount) || amount <= 0) {
      setFormErr("Enter an amount greater than zero.");
      return;
    }
    if (amount > maxAmount) {
      setFormErr(`This payment can be ${money(maxAmount)} at most.`);
      return;
    }
    setFormPending(true);
    try {
      const payment = {
        groupId: detail.id,
        payerUserId: iPay ? selfId : otherUserId,
        payeeUserId: iPay ? otherUserId : selfId,
        amount,
        currency: currencyApiName(detail.defaultCurrency),
        note: note.trim() || null,
      };
      await apiJson("/api/settlements", {
        method: "POST",
        accessToken,
        json: { id: requestIds.for(payment), ...payment },
      });
      requestIds.done();
      setAmountStr("");
      setNote("");
      await loadGroupContext();
    } catch (e) {
      setFormErr(apiErrorMessage(e));
    } finally {
      setFormPending(false);
    }
  }

  async function deleteSettlementConfirmed() {
    const s = settlementToDelete;
    if (!accessToken || !s) return;
    setDeletePending(true);
    setErr(null);
    try {
      await apiJson("/api/settlements", {
        method: "DELETE",
        accessToken,
        json: {
          id: s.id,
          groupId: s.groupId,
          payerUserId: s.payerUserId,
          payeeUserId: s.payeeUserId,
          amount: s.amount,
          currency: s.currency,
          createdAt: s.createdAt,
          note: s.note,
        },
      });
      await loadGroupContext();
    } catch (e) {
      setErr(apiErrorMessage(e));
    } finally {
      setSettlementToDelete(null);
      setDeletePending(false);
    }
  }

  async function saveNote(s: SettlementDto) {
    if (!accessToken) return;
    setNotePending(true);
    setErr(null);
    try {
      await apiJson("/api/settlements", {
        method: "PUT",
        accessToken,
        json: {
          id: s.id,
          groupId: s.groupId,
          payerUserId: s.payerUserId,
          payeeUserId: s.payeeUserId,
          amount: s.amount,
          currency: s.currency,
          createdAt: s.createdAt,
          note: noteDraft.trim() || null,
        },
      });
      setEditingNoteId(null);
      await loadSettlementsOnly();
    } catch (e) {
      setErr(apiErrorMessage(e));
    } finally {
      setNotePending(false);
    }
  }

  const waitingText = err ? "Could not load this group." : "Loading…";

  if (!emailConfirmed) {
    return (
      <div className="rounded-xl border border-outline-variant bg-surface-container-lowest p-lg font-body-md text-on-surface-variant">
        Confirm your email to load settlements.
      </div>
    );
  }

  if (!selfId) {
    return (
      <div className="rounded-xl border border-outline-variant bg-surface-container-lowest p-lg font-body-md text-on-surface-variant">
        Loading your account…
      </div>
    );
  }

  return (
    <ErrorBoundary>
      <div className="space-y-xl max-w-5xl">
      <header className="border-b border-outline-variant pb-lg">
        <h1 className="font-display-lg text-display-lg text-primary">
          Settlements
        </h1>
        <p className="font-body-lg text-body-lg text-on-surface-variant mt-xs">
          Record money that you paid or received in cash or by transfer. The balances of the
          group decide who can pay whom.
        </p>
        <div className="mt-md flex flex-wrap gap-sm items-end">
          <div className="flex flex-col gap-xs min-w-[220px] max-w-full flex-1 sm:flex-initial sm:min-w-[260px]">
            <label className="font-label-sm text-on-surface-variant">Group</label>
            <ListboxSelect
              value={groupId}
              onChange={(id) => {
                if (id === groupId) return;
                clearGroupContext();
                setGroupId(id);
              }}
              options={groupListboxOptions}
              placeholder="Choose a group"
              emptyMessage="No groups yet — create one under Groups"
              leadingIcon="groups"
              className="w-full"
              align="end"
            />
          </div>
        </div>
      </header>

      {err && (
        <div className="rounded-lg bg-error-container/40 text-error px-md py-sm font-body-md">
          {err}
        </div>
      )}

      {!groupId ? (
        <p className="font-body-md text-on-surface-variant">
          Join or create a group to use settlements.
        </p>
      ) : (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-lg">
          <div className="space-y-lg">
            <div className="bg-surface rounded-xl border border-outline-variant shadow-level-1 p-lg">
              <h2 className="font-headline-md text-headline-md text-primary mb-md">
                Your balance
              </h2>
              {!own ? (
                <p className="font-body-md text-on-surface-variant">{waitingText}</p>
              ) : (
                <>
                  {own.balance === 0 ? (
                    <p className="font-body-md text-on-surface">
                      You are settled up in this group.
                    </p>
                  ) : (
                    <p className="font-body-md text-on-surface">
                      {iPay ? "You owe " : "You are owed "}
                      <span
                        className={`font-semibold tabular-nums ${
                          iPay ? oweAmountClass(-own.balance) : owedAmountClass(own.balance)
                        }`}
                      >
                        {money(Math.abs(own.balance))}
                      </span>
                    </p>
                  )}
                  <dl className="mt-sm space-y-xs text-sm text-on-surface-variant tabular-nums">
                    {[
                      ["Expenses you paid", own.paid],
                      ["Your share of expenses", own.share],
                      ["You paid back", own.sent],
                      ["Paid back to you", own.received],
                    ].map(([label, amount]) => (
                      <div key={label} className="flex justify-between gap-sm">
                        <dt>{label}</dt>
                        <dd>{Number(amount).toFixed(2)}</dd>
                      </div>
                    ))}
                  </dl>
                  {ownSuggestions.length > 0 && (
                    <div className="mt-md border-t border-outline-variant/40 pt-sm">
                      <h3 className="font-label-sm text-label-sm text-on-surface-variant">
                        Suggested payments
                      </h3>
                      <ul className="divide-y divide-outline-variant/40 max-h-80 overflow-y-auto tabular-nums">
                        {ownSuggestions.map((p) => (
                          <li
                            key={`${p.payerUserId}-${p.payeeUserId}`}
                            className="py-sm flex flex-wrap justify-between gap-sm text-sm"
                          >
                            <span className="text-on-surface font-medium">
                              {iPay
                                ? `You pay ${displayName(detail?.members, p.payeeUserId)}`
                                : `${displayName(detail?.members, p.payerUserId)} pays you`}
                            </span>
                            <span
                              className={`font-medium ${iPay ? oweAmountClass(p.amount) : owedAmountClass(p.amount)}`}
                            >
                              {money(p.amount)}
                            </span>
                          </li>
                        ))}
                      </ul>
                    </div>
                  )}
                </>
              )}
            </div>

            <form
              onSubmit={submitSettlement}
              className="bg-surface rounded-xl border border-outline-variant shadow-level-1 p-lg space-y-md"
            >
              <h2 className="font-headline-md text-headline-md text-primary">
                Record payment
              </h2>
              {detail == null || !own ? (
                <p className="text-sm text-on-surface-variant">{waitingText}</p>
              ) : choices.length === 0 ? (
                <p className="text-sm text-on-surface-variant">
                  Nothing to record. You are settled up in this group.
                </p>
              ) : (
                <>
                  <p className="font-body-md text-on-surface-variant text-sm">
                    {iPay
                      ? "You can pay anyone who is owed money in this group."
                      : "You can record a payment from anyone who owes money in this group."}
                  </p>
                  <div>
                    <label className="block font-label-sm text-label-sm text-on-surface-variant mb-xs">
                      {iPay ? "You paid" : "You received from"}
                    </label>
                    <ListboxSelect
                      value={otherUserId}
                      onChange={setOtherUserId}
                      options={personOptions}
                      placeholder="Choose a person"
                      leadingIcon="person"
                      className="w-full"
                    />
                  </div>
                  <div>
                    <label className="block font-label-sm text-label-sm text-on-surface-variant mb-xs">
                      Amount ({currencyCode(detail.defaultCurrency)})
                    </label>
                    <div className="flex flex-wrap gap-sm items-center">
                      <input
                        type="text"
                        inputMode="decimal"
                        value={amountStr}
                        onChange={(e) => setAmountStr(e.target.value)}
                        placeholder="0.00"
                        className="flex-1 min-w-[8rem] bg-surface-container-lowest border border-outline-variant rounded-lg px-md py-sm font-body-md text-on-surface tabular-nums"
                      />
                      <button
                        type="button"
                        disabled={!otherUserId}
                        onClick={() => setAmountStr(maxAmount.toFixed(2))}
                        className="text-sm font-label-sm border border-outline-variant rounded-lg px-md py-sm hover:bg-surface-container-high disabled:opacity-50 text-on-surface tabular-nums"
                      >
                        {otherUserId ? `Use ${maxAmount.toFixed(2)}` : "Full amount"}
                      </button>
                    </div>
                  </div>
                  <div>
                    <label className="block font-label-sm text-label-sm text-on-surface-variant mb-xs">
                      Note (optional)
                    </label>
                    <input
                      value={note}
                      onChange={(e) => setNote(e.target.value)}
                      maxLength={300}
                      className="w-full bg-surface-container-lowest border border-outline-variant rounded-lg px-md py-sm font-body-md text-on-surface"
                      placeholder="e.g. cash, InstaPay"
                    />
                  </div>
                  {formErr && (
                    <div className="text-sm text-error font-body-md">{formErr}</div>
                  )}
                  <button
                    type="submit"
                    disabled={formPending || !otherUserId}
                    className="bg-primary text-on-primary font-label-sm py-sm px-md rounded-lg hover:bg-primary-container disabled:opacity-60"
                  >
                    {formPending ? "Saving…" : "Record payment"}
                  </button>
                </>
              )}
            </form>
          </div>

          <div className="bg-surface rounded-xl border border-outline-variant shadow-level-1 overflow-hidden">
            <div className="px-lg py-sm bg-surface-container-low font-label-sm text-label-sm text-on-surface-variant border-b border-outline-variant flex justify-between items-center gap-sm">
              <span>Settlement history</span>
              <span className="tabular-nums text-on-surface">{rows.length}</span>
            </div>
            {detail == null ? (
              <div className="p-lg font-body-md text-on-surface-variant">{waitingText}</div>
            ) : rows.length === 0 ? (
              <div className="p-lg font-body-md text-on-surface-variant">
                No settlements recorded for this group.
              </div>
            ) : (
              <ul className="divide-y divide-outline-variant/40 max-h-[min(70vh,720px)] overflow-y-auto">
                {rows.map((s) => {
                  const cur = currencyValueFromApi(s.currency);
                  const isMine = s.payerUserId === selfId || s.payeeUserId === selfId;
                  return (
                    <li key={s.id} className="p-lg space-y-sm">
                      <div className="flex justify-between gap-md items-start">
                        <div className="min-w-0">
                          <p className="font-body-md font-semibold text-on-surface">
                            {displayName(detail?.members, s.payerUserId)} →{" "}
                            {displayName(detail?.members, s.payeeUserId)}
                          </p>
                          <p className="font-label-sm text-on-surface-variant">
                            {new Date(s.createdAt).toLocaleString()}
                            {s.note ? ` · ${s.note}` : ""}
                          </p>
                        </div>
                        <div className={`font-financial-xl text-[20px] shrink-0 tabular-nums ${owedAmountClass(s.amount)}`}>
                          {currencyCode(cur)} {s.amount.toFixed(2)}
                        </div>
                      </div>
                      {editingNoteId === s.id ? (
                        <div className="flex flex-col gap-sm pt-sm border-t border-outline-variant/30">
                          <textarea
                            value={noteDraft}
                            onChange={(e) => setNoteDraft(e.target.value)}
                            maxLength={300}
                            rows={2}
                            className="w-full bg-surface-container-lowest border border-outline-variant rounded-lg px-md py-sm text-sm text-on-surface"
                          />
                          <div className="flex gap-sm">
                            <button
                              type="button"
                              disabled={notePending}
                              onClick={() => void saveNote(s)}
                              className="text-sm font-label-sm bg-secondary text-on-secondary px-md py-xs rounded-lg disabled:opacity-60"
                            >
                              Save note
                            </button>
                            <button
                              type="button"
                              onClick={() => setEditingNoteId(null)}
                              className="text-sm font-label-sm text-primary border border-outline-variant px-md py-xs rounded-lg"
                            >
                              Cancel
                            </button>
                          </div>
                        </div>
                      ) : isMine ? (
                        <div className="flex flex-wrap gap-sm pt-sm border-t border-outline-variant/30">
                          <button
                            type="button"
                            onClick={() => {
                              setEditingNoteId(s.id);
                              setNoteDraft(s.note ?? "");
                            }}
                            className="text-xs font-label-sm text-secondary hover:underline"
                          >
                            Edit note
                          </button>
                          <button
                            type="button"
                            onClick={() => setSettlementToDelete(s)}
                            className="text-xs font-label-sm text-error hover:underline"
                          >
                            Delete
                          </button>
                        </div>
                      ) : null}
                    </li>
                  );
                })}
              </ul>
            )}
          </div>
        </div>
      )}
      <ConfirmDialog
        open={settlementToDelete != null}
        title="Remove this settlement?"
        description="The balances in this group change back, as if this payment never happened."
        confirmLabel="Remove settlement"
        cancelLabel="Keep it"
        danger
        pending={deletePending}
        onClose={() => !deletePending && setSettlementToDelete(null)}
        onConfirm={() => void deleteSettlementConfirmed()}
      />
      </div>
    </ErrorBoundary>
  );
}
