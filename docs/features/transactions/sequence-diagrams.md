# Transaction Sequence Diagrams

## Adding an expense

```mermaid
sequenceDiagram
    actor User as Person who paid
    participant API as TransactionController
    participant Service as TransactionService
    participant DB as PostgreSQL

    User->>API: POST /api/transactions
    API->>Service: CreateTransactionAsync(userId, dto)
    Service->>DB: BEGIN, lock the group
    Service->>DB: Load the group and its members
    Service->>Service: Check the currency, people and amounts
    Service->>Service: Check that the shares add up to the total
    Service->>DB: Save the expense and its shares
    Service->>DB: COMMIT
    API-->>User: 200 OK with the expense
```

The app can send its own `id` with the expense, so the same request sent twice is saved once.

## Reading the balances of a group

```mermaid
sequenceDiagram
    actor User as Member
    participant API as GroupController
    participant Service as GroupService
    participant Ledger as GroupLedger
    participant DB as PostgreSQL

    User->>API: GET /api/groups/{groupId}/balances
    API->>Service: GetGroupBalancesAsync(userId, groupId)
    Service->>DB: Load the group, check that the user is a member
    Service->>Ledger: GetBalancesAsync(groupId)
    Ledger->>DB: Sum of paid, shares, sent and received per person
    Ledger-->>Service: GroupBalances
    Service->>Service: Suggest payments
    API-->>User: 200 OK with balances and suggested payments
```
