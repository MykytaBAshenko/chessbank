# ChessBank Architecture Document

## 1. High-Level Architecture

ChessBank is a cloud-native, event-driven microservices platform built with **.NET 8**, **Angular 19**, **Apache Kafka (KRaft)**, **PostgreSQL 16**, **SignalR**, and **Docker**, designed to run identically on a local Docker Compose stack and on **Azure** (App Service, Azure Blob Storage, Azure AI Vision, Azure Database for PostgreSQL, managed via Terraform + Ansible).

```mermaid
flowchart LR
    UserUI["Bank App (Angular 19 :4200)"] --> GW["Nginx API & SignalR Gateway (:8080)"]
    AdminUI["Admin App (Angular 19 :4201)"] --> GW

    GW --> UserSvc["UserManagementService (:5001)"]
    GW --> AdminSvc["AdminManagementService (:5002)"]
    GW --> NotifSvc["NotificationService (:5003)"]
    GW --> VerifySvc["VerificationService (:5004)"]
    GW --> BalanceSvc["BalanceService (:5005)"]
    GW --> ChatSvc["ChatService (:5006)"]
    GW --> ChessSvc["ChessRoomService (:5007)"]
    GW --> FriendSvc["FriendshipService (:5008)"]

    UserSvc <--> Kafka["Apache Kafka KRaft (:9092)"]
    VerifySvc <--> Kafka
    BalanceSvc <--> Kafka
    NotifSvc <--> Kafka
    ChessSvc <--> Kafka
    FriendSvc --> Kafka

    UserSvc --> PgUsers[("chessbank_users")]
    VerifySvc --> PgUsers
    AdminSvc --> PgUsers
    BalanceSvc --> PgBal[("chessbank_balances / transactions / cheatcodes")]
    NotifSvc --> PgNotif[("chessbank_notifications")]
    ChatSvc --> PgSocial[("chessbank_social")]
    ChessSvc --> PgSocial
    FriendSvc --> PgSocial

    VerifySvc --> Blob["Azurite / Azure Blob Storage"]
    VerifySvc --> Vision["Local Analyzer / Azure AI Vision"]
    NotifSvc --> Mail["Mailpit SMTP (:1025 / :8025)"]
```

## 2. Microservices & Port Map

| Container | Host Port | Internal Port | Database(s) | SignalR Hub |
|-----------|-----------|---------------|-------------|-------------|
| `bank-app` | `4200` | `80` | - | - |
| `admin-app` | `4201` | `80` | - | - |
| `gateway` | `8080` | `8080` | - | Proxies all `/hubs/*` |
| `user-management-service` | `5001` | `8080` | `chessbank_users` | - |
| `admin-management-service` | `5002` | `8080` | `chessbank_users` (`admin_audit_logs`) | `/hubs/admin` |
| `notification-service` | `5003` | `8080` | `chessbank_notifications` | `/hubs/notifications` |
| `verification-service` | `5004` | `8080` | `chessbank_users` (`verification_requests`) | - |
| `balance-service` | `5005` | `8080` | `chessbank_balances`, `chessbank_transactions`, `chessbank_cheatcodes` | `/hubs/balance` |
| `chat-service` | `5006` | `8080` | `chessbank_social` (`chat_*`) | `/hubs/chat` |
| `chess-room-service` | `5007` | `8080` | `chessbank_social` (`chess_games`) | `/hubs/chess` |
| `friendship-service` | `5008` | `8080` | `chessbank_social` (`friendships`) | `/hubs/presence` |
| `postgres` | `5432` | `5432` | All 6 databases | - |
| `kafka` | `9092` | `9092` | - | - |
| `kafka-ui` | `8085` | `8080` | - | - |
| `azurite` | `10000-10002` | `10000-10002` | - | - |
| `mailpit` | `1025`, `8025` | `1025`, `8025` | - | - |

## 3. Service Dependency Map

