# Deploying to Azure

One container (site and API together) on Azure Container Apps, and the free Azure SQL database. Everything is in one resource group.

**Cost:** meant to stay within the free monthly allowances. The app stops when nobody uses it, and the database pauses after a quiet period (Azure sets how long on the free offer). If the database's allowance runs out, it stops until the next month instead of charging. Claude API calls are billed separately by Anthropic; set a spend limit in the Claude Console first. Prices and allowances change, so also set a budget alert in Azure (Cost Management → Budgets).

**First visit after a quiet period:** the container starts, and the database takes about a minute to wake up. The page says so while it waits.

## Before the first time

1. Create an Azure account and install the CLI: `brew install azure-cli`, then `az login`.
2. Create the resource group. The region can't be changed later: `az group create -n pasal-inbox -l centralindia`
3. On GitHub, run **Actions → Publish image**. The run's summary shows the image name.
4. While that image is private, create a classic GitHub token with only `read:packages`.

## Deploy or update

Put the values in `deploy/.env` (git-ignored). Quote them, and never paste them into a chat or an issue:

```sh
export PASAL_IMAGE='ghcr.io/<owner>/pasal-inbox:<commit>'
export PASAL_OWNER_EMAIL='...'
export PASAL_OWNER_PASSWORD='...'       # at least 12 characters
export PASAL_REGISTRY_USER='...'        # only while the image is private
export PASAL_REGISTRY_TOKEN='...'
export PASAL_ANTHROPIC_API_KEY='...'    # optional: without it the demo uses saved answers only
```

```sh
source deploy/.env
az deployment group what-if -g pasal-inbox -p deploy/main.bicepparam   # shows the changes, makes none
az deployment group create  -g pasal-inbox -p deploy/main.bicepparam --query properties.outputs.url.value -o tsv
```

Live logs: `az containerapp logs show -n pasal-inbox -g pasal-inbox --follow`

Remove everything, including the database: `az group delete -n pasal-inbox`

## Good to know

- The database has no password. Only the app's own Azure identity can sign in, and it is the server's administrator, because it also applies the migrations.
- Never run more than one copy: live updates and the per-address limits are kept in memory.
- The site trusts the last address in `X-Forwarded-For`, which Container Apps adds. With another proxy in front, such as a CDN, that has to change (`WebHosting.UseProxyHeaders`).
- Webhooks work at `https://<site>/webhooks/...`. After a quiet period the first one may time out while the app wakes up; Telegram and Meta retry. Set their keys as extra settings in `main.bicep` when needed.
