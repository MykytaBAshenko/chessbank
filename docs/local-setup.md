# ChessBank Local Setup & Operations Guide

## Prerequisites

- **Docker Engine** (`24+`) and **Docker Compose v2** (`docker compose version`)
- **Ports required locally**: `4200`, `4201`, `5001-5008`, `5432`, `8025`, `8080`, `8085`, `9092`, `10000-10002`, `1025`
- **No local .NET or Node SDK required** to run via Docker Compose — all builds happen inside multi-stage Dockerfiles.

> **Note on `.env`**: Your existing `.env` file holds Azure Terraform Service Principal variables (`ARM_*`) and is ignored by git. Local Docker Compose uses safe built-in defaults for Postgres, Kafka, Azurite, Mailpit, and Local JWT without touching `.env`.

## Quick Start (One Command)

```bash
docker compose up -d --build
```

Or using `Makefile`:

```bash
make up
```

Or using Ansible:

```bash
ansible-playbook infra/ansible/local-deploy.yml
```

## Service URLs

| Component | URL | Purpose |
|-----------|-----|---------|
| **Bank App (User UI)** | http://localhost:4200 | User banking, friends, chat, chess, verification |
| **Admin App** | http://localhost:4201 | Admin dashboard, users, balances, cheatcodes, verifications, chats, chess, audit logs |
| **API & SignalR Gateway** | http://localhost:8080 | Nginx reverse proxy for `/api/*` and `/hubs/*` |
| **Mailpit (Email Inbox)** | http://localhost:8025 | Captures all critical emails sent by `NotificationService` |
| **Kafka UI** | http://localhost:8085 | Inspect Kafka topics, messages, consumer groups, and DLQs |

## Seeded Local Accounts (`SEED_ENVIRONMENT=local`)

| Username | Password | Role | Verified | Initial Balances |
|----------|----------|------|----------|------------------|
| `localuser1` | `password` | `User` | Yes | `100000 USD`, `100000 EUR` |
| `localuser2` | `password` | `User` | Yes | `100000 USD`, `100000 EUR` |
| `localadmin` | `password` | `Admin` | Yes | `0 USD`, `0 EUR` |

### Seeded Cheatcodes
- `100USD`, `1000USD`, `10000USD`
- `100EURO`, `1000EURO`, `10000EURO`

## Running Tests & End-to-End Verification

### 1. Run .NET Unit & Integration Tests (inside Docker SDK)

```bash
make test
```

### 2. Run Full Stack End-to-End Smoke Verification

```bash
python3 scripts/verify-local.py
```

## Stopping & Resetting

```bash
# Stop containers (preserves Postgres, Kafka, Azurite volumes)
docker compose down

# Full wipe including volumes (re-runs DB init and seeding on next up)
docker compose down -v
```

## Troubleshooting

- **Check container health**: `docker compose ps`
- **Tail logs for a specific service**: `docker compose logs -f balance-service`
- **Kafka consumer lag / DLQ messages**: Open http://localhost:8085
- **Check critical notification emails**: Open http://localhost:8025
- **Port conflict**: Ensure no local Postgres (`5432`) or Kafka (`9092`) process is already bound on the host.