- **UserManagementService**: Owns `users`. Publishes `user.registered` via transactional outbox; consumes `verification.completed`.
- **VerificationService**: Owns `verification_requests`. Uploads ID/selfie blobs to Azurite/Azure Blob Storage, publishes `verification.requested`, consumes `verification.requested`, calls `UserManagementService` for user profile comparison, runs `IDocumentVerificationAnalyzer` (Local or Azure AI Vision), and publishes `verification.completed` + `notification.dispatch`.
- **BalanceService**: Owns `balances`, `money_requests`, `transactions`, `cheatcodes`, `cheatcode_redemptions`. Queues transfers and cheatcode redemptions via `balance.transaction.requested` (`202 Accepted`), processes them asynchronously via Kafka consumer with PostgreSQL row locks (`FOR UPDATE`) and `CHECK (amount >= 0)`, settles `chess.game.completed`, broadcasts live updates over `/hubs/balance`, and emits `notification.dispatch`.
- **NotificationService**: Owns `notifications`. Consumes `notification.dispatch`, stores in-app notification, sends critical emails via SMTP (Mailpit locally), and broadcasts over `/hubs/notifications`.
- **ChessRoomService**: Owns `chess_games`. Calls `BalanceService` `/api/balance/internal/escrow` to lock stakes when games are created/joined, runs full legal move validation + 1s timer worker, broadcasts moves via `/hubs/chess`, and emits `chess.game.completed` + `notification.dispatch` via outbox.
- **ChatService**: Owns `chat_rooms`, `chat_room_members`, `chat_messages`. Serves direct, game, and support chats over REST + `/hubs/chat`.
- **FriendshipService**: Owns `friendships`. Tracks live online presence on `/hubs/presence` and emits `notification.dispatch` on requests/accepts.
- **AdminManagementService**: Owns `admin_audit_logs`. Aggregates data and executes admin actions across all services via authenticated HTTP clients (preserving microservice database ownership) and broadcasts live activity on `/hubs/admin`.

## 4. Kafka Topics & Event Envelope

Every Kafka message uses the canonical `KafkaEventEnvelope<T>` JSON schema:

```json
{
  "eventId": "uuid",
  "correlationId": "string",
  "eventType": "string",
  "sourceService": "string",
  "occurredAtUtc": "2026-12-01T20:00:00Z",
  "payload": {}
}
```

| Topic | Producer(s) | Consumer(s) | DLQ |
|-------|-------------|-------------|-----|
| `user.registered` | `UserManagementService` | `BalanceService`, `NotificationService` | `user.registered.dlq` |
| `verification.requested` | `VerificationService` | `VerificationService` | `verification.requested.dlq` |
| `verification.completed` | `VerificationService` | `UserManagementService` | `verification.completed.dlq` |
| `balance.transaction.requested` | `BalanceService` | `BalanceService` | `balance.transaction.requested.dlq` |
| `balance.updated` | `BalanceService` | (audit/monitoring consumers) | `balance.updated.dlq` |
| `chess.game.completed` | `ChessRoomService` | `BalanceService` | `chess.game.completed.dlq` |
| `notification.dispatch` | Any service | `NotificationService` | `notification.dispatch.dlq` |

All consumers implement:
- **Idempotency** via per-service `*_processed_events` tables keyed by `event_id`.
- **Retry + DLQ** (3 attempts with exponential backoff before publishing failed messages to `<topic>.dlq`).
- **Transactional Outbox** (`*_outbox_messages`) for critical state-change events.

## 5. Authentication & Local-to-Azure Parity

- **Local (`AUTH_PROVIDER=LocalJwt`)**: `UserManagementService` issues HS256 JWTs containing `sub` (`userId`), `unique_name` (`username`), `email`, and `role` (`User` or `Admin`). Every microservice validates the same issuer, audience, and signing key, including SignalR `?access_token=` query parameters.
- **Future Cloud (`AUTH_PROVIDER=Okta`)**: Switch `Auth__Provider=Okta`, `Auth__Authority`, and `Auth__Audience` via environment variables without changing service code.
- **Blob Storage & AI Vision**: Swap Azurite connection string for Azure Storage Account and configure `AzureAiVision__Endpoint` + `AzureAiVision__Key` to use real Azure AI Vision.
