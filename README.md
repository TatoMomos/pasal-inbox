# Pasal Inbox

[![CI](../../actions/workflows/ci.yml/badge.svg)](../../actions/workflows/ci.yml)

**One AI-assisted inbox for Nepali online sellers.** Telegram, WhatsApp, Messenger and Instagram in one place. Claude sorts each message, drafts replies from the shop's own catalog, turns chat orders into structured orders, and reads eSewa/Khalti payment screenshots. A person approves everything before it's sent.

> 🚧 Work in progress: see [docs/DESIGN.md](docs/DESIGN.md) for the design and milestones.

![A customer asks for a price, gets a reply, orders a kurta and pays by eSewa. A person approves each step.](docs/demo.gif)

*Recorded in the demo, which uses saved AI replies.*

## Try it
**[Open the live demo](https://pasal-inbox.orangehill-ddc00a95.centralindia.azurecontainerapps.io)** and choose **Try the demo**. No account needed.

The shop, customers and payments are made up, and the demo currently runs on saved AI replies. After a quiet period, the first visit takes about a minute while the server wakes up.

## Features
- [x] Unified inbox with live updates (SignalR)
- [x] Agent login, with an owner who can change the catalog
- [x] Catalog and FAQ screen: the products, prices, stock and answers the AI may use
- [x] Telegram: receive messages and reply from the inbox
- [x] WhatsApp · Messenger · Instagram: receive messages and photos, reply from the inbox (tested against Meta's documented formats, not live accounts yet; TikTok planned)
- [x] AI message sorting and urgency flags (English, Nepali, Romanized Nepali)
- [x] Reply suggestions based on the shop's catalog and FAQ, approved by a person before sending
- [x] Draft orders read from the conversation, then checked and confirmed by a person
- [x] Payment-screenshot reading (eSewa, Khalti, bank) and matching to orders
- [x] Demo mode: visitors try the inbox without an account and play the customers themselves

## Tech stack
.NET 10 · ASP.NET Core · EF Core · SQL Server · MediatR (CQRS) · SignalR · Angular · Anthropic Claude API · xUnit + Testcontainers · Docker · GitHub Actions

## Architecture
```mermaid
flowchart TB
    customer["Customer<br/>Telegram · WhatsApp · Messenger · Instagram"]
    agent["Shop agent<br/>Angular app"]

    subgraph app["One container: ASP.NET Core"]
        webhooks["Webhook endpoints<br/>check signature, save once, return 200"]
        api["Inbox API + SignalR<br/>login required"]
        subgraph workers["Background workers"]
            inbound["Inbound<br/>events → messages, photo downloads"]
            ai["AI reading<br/>sort messages, read payment screenshots"]
            outbound["Outbound<br/>retry only if definitely not delivered"]
        end
    end

    db[("SQL Server<br/>data + work queues")]
    claude["Claude API<br/>returns JSON only"]

    customer -->|"message or photo"| webhooks
    webhooks -->|"raw event"| db
    db <--> inbound
    db <--> ai
    db -->|"approved replies"| outbound
    outbound -->|"reply"| customer
    ai <--> claude
    api <-->|"draft replies and orders"| claude
    api <--> db
    agent <-->|"live updates, approvals"| api
```

A modular monolith: webhook → signature check → save raw event once → outbox → background workers (normalize, AI enrichment, outbound sending). Details: [docs/DESIGN.md](docs/DESIGN.md#4-architecture).

## Engineering notes
- Redelivered webhooks are ignored (unique event and message IDs)
- Database-backed queues with retries for inbound events and outbound messages
- A reply is only retried when it definitely wasn't delivered. If delivery is unclear, it's marked "Not sent" for a person to check, so customers don't get duplicates
- Customer messages treated as untrusted input to the AI; the AI only returns JSON and never acts on its own
- AI drafts are checked in code: a price or source that isn't in the shop's data is flagged for the agent
- The AI never sets prices or marks anything paid: prices come from the catalog, products are checked against it, and a phone number only counts if the customer typed it
- Payment screenshots are compared with the order total and with every earlier transaction ID. An agent has to accept each problem found before the order is marked paid
- Every API endpoint needs a login unless it's explicitly opened, and a test lists the ones that are
- Every webhook signature is checked. The port meant for the internet serves webhooks only, never the inbox
- WhatsApp accepts a message first and may report a failure later. The reply then changes to "Not sent" with the reason
- Photos are only downloaded from Meta's own servers, and access tokens never appear in URLs or logs
- Orders carry a version, so two agents can't overwrite each other
- Images are identified by their content, size-limited, and served so a browser can't run them
- Changing the catalog throws away unused AI drafts, so an old price isn't suggested from a saved draft
- Demo visitors only see their own conversations. A filter in the database context enforces it for every query
- The demo has a daily AI limit that survives restarts and simultaneous calls. Its suggested messages use saved answers, so it keeps working at zero
- One AI call per burst of messages, and a cached prompt, to keep costs down
- AI test set (`tests/Pasal.AiEval`) that reports accuracy per task

## Running locally

**Requirements:** .NET 10 SDK, Node 24+, Docker.

```sh
cp .env.example .env          # then set a local SQL Server password and your inbox login
docker compose up -d --build  # SQL Server + API on http://localhost:8080
cd web && npm install && npx ng serve   # UI on http://localhost:4200 (proxies /api to :8080)
```

Sign in with the `LOGIN_EMAIL` and `LOGIN_PASSWORD` from `.env`. To change the password, edit it there and run `docker compose up -d` again. For more people, add `Login__Accounts__1__Email` and `Login__Accounts__1__Password` to the `api` service, and so on. The first account is the owner; others can only read the catalog unless you also set `Login__Accounts__1__IsOwner` to `"true"`; an account you take out is deleted at the next start.

### Try the demo mode

Set `DEMO_MODE=true` in `.env` and run `docker compose up -d --build` again. The login page then has a **Try the demo** button: no account and no AI key needed. Each visitor gets three made-up customers and can write as them, including a made-up payment screenshot. Visitors can't see each other or change the catalog, and their conversations are deleted a day after the last message.

Suggested messages get saved answers. A visitor's own messages use real AI if it's on, at most `DEMO_DAILY_AI_CALLS` calls a day for the whole site. Before opening a demo to the public, also set a spend limit in the Claude Console.

### Deploy it

The Docker image holds the site and the API. [deploy/README.md](deploy/README.md) puts it on Azure.

### Connect a Telegram bot

1. In Telegram, message [@BotFather](https://t.me/BotFather), send `/newbot` and copy the token.
2. Put it in `.env` as `TELEGRAM_BOT_TOKEN=...` and run `docker compose up -d --build` again.
3. Message your bot. The conversation appears in the inbox, and your reply goes back to Telegram.

Locally the API polls Telegram, so no public URL is needed. When deployed, set `TELEGRAM_MODE=Webhook` and `TELEGRAM_WEBHOOK_SECRET`, then register `https://<host>/webhooks/telegram` with Telegram's `setWebhook`, using the same value as `secret_token`.

### Connect WhatsApp, Messenger or Instagram

These need a public HTTPS address and a Meta app, which you create at [developers.facebook.com/apps](https://developers.facebook.com/apps). Connect only the ones you want.

1. In `.env`, set `META_APP_SECRET` (App settings → Basic) and `META_VERIFY_TOKEN` (any long random text).
2. Add the ID and access token of each channel to `.env`:

   | Channel | ID | Webhook path | Subscribe to |
   |---|---|---|---|
   | WhatsApp | Phone number ID (a free test number works) | `/webhooks/whatsapp` | `messages` |
   | Messenger | Facebook Page ID | `/webhooks/messenger` | `messages` |
   | Instagram | Professional account ID (Instagram API with Instagram Login) | `/webhooks/instagram` | `messages` |

3. Run `docker compose up -d --build` again.
4. Open a tunnel to port **8081**, for example `cloudflared tunnel --url http://localhost:8081`. **Never tunnel port 8080:** it serves the whole inbox.
5. In the Meta app's webhook settings, enter `https://<tunnel><webhook path>` and your verify token, then subscribe to `messages`.

Good to know:
- While the Meta app is in development, only people with a role on it (or numbers on the WhatsApp test list) can take part. Instagram's docs say an app must be published to get webhooks for its users.
- Replies are normally only allowed within 24 hours of the customer's last message. The inbox warns you when that has passed.
- If Instagram webhooks get a 401, set `INSTAGRAM_APP_SECRET` to the Instagram app's own secret.

### Turn on the AI

AI is off by default: calls are billed, and customer messages and images are sent to the Claude API. To turn it on, set `AI_ENABLED=true` and `ANTHROPIC_API_KEY` in `.env`, then run `docker compose up -d --build` again. Replies are based on the Catalog page. On the first start it holds a made-up shop, which you can replace with your own.

To measure the AI on the test set (41 real, billed calls):

```sh
ant auth login   # or set ANTHROPIC_API_KEY, ant CLI: https://platform.claude.com/docs/en/cli-sdks-libraries/cli/quickstart
dotnet run --project tests/Pasal.AiEval
```

> Compose runs over plain HTTP, so it only listens on localhost. Don't expose port 8080 publicly; port 8081 serves webhooks only.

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
