// Pasal Inbox on Azure: one container that stops when nobody uses it, and the free Azure SQL database.
// Everything lives in one resource group, so deleting that group removes all of it.

@description('Close to the visitors. The first free database fixes the region of all later ones.')
param location string = resourceGroup().location

@description('The full image name, for example ghcr.io/owner/pasal-inbox:<commit>.')
param image string

@description('Needed while the image is private: a GitHub user and a token that can only read packages.')
param registryUser string = ''
@secure()
param registryToken string = ''

param ownerEmail string
@secure()
@minLength(12)
param ownerPassword string

@description('Leave empty to run on saved answers only, without AI costs.')
@secure()
param anthropicApiKey string = ''
@minValue(0)
param dailyAiCalls int = 100

var name = 'pasal'
var suffix = uniqueString(resourceGroup().id)
var useAi = !empty(anthropicApiKey)
var isPrivateImage = !empty(registryToken)

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-app'
  location: location
}

// There is no database password: only the app's own identity can sign in.
resource sqlServer 'Microsoft.Sql/servers@2023-08-01-preview' = {
  name: '${name}-${suffix}'
  location: location
  properties: {
    minimalTlsVersion: '1.2'
    administrators: {
      administratorType: 'ActiveDirectory'
      azureADOnlyAuthentication: true
      principalType: 'Application'
      login: identity.name
      sid: identity.properties.principalId
      tenantId: tenant().tenantId
    }
  }
}

// Lets Azure services reach the server's address, including other customers' ones. They still can't sign in.
resource allowAzure 'Microsoft.Sql/servers/firewallRules@2023-08-01-preview' = {
  parent: sqlServer
  name: 'AllowAllWindowsAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource database 'Microsoft.Sql/servers/databases@2023-08-01-preview' = {
  parent: sqlServer
  name: 'Pasal'
  location: location
  sku: {
    name: 'GP_S_Gen5'
    tier: 'GeneralPurpose'
    family: 'Gen5'
    capacity: 2
  }
  properties: {
    useFreeLimit: true
    // When the free allowance is used up, the demo stops until next month instead of costing money.
    freeLimitExhaustionBehavior: 'AutoPause'
    minCapacity: json('0.5')
    // No autoPauseDelay: Azure rejects any value of our own on the free offer.
    maxSizeBytes: 34359738368
    requestedBackupStorageRedundancy: 'Local'
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${name}-env'
  location: location
  properties: {
    // Logs can be watched live. Storing them would be a separately billed service.
    appLogsConfiguration: {}
  }
}

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: '${name}-inbox'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identity.id}': {}
    }
  }
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        allowInsecure: false
      }
      registries: isPrivateImage ? [
        {
          server: split(image, '/')[0]
          username: registryUser
          passwordSecretRef: 'registry-token'
        }
      ] : []
      secrets: concat(
        [
          {
            name: 'owner-password'
            value: ownerPassword
          }
        ],
        isPrivateImage ? [
          {
            name: 'registry-token'
            value: registryToken
          }
        ] : [],
        useAi ? [
          {
            name: 'anthropic-api-key'
            value: anthropicApiKey
          }
        ] : []
      )
    }
    template: {
      containers: [
        {
          name: 'app'
          image: image
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          env: concat(
            [
              {
                name: 'ConnectionStrings__Pasal'
                value: 'Server=tcp:${sqlServer.properties.fullyQualifiedDomainName},1433;Database=${database.name};Authentication=Active Directory Managed Identity;User ID=${identity.properties.clientId};Encrypt=true'
              }
              {
                name: 'Database__MigrateOnStartup'
                value: 'true'
              }
              {
                name: 'Database__SeedDemoCatalog'
                value: 'true'
              }
              {
                name: 'Proxy__TrustForwardedHeaders'
                value: 'true'
              }
              {
                name: 'Demo__Enabled'
                value: 'true'
              }
              {
                name: 'Demo__DailyAiCalls'
                value: string(dailyAiCalls)
              }
              {
                name: 'Ai__Enabled'
                value: string(useAi)
              }
              {
                name: 'Login__Accounts__0__Email'
                value: ownerEmail
              }
              {
                name: 'Login__Accounts__0__Password'
                secretRef: 'owner-password'
              }
              {
                name: 'Login__Accounts__0__IsOwner'
                value: 'true'
              }
            ],
            useAi ? [
              {
                name: 'ANTHROPIC_API_KEY'
                secretRef: 'anthropic-api-key'
              }
            ] : []
          )
        }
      ]
      scale: {
        // Stops when unused, which keeps it free. Never more than one: live updates and the per-address limits are in memory.
        minReplicas: 0
        maxReplicas: 1
      }
    }
  }
  dependsOn: [
    allowAzure
  ]
}

output url string = 'https://${app.properties.configuration.ingress.fqdn}'
