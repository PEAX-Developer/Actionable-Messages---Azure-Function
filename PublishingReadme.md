# Publishing with private storage and managed identity

This describes how the function app is published when Azure Policy disables shared key access and public network access on the storage account. If your storage account allows both, the steps in [README.md](README.md) are enough.

## How it fits together

- Visual Studio uploads the package to the function app's publishing (SCM) endpoint, signed in as you.
- The function app writes the package to the storage account using a **user-assigned managed identity**.
- The function app reaches the storage account through **private endpoints** in a virtual network.
- The function app's own URL stays public, so Outlook can still call it.

## Current settings

### Publish profile

| Setting | Value |
| --- | --- |
| Publish method | One Deploy |
| Configuration | `Release` |
| Target framework | `net11.0` |
| Runtime | `linux-x64` |
| Operating system | Linux |
| Remote build | No |

Publish profiles are local to each machine and aren't committed.

### Azure resources

Replace these names with your own if you're setting up a new environment.

| Resource | Name |
| --- | --- |
| Resource group (`uksouth`) | `ActionableMessages` |
| Function app (Flex Consumption) | `feedbackcollector` |
| Storage account | `feedbacksample` |
| User-assigned identity | `feedbackcollector-id` |
| Virtual network | `feedback-vnet` (`10.20.0.0/16`) |
| Integration subnet | `functions` (`10.20.1.0/24`, delegated to `Microsoft.App/environments`) |
| Private endpoint subnet | `endpoints` (`10.20.2.0/24`) |
| Private endpoints | `feedback-blob-pe`, `feedback-table-pe` |
| Private DNS zones | `privatelink.blob.core.windows.net`, `privatelink.table.core.windows.net` |

Private endpoints and private DNS zones are charged separately.

## Azure configuration

You need permission to create resources and assign roles (for example Owner, or Contributor plus Role Based Access Control Administrator). The commands are for PowerShell in Azure Cloud Shell, run in order in one session.

```powershell
$rg = 'ActionableMessages'
$app = 'feedbackcollector'
$sa = 'feedbacksample'
az account set --subscription <subscription-id>
```

### 1. Create and attach the managed identity

```powershell
az identity create -g $rg -n feedbackcollector-id -l uksouth
$id = az identity show -g $rg -n feedbackcollector-id | ConvertFrom-Json
az functionapp identity assign -g $rg -n $app --identities $id.id
```

### 2. Assign storage roles

```powershell
$saId = az storage account show -g $rg -n $sa --query id -o tsv
foreach ($role in 'Storage Blob Data Contributor', 'Storage Blob Data Owner', 'Storage Table Data Contributor') {
	az role assignment create --assignee-object-id $id.principalId --assignee-principal-type ServicePrincipal --role $role --scope $saId
}
```

| Role | Used for |
| --- | --- |
| Storage Blob Data Contributor | Deployment package |
| Storage Blob Data Owner | Functions host storage (also covers the deployment package) |
| Storage Table Data Contributor | Feedback table |

Role assignments can take several minutes to take effect.

### 3. Set deployment storage authentication

```powershell
az functionapp deployment config set -g $rg -n $app --deployment-storage-auth-type UserAssignedIdentity --deployment-storage-auth-value $id.id
```

In the portal this is **Function App** > **Settings** > **Deployment settings**.

### 4. Add private networking

```powershell
az provider register --namespace Microsoft.App --wait
az network vnet create -g $rg -n feedback-vnet -l uksouth --address-prefixes 10.20.0.0/16
az network vnet subnet create -g $rg --vnet-name feedback-vnet -n functions --address-prefixes 10.20.1.0/24 --delegations Microsoft.App/environments
az network vnet subnet create -g $rg --vnet-name feedback-vnet -n endpoints --address-prefixes 10.20.2.0/24

foreach ($svc in 'blob', 'table') {
	$zone = "privatelink.$svc.core.windows.net"
	az network private-endpoint create -g $rg -n "feedback-$svc-pe" --vnet-name feedback-vnet --subnet endpoints --private-connection-resource-id $saId --group-id $svc --connection-name "feedback-$svc"
	az network private-dns zone create -g $rg -n $zone
	az network private-dns link vnet create -g $rg -z $zone -n "feedback-$svc-link" --virtual-network feedback-vnet --registration-enabled false
	az network private-endpoint dns-zone-group create -g $rg --endpoint-name "feedback-$svc-pe" -n default --private-dns-zone $zone --zone-name $svc
}

az functionapp vnet-integration add -g $rg -n $app --vnet feedback-vnet --subnet functions
```

### 5. Update application settings

```powershell
az functionapp config appsettings set -g $rg -n $app --settings `
  "AzureWebJobsStorage__accountName=$sa" `
  "AzureWebJobsStorage__credential=managedidentity" `
  "AzureWebJobsStorage__clientId=$($id.clientId)" `
  "FeedbackTableServiceUri=https://$sa.table.core.windows.net" `
  "FeedbackStorageClientId=$($id.clientId)"

az functionapp config appsettings delete -g $rg -n $app --setting-names AzureWebJobsStorage FeedbackStorageConnection DEPLOYMENT_STORAGE_CONNECTION_STRING
az functionapp restart -g $rg -n $app
```

The Actionable Messages settings listed in [README.md](README.md#azure-application-settings) are still required.

On an app that's already running, code without managed identity support stops working once the connection strings are removed, so publish straight afterwards.

## Solution changes

These are already in the repository:

- `FeedbackSample.csproj` references the `Azure.Identity` package.
- `Program.cs` connects to table storage with the managed identity when `FeedbackTableServiceUri` is set. `FeedbackStorageClientId` is then required. Otherwise it uses `FeedbackStorageConnection`, falling back to `AzureWebJobsStorage`.

Local development still uses `local.settings.json` with a connection string or Azurite.

## Publish

1. In Visual Studio, sign in with an account that can deploy to the function app.
2. Right-click `FeedbackSample` and select **Publish**.
3. For a new profile, choose your Azure Function App (Linux) and check the settings match [Publish profile](#publish-profile).
4. Select **Publish**.
5. Submit and refresh a feedback card to check the function key and table access.

## Troubleshooting

| Publish error | Likely cause |
| --- | --- |
| `Key based authentication is not permitted on this storage account` | Deployment settings still use a connection string (step 3). |
| `403 (This request is not authorized to perform this operation.)` | The storage network rules are blocking the app. Check the private endpoints, DNS zone links and virtual network integration (step 4). |
| `403` mentioning `using this permission` | A role assignment is missing or hasn't taken effect yet (step 2). |

To check the storage account's network settings:

```powershell
az storage account show -g $rg -n $sa --query "{sharedKey:allowSharedKeyAccess, public:publicNetworkAccess, defaultAction:networkRuleSet.defaultAction}"
```

With public access disabled, you may be unable to browse blobs or tables in the portal from outside the virtual network.
