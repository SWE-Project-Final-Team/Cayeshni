# Settlement Sequence Diagrams

## Recording a payment

Everything happens in one database transaction. Changes to the same group wait for each other, so two payments at the same moment can never pay more than the debt.

```mermaid
sequenceDiagram
    actor User as Payer or receiver
    participant API as SettlementController
    participant Service as SettlementService
    participant Ledger as GroupLedger
    participant DB as PostgreSQL

    User->>API: POST /api/settlements
    API->>Service: CreateSettlementAsync(userId, dto)
    Service->>Ledger: ChangeAsync(groupId)
    Ledger->>DB: BEGIN, lock the group
    Service->>DB: Load the group and its members
    Service->>Service: Check the people, currency and amount
    Service->>Ledger: GetBalancesAsync(groupId)
    Ledger-->>Service: Balances
    Service->>Service: Check the amount against both balances
    Service->>DB: Save the payment
    Ledger->>DB: COMMIT
    API-->>User: 200 OK with the payment
```

The app can send its own `id` with the payment. When the same request arrives twice, for example after a lost connection, the second one gets the saved payment back and nothing is added.

## Deleting a payment

```mermaid
sequenceDiagram
    actor User as Payer or receiver
    participant API as SettlementController
    participant Service as SettlementService
    participant DB as PostgreSQL

    User->>API: DELETE /api/settlements
    API->>Service: DeleteSettlementAsync(userId, settlement)
    Service->>DB: BEGIN, lock the group
    Service->>Service: Check that both people are still in the group
    Service->>DB: Delete the payment
    Service->>DB: COMMIT
    API-->>User: 200 OK
```

Both balances change back, as if the payment never happened.
