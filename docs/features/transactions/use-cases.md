# Transaction Use Cases

A transaction is an expense that one member paid for the group.

## Who can do what

| Action | Who |
|---|---|
| Add an expense | Any member. They are recorded as the person who paid |
| See the expenses of the group | Any member |
| Change the description or category | The person who paid |
| Delete an expense | The person who paid |

## Rules

- The currency is the currency of the group.
- Everyone who shares the expense is a member, and is listed once.
- The shares add up exactly to the total, including the share of the person who paid.
- Amounts have at most two decimals. The total is more than zero, and a share is zero or more.
- An expense can be deleted after people paid for it. The balances correct themselves, so the person who was paid back then owes that money.
- An expense cannot be deleted after someone who shared it left the group.

## API endpoints

| Request | Answer |
|---|---|
| `POST /api/transactions` | The new expense |
| `GET /api/transactions/group/{groupId}` | All expenses of the group with their shares |
| `GET /api/transactions/{transactionId}` | One expense with its shares |
| `PUT /api/transactions` | The changed expense |
| `DELETE /api/transactions/{transactionId}` | 200 |

Balances come from `GET /api/groups/{groupId}/balances`. See [how balances work](../../architecture/transaction-settlement-architecture.md).
