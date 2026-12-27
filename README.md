# Pasal Inbox

[![CI](../../actions/workflows/ci.yml/badge.svg)](../../actions/workflows/ci.yml)

**One AI-assisted inbox for Nepali online sellers.** Telegram, WhatsApp, Messenger and Instagram in one place. Claude sorts each message, drafts replies from the shop's own catalog, turns chat orders into structured orders, and reads eSewa/Khalti payment screenshots. A person approves everything before it's sent.

> 🚧 Work in progress: see [docs/DESIGN.md](docs/DESIGN.md) for the design and milestones.

<!-- TODO (M5): demo GIF here -->

## Try it
<!-- TODO (M5): live demo URL + demo Telegram bot link -->

## Features
- [x] Unified inbox with live updates (SignalR)
- [x] Telegram: receive messages and reply from the inbox
- [ ] WhatsApp · Messenger · Instagram connectors (TikTok planned)
- [x] AI message sorting and urgency flags (English, Nepali, Romanized Nepali)
- [x] Reply suggestions based on the shop's catalog and FAQ, approved by a person before sending
- [x] Draft orders read from the conversation, then checked and confirmed by a person
- [x] Payment-screenshot reading (eSewa, Khalti, bank) and matching to orders
- [ ] Customer simulator for the public demo

## Tech stack
.NET 10 · ASP.NET Core · EF Core · SQL Server · MediatR (CQRS) · SignalR · Angular · Anthropic Claude API · xUnit + Testcontainers · Docker · GitHub Actions

## Architecture
<!-- TODO (M5): diagram -->
A modular monolith: webhook → signature check → save raw event once → outbox → background workers (normalize, AI enrichment, outbound sending). Details: [docs/DESIGN.md](docs/DESIGN.md#4-architecture).

## Engineering notes
- Redelivered webhooks are ignored (unique event and message IDs)
- Database-backed queues with retries for inbound events and outbound messages
- A reply is only retried when it definitely wasn't delivered. If delivery is unclear, it's marked "Not sent" for a person to check, so customers don't get duplicates
- Customer messages treated as untrusted input to the AI; the AI only returns JSON and never acts on its own
- AI drafts are checked in code: a price or source that isn't in the shop's data is flagged for the agent
- The AI never sets prices or marks anything paid: prices come from the catalog, products are checked against it, and a phone number only counts if the customer typed it
- Payment screenshots are compared with the order total and with every earlier transaction ID. An agent has to accept each problem found before the order is marked paid
- Orders carry a version, so two agents can't overwrite each other
- Images are identified by their content, size-limited, and served so a browser can't run them
- One AI call per burst of messages, and a cached prompt, to keep costs down
- AI test set (`tests/Pasal.AiEval`) that reports accuracy per task

## Running locally

**Requirements:** .NET 10 SDK, Node 24+, Docker.

```sh
cp .env.example .env          # then set your own local SQL Server password
docker compose up -d --build  # SQL Server + API on http://localhost:8080
cd web && npm install && npx ng serve   # UI on http://localhost:4200 (proxies /api to :8080)
```

### Connect a Telegram bot

1. In Telegram, message [@BotFather](https://t.me/BotFather), send `/newbot` and copy the token.
2. Put it in `.env` as `TELEGRAM_BOT_TOKEN=...` and run `docker compose up -d --build` again.
3. Message your bot. The conversation appears in the inbox, and your reply goes back to Telegram.

Locally the API polls Telegram, so no public URL is needed. When deployed, set `TELEGRAM_MODE=Webhook` and `TELEGRAM_WEBHOOK_SECRET`, then register `https://<host>/webhooks/telegram` with Telegram's `setWebhook`, using the same value as `secret_token`.

### Turn on the AI

AI is off by default: calls are billed, and customer messages and images are sent to the Claude API. To turn it on, set `AI_ENABLED=true` and `ANTHROPIC_API_KEY` in `.env`, then run `docker compose up -d --build` again. Compose fills an empty catalog with a made-up shop, which the replies are based on.

To measure the AI on the test set (41 real, billed calls):

```sh
ant auth login   # or set ANTHROPIC_API_KEY, ant CLI: https://platform.claude.com/docs/en/cli-sdks-libraries/cli/quickstart
dotnet run --project tests/Pasal.AiEval
```

> There is no agent login yet, so Compose only listens on localhost. Don't expose the API publicly.

Tests (the integration tests start their own SQL Server container, so Docker must be running):

```sh
dotnet test Pasal.sln         # backend: unit + integration
cd web && npx ng test --watch=false
```

On Apple Silicon, SQL Server runs as an amd64 image under emulation. The first start takes about a minute.

## Built with Claude Code
This project is developed with an AI pair programmer (Claude Code). Every change is reviewed, tested and committed by me.

## License
MIT
