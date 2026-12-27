# Pasal Inbox: design doc

> Working name. *Pasal* (पसल) is Nepali for "shop". Status: **draft v0.1, 2026-12-14**. Owner: you. Built with Claude Code.

## 1. Problem

Small online sellers in Nepal (clothes, cosmetics, electronics, home bakers) take orders through Facebook, Instagram, WhatsApp, TikTok and Telegram at the same time. Over a typical day:

- the same questions ("price kati ho?", "delivery charge?", "XL cha?") are answered by hand dozens of times, often in Romanized Nepali;
- an order arrives as several separate messages (item, size, address, phone) and has to be copied into a notebook or spreadsheet;
- payment proof arrives as an **eSewa / Khalti / bank screenshot**, and someone checks the amount by eye;
- messages get missed because they're spread across five apps.

Meta Business Suite already merges Facebook, Instagram and WhatsApp into one inbox, and open-source tools like Chatwoot exist. **None of them understand a Nepali seller's conversations**: Romanized Nepali, order details spread across messages, and local payment screenshots.

## 2. Goals

1. **One inbox:** conversations from every connected channel in one live-updating list.
2. **AI that does the clerical work, with a person in control:**
   - sort each message (order / price question / delivery question / complaint / spam / other) and flag the urgent ones;
   - suggest a reply grounded in the shop's own catalog and FAQ, **which a person approves before it's sent**;
   - turn an order spread across several messages into a structured draft order;
   - read payment screenshots (amount, transaction ID, date, wallet) and match them to an order;
   - handle English, Nepali (Devanagari) and Romanized Nepali.
3. **A portfolio-quality engineering setup:** tests, CI, Docker, a public live demo, and docs that explain every trade-off.

### Not in scope for v1
- TikTok (its Business Messaging API needs TikTok's approval and Advanced Access, and availability depends on region; it's on the roadmap only)
- Multiple shops (tenants), billing, user sign-up flows: one demo shop plus seeded users
- Sending messages without a person approving them first
- Broadcasts and marketing messages
- Mobile apps

## 3. Users and main flows

| User | What they do |
|---|---|
| **Seller / agent** | Reads the inbox, opens a conversation, edits or approves the AI reply, confirms the draft order, marks the payment as verified |
| **Shop owner** | Manages the catalog and FAQ the AI uses, sees order and response-time stats |
| **Recruiter (demo visitor)** | Opens the live demo, messages the demo Telegram bot or uses the built-in customer simulator, and watches the inbox respond live |

**Main flow:**
1. A customer messages the shop on any channel.
2. The webhook stores the message, and the AI sorts it.
3. The inbox shows it live, with a category label.
4. The agent opens it. An AI reply suggestion and, if there's one, a draft order are already there.
5. The agent edits the reply if needed and sends it.
6. The customer sends a payment screenshot. The AI extracts the details and matches them to the order.
7. The agent confirms. The order is now "Paid, to dispatch".

## 4. Architecture

```
 Telegram ─┐                        ┌──────────── Angular SPA (inbox, orders, catalog)
 WhatsApp ─┤  webhooks              │   ▲ SignalR (live updates)
 Messenger ┤──────────► ASP.NET Core API (.NET 10) ─────────────────────────────┐
 Instagram ┤  verify signature → save raw event once → queue                   │
 Simulator ┘                        │                                           │
                                    ▼                                           │
                         Background workers (in-process)                        │
                         ├─ Normalize → Conversation / Message                  │
                         ├─ AI enrichment (Claude API): sort, extract, suggest  │
                         └─ Outbound sender (retries, idempotent)  ─────────────┘
                                    │
                               SQL Server (EF Core)
```

**Approach:** a modular monolith with Clean Architecture layers. One deployable app keeps hosting cheap and simple; the module boundaries let channels and the AI be tested separately.

```
src/
  Pasal.Domain           entities, value objects, rules (no dependencies)
  Pasal.Application      use cases (CQRS handlers via MediatR), interfaces
  Pasal.Infrastructure   EF Core, outbox, background workers, time
  Pasal.Channels         IChannelAdapter + Telegram / WhatsApp / Messenger / Instagram / Simulator
  Pasal.Ai               Claude client, prompts, schemas, eval fixtures
  Pasal.Api              endpoints, webhooks, SignalR hub, auth
web/                     Angular app
tests/                   Unit, Integration (Testcontainers), Contract (recorded webhook samples), AiEval
```

