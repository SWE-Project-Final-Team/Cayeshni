# Transactions & Settlements Architecture

## One balance per person

Each member has one balance in a group:

```
balance = paid - own shares + payments sent - payments received
```

- Above zero: the group owes them.
- Below zero: they owe the group.
- The balances of a group always add up to zero.

The formula exists only in `GroupBalances` (`Cayeshni.Domain/Utilities`). The dashboard, the group page, settlements, leaving a group and deleting a group all use it. The web app shows the numbers from the server and never calculates its own.

A payment changes the balances of two people. It is not tied to an expense, so an expense is never "paid" or "unpaid" by itself.

## Suggested payments

The person who owes the most pays the person who is owed the most, until everyone is at zero. A group of five people never needs more than four payments.

Example: Bob pays 100 for Ali, and Cat pays 100 for Bob. Bob is at zero, Ali owes 100 and Cat is owed 100. One payment from Ali to Cat settles the group, although they never shared an expense.

## Changing money safely

`GroupLedger.ChangeAsync` runs a change in one database transaction and locks the row of the group first. These changes use it:

- adding or deleting an expense
- recording or deleting a payment
- leaving, changing or deleting a group

So checks and saves always see the latest numbers, also when two people do something at the same moment. Other groups are not affected.

```mermaid
graph TB
    Client["Web app"]

    subgraph API["API"]
        Controllers["Transaction, Settlement, Group<br/>and Dashboard controllers"]
    end

    subgraph Application["Application"]
        Services["Services check the rules"]
        ILedger["IGroupLedger"]
    end

    subgraph Domain["Domain"]
        Balances["GroupBalances<br/>the formula and the suggestions"]
    end

    subgraph Infrastructure["Infrastructure"]
        Ledger["GroupLedger<br/>one query, one lock per group"]
        DB[(PostgreSQL)]
    end

    Client --> Controllers --> Services --> ILedger
    Ledger -.->|implements| ILedger
    Ledger --> DB
    Ledger --> Balances
    Services --> Balances
```

## Data

```mermaid
erDiagram
    GROUP ||--o{ GROUP_MEMBER : has
    GROUP ||--o{ TRANSACTION : contains
    GROUP ||--o{ SETTLEMENT : tracks
    TRANSACTION ||--o{ TRANSACTION_MEMBER : "is shared by"

    TRANSACTION {
        uuid id PK
        uuid group_id FK
        uuid paid_by_user_id
        decimal total_amount
        currency currency
    }

    TRANSACTION_MEMBER {
        uuid transaction_id PK
        uuid user_id PK
        decimal amount_owed
    }

    SETTLEMENT {
        uuid id PK
        uuid group_id FK
        uuid payer_user_id
        uuid payee_user_id
        decimal amount
        currency currency
        string note
    }
```

The table `SettlementAllocations` linked older payments to single expenses. The rows are kept, but nothing reads them or adds new ones.
