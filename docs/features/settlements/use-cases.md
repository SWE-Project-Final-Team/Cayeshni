# Settlement Use Cases

A settlement records money that one member already gave another, in cash or by transfer. Cayeshni never moves the money itself.

## Who can do what

| Action | Payer | Receiver | Other members | Outsiders |
|---|---|---|---|---|
| Record a payment | Yes | Yes | No | No |
| Change the note | Yes | Yes | No | No |
| Delete a payment | Yes | Yes | No | No |
| See the payments of the group | Yes | Yes | Yes | No |

People outside the group get the same answer as for a group that does not exist.

## Rules

- The payer must owe money in the group, and the receiver must be owed money.
- The most that can be recorded is what the payer owes or what the receiver is owed, whichever is less.
- The amount is more than zero, has at most two decimals and uses the currency of the group.
- The two people do not need a common expense. See [how balances work](../../architecture/transaction-settlement-architecture.md).
- A payment cannot be deleted after one of the two people left the group.

```mermaid
graph TD
    Start["Payer or receiver<br/>records a payment"] --> Owes{"Does the payer owe,<br/>and is the receiver owed?"}
    Owes -->|No| Reject["Rejected"]
    Owes -->|Yes| Most{"Amount within<br/>both balances?"}
    Most -->|No| Reject
    Most -->|Yes| Saved["Saved, both balances change"]
```

## API endpoints

| Request | Answer |
|---|---|
| `GET /api/groups/{groupId}/balances` | Every balance and the suggested payments |
| `POST /api/settlements` | The recorded payment |
| `GET /api/settlements/{groupId}` | All payments of the group, newest first |
| `PUT /api/settlements` | 200, changes the note only |
| `DELETE /api/settlements` | 200 |
