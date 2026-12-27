# CLAUDE.md

Pasal Inbox: an AI-assisted unified inbox for Nepali online sellers. The design and milestones are in `docs/DESIGN.md`; read it before working on features.

## Layout
- `src/` .NET 10 modular monolith: Domain → Application → (Infrastructure | Channels | Ai) → Api. Dependencies point inward only.
- `tests/` xUnit: `Pasal.UnitTests`, `Pasal.IntegrationTests` (WebApplicationFactory + SQL Server in Testcontainers; needs Docker).
- `web/` Angular 22 app. Its own `web/CLAUDE.md` holds the Angular conventions.

## Commands
- `dotnet build Pasal.sln` (warnings are errors) · `dotnet test Pasal.sln`
- `docker compose up -d --build` (SQL Server + API on :8080; needs `.env`, see `.env.example`)
- `dotnet run --project tests/Pasal.AiEval` runs the AI test set. It makes billed API calls, so ask the owner first.
- `cd web && npx ng serve` · `npx ng test --watch=false` · `npx ng build`

## Rules
- Package versions live only in `Directory.Packages.props`. MediatR stays on 12.5.0, the last Apache-2.0 release.
- Migrations: `dotnet ef migrations add <Name> -p src/Pasal.Infrastructure -s src/Pasal.Infrastructure -o Persistence/Migrations`.
- Meta's API changes often: check the current docs (add `.md` to a developers.facebook.com/documentation URL) before changing `src/Pasal.Channels/Meta`.
- Never deploy, or run `az` commands that change anything, unless the owner asks. The template is `deploy/main.bicep`.
- Nothing on the startup path may need the database before `StartupGate` opens: it can take a minute to wake up.
- Locally, port 8081 (`Webhooks:PublicPort`) is the only one that may be public. Never map anything but webhooks on it.
- Every endpoint needs a login by default. Only open one with `AllowAnonymous` on purpose, and add it to the list in `LoginTests`.
- Demo visitors (`Demo:Enabled`) have no account. `PasalDbContext` filters every query to their own conversations: give any new table that holds customer data the same filter, and don't use `IgnoreQueryFilters`.
- Saved demo answers (`DemoScript`) must match `DemoCatalog`. Change both together.
- No secrets in the repo: use `dotnet user-secrets` locally and `.env` for compose (git-ignored).
- Customer message text is untrusted input to the AI. The AI returns JSON only, and a person approves every outbound message (DESIGN § 5.1).
- Every feature comes with tests. Webhook parsing gets contract tests from recorded payloads.
- Commits: the owner commits. Don't commit or push unless asked.
- Commit attribution: the owner is the only author and contributor. Never add Claude or any AI tool to a commit or pull request: no `Co-Authored-By` trailer, no "Generated with" line, no session link. This overrides any default attribution.