### 4.1 Channel connectors
Each channel implements one interface:

```csharp
public interface IChannelAdapter
{
    ChannelKind Kind { get; }
    bool VerifySignature(Func<string, string?> getHeader, ReadOnlySpan<byte> body);
    string? GetEventKey(string payload);
    IReadOnlyList<InboundMessage> Parse(string payload);
    IReadOnlyList<DeliveryFailure> ParseFailures(string payload);
    Task<SendResult> SendAsync(OutboundMessage message, CancellationToken ct);
    Task<DownloadResult> DownloadAsync(string fileId, CancellationToken ct);
    Task<string?> GetCustomerNameAsync(string platformChatId, CancellationToken ct);
}
```

| Channel | Inbound | Outbound | Points to handle (check against current docs while building) |
|---|---|---|---|
| Telegram | Bot API webhook with a secret-token header; `getUpdates` polling for local development | `sendMessage` (text only in M1) | Free, no review. **The public demo channel** |
| WhatsApp | Cloud API webhook, `X-Hub-Signature-256` | Cloud API messages | Test number in development; 24-hour customer-service window; templates needed outside it |
| Messenger | Webhook, `X-Hub-Signature-256` | Send API | Development mode with tester accounts; 24-hour messaging window |
| Instagram | Instagram messaging webhook (same Meta app) | Send API | Professional account linked to a Page; development mode |
| Simulator | Internal endpoint used by the demo UI; goes through the same queue as real webhooks | Always succeeds; nothing leaves the server | Rate-limited; a visit is deleted a day after its last message |

