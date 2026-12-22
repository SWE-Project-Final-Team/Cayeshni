# Transactions & Settlements: Practical Example

Alice, Bob and Charlie go on a weekend trip.

## The expenses

| Expense | Paid by | Total | Alice's share | Bob's share | Charlie's share |
|---|---|---:|---:|---:|---:|
| Hotel | Alice | 300 | 100 | 100 | 100 |
| Meals | Alice | 150 | 0 | 75 | 75 |
| Uber | Bob | 60 | 20 | 20 | 20 |

## The balances

| | Paid | Own shares | Balance | Meaning |
|---|---:|---:|---:|---|
| Alice | 450 | 120 | 330 | Is owed 330 |
| Bob | 60 | 195 | -135 | Owes 135 |
| Charlie | 0 | 195 | -195 | Owes 195 |

The balances add up to zero. `GET /api/groups/{groupId}/balances` returns them with two suggested payments:

1. Charlie pays Alice 195
2. Bob pays Alice 135

Charlie never pays Bob for the Uber. That part is already in the balances, so two payments are enough instead of four.

## Settling up

```mermaid
graph LR
    A["Alice 330<br/>Bob -135<br/>Charlie -195"] -->|"Charlie pays Alice 195"| B["Alice 135<br/>Bob -135<br/>Charlie 0"]
    B -->|"Bob pays Alice 135"| C["Everyone 0"]
```

```bash
POST /api/settlements
{
  "groupId": "group-1",
  "payerUserId": "charlie-id",
  "payeeUserId": "alice-id",
  "amount": 195,
  "currency": "USD",
  "note": "Cash"
}
```

Charlie or Alice can record this payment. If Charlie tries to record 200, it is rejected, because Charlie owes only 195.

## Correcting a mistake

The meals were cancelled, so Alice deletes that expense after Bob and Charlie paid. She paid 300, her shares are 120 and she received 330, so her balance is now -150. Bob and Charlie are each owed 75, and the app suggests that Alice pays them back.
