using 'main.bicep'

// Values come from the environment, so that no secret is ever in the repo. See deploy/README.md.
param image = readEnvironmentVariable('PASAL_IMAGE')
param registryUser = readEnvironmentVariable('PASAL_REGISTRY_USER', '')
param registryToken = readEnvironmentVariable('PASAL_REGISTRY_TOKEN', '')
param ownerEmail = readEnvironmentVariable('PASAL_OWNER_EMAIL')
param ownerPassword = readEnvironmentVariable('PASAL_OWNER_PASSWORD')
param anthropicApiKey = readEnvironmentVariable('PASAL_ANTHROPIC_API_KEY', '')