**Meta channels (built from Meta's docs, Graph API v27.0, checked 27 Dec 2026):**
- **WhatsApp customers are identified by user ID** (`from_user_id`), not phone number. People who use a WhatsApp username have no phone number in the webhook. The ID changes when someone changes their number, which starts a new conversation.
- **Delivery failures can come later.** WhatsApp accepts a message, then reports a failure in a status webhook, and the reply changes from Sent to Not sent.
- **Instagram uses the Instagram Login API**, so no linked Facebook Page is needed.
- **Names:** Messenger and Instagram webhooks have none, so the profile is looked up. Without the right app access the customer shows as "Unknown customer".
- **Reply limits:** 4096 characters on WhatsApp, 2000 on Messenger, 1000 *bytes* on Instagram (about 333 Nepali letters). Checked in the browser and on the server.
- **24-hour window:** the inbox warns but doesn't block, because Meta decides (an ad click can open a longer window).
- **Several photos in one message** become several messages, so no payment screenshot is lost.
- **Webhooks-only port:** `Webhooks:PublicPort` answers 404 for everything except `/webhooks`, so a tunnel can't expose the inbox.
- **Not done yet:** WhatsApp templates and Meta's 7-day "human agent" tag for late replies, replies the shop writes in Meta's own apps, messages a customer deletes later, and sending images.

### 4.2 Reliability
- **Every webhook is processed once:** a unique index on (channel, platform message ID). A redelivered webhook is acknowledged and ignored.
- **Fast acknowledgement:** the webhook endpoint only checks the signature, saves the raw event and returns 200. Everything else runs in the background, so platform timeouts never cause duplicates.
- **Database-backed queues**, processed by background workers with exponential backoff. An outbound `Message` row is its own outbox entry (Queued → Sending → Sent / Failed), and a `WebhookEvent` row is the inbound one. No message broker in v1. The workers assume a single API instance.
- **No duplicate replies:** Telegram has no idempotency key, so a send is retried only when it definitely didn't go through (rate limit, server refusal, no connection). A timeout or a crash mid-send marks the message Failed for a person to check.
- **Reply requests are idempotent:** the browser picks the message ID, so a double click or network retry creates one message.
- **Concurrency:** a version column on Conversation and Order, so two agents can't approve the same reply twice.

### 4.3 Orders and payments
- **Order steps:** Draft → Awaiting payment → To dispatch → Dispatched, or Cancelled before dispatch. Cash on delivery skips "Awaiting payment". Only a draft can be edited, and it needs items, name, phone and address before it can be confirmed. A conversation has at most one open draft (unique index).
- **Images:** the webhook only stores the platform's file ID. A worker downloads the image (JPEG, PNG or WebP by content, up to 3.5 MB) into the database, and a second worker has the AI read it when AI is on.
- **Matching** is plain code, not AI. A screenshot is paired with the order whose total is exactly the amount, otherwise with the newest one awaiting payment. The agent sees every problem: no order, amount missing or different, transaction ID missing or already used, payment not completed, image hard to read.
- **Accepting a payment** sends back the problems the agent saw. If a new one appeared in the meantime, it's refused.
- **Catalog:** everyone can read it, only the owner can change it. Changing or deleting a product never alters an existing order, because orders keep their own copy of the name and price; a draft picks up the new price when it's next saved.
  - Any change deletes the AI drafts nobody has used, so the next one uses the new data. A draft that's already on someone's screen stays there until they reopen the conversation.
  - The whole catalog goes into every AI reply and order reading, so it's limited to 200 products and 50 questions. A bigger shop would need a search step that picks the relevant products first.
  - The made-up shop is only added to a new database, so it doesn't come back when the owner empties the catalog.
- **Not done yet:** stock is checked but not reduced, one payment covers one whole order (no part payments), and images are kept until deleted by hand. There is no page listing orders across conversations.

### 4.4 Data model (core)
`Shop`, `Agent`, `Channel` (credentials stored by reference, never in the database as plain text), `Customer` (one per channel identity, with optional merging), `Conversation`, `Message` (direction, text, attachments, platform ID, AI labels), `AiSuggestion` (status: proposed → sent / discarded, plus whether the agent edited it), `Product`, `FaqEntry`, `Order` + `OrderLine`, `PaymentProof` (extracted fields + confidence + status), `AuditEvent`.

## 5. AI design

**SDK:** the official Anthropic C# SDK. **Model:** `claude-opus-5-5` by default, with server-side refusal fallbacks turned on. We'll measure cost and quality per task on our own test set (§ 5.4) before deciding whether any task can use a cheaper model. That's a decision for you, made from the numbers.

| Task | Input | Output | Technique |
|---|---|---|---|
| Sort | the last N messages | category, urgency, language, confidence | structured output (JSON schema) |
| Order extraction | conversation + catalog | draft order lines, address, phone, missing fields | structured output; IDs checked against the catalog |
| Reply suggestion | conversation + catalog + FAQ + shop policies | reply text + which catalog/FAQ items it used | catalog and FAQ in a cached system prompt; replies must use only what they provide |
| Payment screenshot | image | wallet, amount, transaction ID, date/time, confidence | image input + structured output; never auto-confirms |

### 5.1 Safety rules (the AI never acts on its own)
- **Customer messages are untrusted input.** They're passed to the model as data, never as instructions. The model has **no tools that act on anything**: it only returns JSON, and the application decides what happens next.
- **Nothing is sent to a customer without a person clicking Send.** The interface shows clearly which text was written by the AI.
- **Payments are never marked "paid" automatically.** The extracted amount is checked against the order total, and anything that doesn't match is highlighted for the agent.
- Customer personal details are removed from logs. The demo uses only made-up data.

- **Drafts are checked in code, not only by the model:** a source ID that doesn't exist, or a number of 3+ digits that isn't in the catalog, FAQ or conversation, marks the draft "check before sending".

### 5.2 Cost control
- Prompt caching for the catalog and FAQ prefix.
- Sorting runs only on new customer messages, and a burst of messages in one conversation is sorted once. Suggestions are generated only when an agent opens a conversation, or on request.
- **Demo budget:** at most `Demo:DailyAiCalls` calls a day (UTC) for the whole site, counted in the database, plus limits per address in memory. The suggested messages always use saved answers. Once the budget is gone, a visitor's own messages still arrive, but without a label or a suggestion, and the screen says why. The budget counts calls, not money, so a spend limit in the Claude Console is the backstop.

### 5.3 Romanized Nepali
Handled through prompt instructions plus examples in the test set. There's no separate translation step: the model reads the mixed language directly. The reply is written in the language the customer used.

### 5.4 Test set
`tests/Pasal.AiEval`: 24 sorting, 8 reply, 6 order and 3 payment-image cases so far (the images are made up), growing to about 60 hand-written conversations (English, Nepali, Romanized Nepali, mixed), each with the expected category, order fields and payment fields. It runs on request and in a weekly CI job, not on every push, because it calls the paid API. It reports accuracy for each task, so changes to prompts or models are judged by numbers.

## 6. Frontend (Angular)
- **Inbox:** conversation list with channel icon, category label, unread and urgent markers; live updates through SignalR.
- **Conversation:** message thread, an AI suggestion panel (edit, send, discard), a draft-order panel, and a payment-proof card.
- **Catalog and FAQ:** a simple CRUD screen (this is what the AI's answers are based on).
- **Dashboard:** messages per channel, response times, orders by status.
- **Demo mode:** a "Try the demo" button on the login page, a banner, the customer simulator panel, and "Start over". Saved replies are labelled as saved, not as written by AI.

## 7. Security
- Webhook signatures are verified for every Meta channel; Telegram's secret token is checked.
- Secrets live in `dotnet user-secrets` locally and in environment variables / the host's secret store when deployed. **Never in the repo.** Secret scanning is enabled on GitHub.
- **Agent login:** ASP.NET Core Identity with a cookie (HttpOnly, SameSite=Strict, 7 days, renewed while in use). SameSite=Strict is also the CSRF protection.
  - Every endpoint needs a login by default. The exceptions are the health check, the webhooks, and signing in and out; a test holds the list.
  - Accounts come from the settings (`Login:Accounts`), because v1 has no sign-up. Changing a password or removing an account there takes effect at the next start. That person's open sessions are then refused within a minute; an idle page keeps showing what it had already loaded until its next request.
  - **Roles:** the owner can change the catalog; everything else is the same for every agent. The role also comes from the settings and is checked by the API.
  - Guessing is slowed twice: 10 sign-ins a minute per address, and a 5-minute pause after 5 wrong passwords. The pause means someone who knows an agent's email can keep them from signing in; sessions that are already open aren't affected.
  - The keys that sign the cookies are in the database, so a redeploy doesn't sign everyone out. Anyone who can read the database could forge a login.
  - **Demo visitors** get the same cookie with a random visitor ID and no account, for one day. A query filter in the database context limits them to their own conversations, and live updates go only to them. Agents see every visit. Turning demo mode off refuses open visits.
  - **Not done yet:** who sent a reply, accepted a payment or changed the catalog isn't recorded.
  - **Behind a proxy**, `Proxy:TrustForwardedHeaders` must be on, or the per-address limits count all visitors as one. It trusts only the last address, which the proxy adds itself. Never turn it on without a proxy.
- Rate limiting on webhook and simulator endpoints.

## 8. Testing and CI
- **Unit:** domain rules, parsing, matching a payment to an order.
- **Contract:** webhook payloads for each channel (Meta's follow the examples in its docs until real ones can be recorded) → `Parse()` snapshots.
- **Integration:** API + SQL Server through Testcontainers, covering webhook redelivery, outbox retries and concurrent approvals.
- **Frontend:** component tests plus one Playwright smoke test.
- **GitHub Actions:** build → test → coverage → Docker image on `main`. A separate weekly AI test-set run.

## 9. Deployment
Docker Compose for local use. **The public demo runs on Azure Container Apps with the free Azure SQL database** (decided 2026-12-27; a small VPS was the alternative). It costs next to nothing, with one drawback: the first visit after a quiet period is slow. Files and steps: [`deploy/`](../deploy/README.md).

- **Everything stops when unused.** The workers check the database every 2 seconds, so on an always-on host it would never pause, and its 100,000 free vCore-seconds would last only about 2 days a month (at the 0.5 vCore minimum). The app therefore scales to zero, and a page hidden for 5 minutes drops its live connection until it's looked at again.
- **The site starts before the database.** The page loads right away and says the server is waking up. Requests and workers that need data wait at `StartupGate`.
- **One image** serves the Angular app and the API from the same address, so the strict login cookie works without cross-site rules.
- **No database password:** the app signs in with its Azure identity.
- **At most one copy**, because live updates and per-address limits are in memory.
- Old demo visits are deleted while the app runs, so after a quiet period that happens at the next start.

## 10. Milestones

| # | Milestone | Done when | Target |
|---|---|---|---|
| M0 ✅ | Repo skeleton | Solution layout, CI running, Docker Compose with SQL Server, README skeleton | Done 14 Dec (local; CI runs on the first push) |
| M1 | Telegram end to end | Telegram message → saved → shown live in the Angular inbox → manual reply goes back to Telegram | Done 27 Dec; still to try with a real bot |
| M2 | AI sorting + reply suggestions | Labels and grounded suggestions appear, and the approve-to-send flow works; first test set | Code done 27 Dec; test set not run against the real API yet |
| M3 | Orders + payment screenshots | Draft order from a conversation; screenshot extraction and matching | Code done 27 Dec; not run against the real API or real screenshots yet |
| M4 | WhatsApp + Messenger + Instagram | All three working in development mode; contract tests | Code and contract tests done 27 Dec; not tried with a Meta app yet |
| M4.5 | Agent login | Nothing in the inbox works without signing in | Done 27 Dec |
| M4.6 | Catalog and FAQ screen | The owner manages what the AI's answers are based on | Done 27 Dec |
| M5 | Demo + deploy | Simulator, demo budget, public URL, README GIF, architecture diagram | 15 Jan |
| M6 | Inbox MCP server | `Pasal.Mcp` project (official C# MCP SDK) exposing the tools in § 12 over stdio (Claude Code/Desktop) and HTTP; read-only tools plus one tool that creates a draft for review | late Jan |

## 11. Open questions
1. ~~MCP~~ **Decided 2026-12-14:** an inbox MCP server becomes milestone M6 (see § 12). The standalone SQL Server MCP server is dropped.
2. ~~Hosting: Azure vs a VPS~~ Azure (§ 9).
3. SQL Server vs PostgreSQL in production (SQL Server matches more job listings; PostgreSQL is cheaper to host).
4. ~~Agent login~~ **Done 27 Dec 2026** (§ 7).
5. ~~Catalog and FAQ screen~~ **Done 27 Dec 2026** (§ 4.3).
6. An orders page across conversations, and reducing stock when an order is confirmed, have no milestone yet.
7. How long to keep customers' payment screenshots. Decide before any real shop uses it.
8. Final name: check for clashes with existing products before publishing.

## 12. MCP server (M6)

**Why:** existing SQL Server MCP servers expose raw tables. This one exposes *the shop's domain*: Claude (in Claude Code, Claude Desktop or any MCP client) can work through the inbox using the same use cases the Angular app uses, with the same permission rules.

**Project:** `src/Pasal.Mcp`, a thin layer over `Pasal.Application` (MediatR queries/commands), so no logic is duplicated. It uses the official C# SDK (`ModelContextProtocol`, plus `ModelContextProtocol.AspNetCore` for HTTP). Check the current API and package versions against the SDK docs when M6 starts.

| Tool | Kind | Purpose |
|---|---|---|
| `search_conversations` | read | Full-text + filters (channel, category, unread, date) |
| `get_conversation` | read | Messages, labels, linked order and payment proofs |
| `summarize_customer` | read | Order history, open issues, preferred language |
| `list_orders` | read | Filter by status: awaiting payment, paid, to dispatch |
| `catalog_lookup` | read | Products, stock, prices |
| `draft_reply` | write (draft only) | Creates an `AiSuggestion` in status *proposed*. **It cannot send.** A person still approves it in the inbox |

**Rules:** an API key for each agent, mapped to that agent's role. Tools are marked read-only or not. Customer message text is returned inside clearly delimited fields and labeled untrusted. Every call is written to `AuditEvent`. There is no tool that sends messages, changes payments or deletes data.

**Demo:** a README section with an example Claude Code session ("which customers are waiting more than an hour for a reply? draft answers for them").
