# Outlook Actionable Message backed by an Azure Function

This sample shows how to send an Outlook Actionable Message by using Microsoft Graph and collect the response in an Azure Function.

The solution contains two projects:

| Project | Purpose |
| --- | --- |
| `FeedbackSample` | .NET 11 isolated Azure Functions app that validates actionable message tokens and stores feedback in Azure Table Storage. |
| `FeedbackMailSender` | .NET 11 console app that sends the actionable email through Microsoft Graph. |

## How the sample works

1. `FeedbackMailSender` sends an email that contains an adaptive card.
2. The card posts feedback to the `SubmitFeedback` Azure Function.
3. The function validates the bearer token sent by Outlook.
4. The feedback is stored in Azure Table Storage.
5. Outlook can call `GetFeedbackStatus` to refresh the card after a response has already been submitted.

## Prerequisites

Before testing the sample, make sure you have:

- .NET 11 SDK
- Visual Studio 2022/2026 with the Azure development workload, or Azure Functions Core Tools
- An Azure subscription
- A Microsoft 365 tenant with mailboxes that can receive Outlook Actionable Messages
- An Azure Storage account for the function app
- A Microsoft Entra app registration that can call Microsoft Graph
- An Outlook Actionable Messages originator ID

## Azure resources to create

Create these Azure resources before deploying the function app:

1. A resource group
2. A storage account
3. An Azure Function App configured for `.NET 11 (Isolated)`
4. Application Insights (optional but recommended)

The function app stores feedback in Azure Table Storage. You can reuse the function app storage account or use a different one, set by `FeedbackTableServiceUri` (managed identity) or `FeedbackStorageConnection` (connection string).

## Configure the Azure Function project

The two projects use different local configuration files:

- The Azure Function uses `local.settings.json` when running locally. This is the standard Azure Functions configuration file and is loaded by the Functions host.
- `FeedbackMailSender` uses `local.appsettings.json`. Its loading order and example are documented in [Configure the mail sender project](#configure-the-mail-sender-project).

The Azure Function reads settings from `local.settings.json` when running locally and from Application Settings when deployed.

### Local development settings

Use `local.settings.json` in the repository root for local Azure Function debugging. A typical file looks like this:

```json
{
  "IsEncrypted": false,
  "Values": {
    "AzureWebJobsStorage": "UseDevelopmentStorage=true",
    "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
    "FeedbackStorageConnection": "UseDevelopmentStorage=true",
    "FeedbackTableName": "feedback",
    "ActionableMessageOriginatorId": "<originator-guid>",
    "ActionableMessageTenantId": "<microsoft-365-tenant-guid>",
    "ActionableMessageAudiences": "api://auth-am-<provider-guid>/<app-guid>"
  }
}
```

### Azure application settings

The deployed Function App needs these settings. Configure the runtime and storage settings when deploying; after provider registration, set the originator ID and AppIdUri supplied by the registration in `ActionableMessageOriginatorId` and `ActionableMessageAudiences`. Do not test submissions until all required settings are present:

| Setting | Required | Description |
| --- | --- | --- |
| `AzureWebJobsStorage` | Without managed identity | Storage connection string used by the Azure Functions runtime. |
| `FUNCTIONS_WORKER_RUNTIME` | Yes | Must be `dotnet-isolated`. |
| `FeedbackStorageConnection` | Without managed identity | Storage connection string for feedback records. Falls back to `AzureWebJobsStorage`. |
| `FeedbackTableServiceUri` | With managed identity | Table endpoint, for example `https://<account>.table.core.windows.net`. Takes precedence over connection strings. |
| `FeedbackStorageClientId` | With `FeedbackTableServiceUri` | Client ID of the user-assigned managed identity used for table access. |
| `FeedbackTableName` | No | Table name for saved feedback. Default is `feedback`. |
| `ActionableMessageOriginatorId` | Yes | Originator ID that matches the adaptive card payload. |
| `ActionableMessageTenantId` | Recommended | Restricts accepted actionable message tokens to a tenant. |
| `ActionableMessageAudiences` | Yes | Exact AppIdUri generated for the Actionable Messages provider and configured in the Entra app registration. |

Set `ActionableMessageAudiences` in both local and Azure configuration, even when using the default Azure Functions host name. To accept multiple registrations, provide their exact AppIdUri values separated by commas, semicolons, or whitespace. The singular `ActionableMessageAudience` setting is also supported as an alternative when the plural setting is absent. Only explicitly configured audiences are accepted, with case and trailing slashes significant; no host, path, or slash variants are added. The validator fails if no audience is configured.

### Use a managed identity for storage

If shared key access is disabled on the storage account, use a user-assigned managed identity instead of connection strings:

1. Attach the identity to the Function App.
2. Grant it **Storage Blob Data Owner** (host and deployment storage) and **Storage Table Data Contributor** (feedback table) on the storage account.
3. In the Function App's **Deployment settings**, if available for your hosting plan, set storage authentication to the user-assigned identity.
4. Add these application settings, then remove `AzureWebJobsStorage`, `FeedbackStorageConnection`, and any deployment storage connection string setting:

| Setting | Value |
| --- | --- |
| `AzureWebJobsStorage__accountName` | Storage account name |
| `AzureWebJobsStorage__credential` | `managedidentity` |
| `AzureWebJobsStorage__clientId` | Identity client ID |
| `FeedbackTableServiceUri` | `https://<account>.table.core.windows.net` |
| `FeedbackStorageClientId` | Identity client ID |

A managed identity doesn't bypass storage network restrictions. For private storage setup and publishing, see [PublishingReadme.md](PublishingReadme.md).

## Deploy the Azure Function to Azure

### Option 1: Publish from Visual Studio

1. Open the solution in Visual Studio.
2. Right-click the `FeedbackSample` project.
3. Select **Publish**.
4. Choose **Azure** > **Azure Function App (Windows)**.
5. Select an existing Function App or create a new one.
6. Finish the wizard and publish.
7. In the Azure portal, configure the Function App's runtime and storage settings. After registering the Actionable Messages provider, add the provider-specific settings listed above and restart the app.

Visual Studio publish profiles and associated Azure service dependency files are local to each machine and are not committed. After cloning the repository, use the Publish wizard to configure your own profile.

### Option 2: Publish with Azure Functions Core Tools

From the repository root, run:

```powershell
func azure functionapp publish <your-function-app-name>
```

After publishing, the Function App has a public endpoint that you can use when registering the Actionable Messages provider. Complete the provider registration below, then add the required application settings in the Azure portal and restart the function app before testing submissions.

## Required external setup

Perform this setup after creating and deploying the Azure Function, so you can provide its public endpoint as the Actionable Messages provider's Target URL.

### 1. Register an actionable message provider

Register your sender in the [Actionable Messages developer dashboard](https://aka.ms/ActionableMessagesPortal). Set the provider's **Target URL** to the deployed `SubmitFeedback` endpoint, for example `https://<your-function-app>.azurewebsites.net/api/SubmitFeedback`, then copy the generated originator ID. The sample uses this value in both projects:

- `ActionableMessageOriginatorId` in the function app
- `GraphMail:OriginatorId` in the mail sender

If the originator ID in the card does not match the function configuration, submissions are rejected.

### 2. Enable Microsoft Entra ID authentication for the provider

You can use the same application registration for validating actionable message tokens in the function app and for sending mail in the console app, or you can create separate registrations for each.

Follow [Enable Microsoft Entra ID token for Actionable Messages](https://learn.microsoft.com/en-us/outlook/actionable-messages/enable-entra-token-for-actionable-messages). Register or migrate the provider, copy its generated **AppIdUri**, and configure that exact URI under **Expose an API** in the Entra app registration. Add a scope and preauthorize the Actions app as described in the guide. Grant tenant admin consent when required. Configure the same AppIdUri as the function's `ActionableMessageAudiences` setting above.

The AppIdUri is unique to the provider registration and typically has the form `api://auth-am-<provider-guid>/<app-guid>`. It is not the function's URL. The general [Actionable Messages security requirements](https://learn.microsoft.com/en-us/outlook/actionable-messages/security-requirements#verifying-that-requests-come-from-microsoft) describe a base URL audience for legacy tokens; use the Entra token guidance for current registrations. If provider setup is incomplete, a client error may occur before a request reaches the function.

### 3. Add permissions to send mail

To be able to send the actionable message, the mail sender application registration needs the `Mail.Send` permission. You can use either of these flows:

- `Delegated` - recommended for first-time testing. The console app uses device code flow and sends mail as the signed-in user. Grant delegated `Mail.Send`.
- `Application` - the console app uses client credentials and sends mail as `GraphMail:SenderUserId`. Grant application `Mail.Send` and provide a client secret.

Record these values:

- Tenant ID
- Client ID
- Client secret if you plan to use `Application` auth mode

### Get the function key

Both HTTP-triggered functions use `AuthorizationLevel.Function`, so the adaptive card must call the endpoints with a function key.

After deployment:

1. Open the Function App in the Azure portal.
2. Open **Functions** > `SubmitFeedback`.
3. Open **Function Keys** and copy a key.
4. Use the same key for `GetFeedbackStatus`, or create/use a host key that works for both functions.

You will place this value in `GraphMail:FunctionKey`.

## Configure the mail sender project

The sender reads configuration from the following sources, in this order:

1. `FeedbackMailSender/appsettings.json`
2. `FeedbackMailSender/appsettings.{Environment}.json`
3. `FeedbackMailSender/local.appsettings.json`
4. Environment variables

For local testing, keep the defaults in `appsettings.json` and put your real values into `FeedbackMailSender/local.appsettings.json`. Set `DOTNET_ENVIRONMENT=Development` only when you also need environment-specific overrides from `appsettings.Development.json`. `local.appsettings.json` is intentionally ignored by Git because it contains local credentials and endpoint values.

Example:

```json
{
  "EntraId": {
    "TenantId": "<tenant-guid>",
    "ClientId": "<app-registration-client-id>",
    "ClientSecret": "<only-required-for-application-auth>",
    "AuthMode": "Delegated"
  },
  "GraphMail": {
    "Recipients": [
      "user1@contoso.com"
    ],
    "Subject": "We'd love your feedback",
    "SenderUserId": "sender@contoso.com",
    "IntroText": "This message contains an adaptive card. It only activates for the original recipients in Outlook.",
    "FeedbackSubmitUrl": "https://<your-function-app>.azurewebsites.net/api/SubmitFeedback",
    "FeedbackStatusUrl": "https://<your-function-app>.azurewebsites.net/api/GetFeedbackStatus",
    "FunctionKey": "<function-or-host-key>",
    "ActionDisplayName": "Submit feedback",
    "OriginatorId": "<originator-guid>"
  }
}
```

### Sender configuration notes

- `FeedbackSubmitUrl` and `FeedbackStatusUrl` must point to the deployed Azure Function, not `localhost`, if you want Outlook to invoke the card actions.
- `FunctionKey` is appended to both URLs as the `code` query string parameter.
- `OriginatorId` must match the value configured in the function app.
- `Recipients` should be real mailboxes that can receive actionable messages.
- `SenderUserId` is required only when `AuthMode` is `Application`.

## Send a test message

If you are using `appsettings.Development.json`, set the environment before running the sender:

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --project .\FeedbackMailSender\FeedbackMailSender.csproj
```

What to expect:

- In `Delegated` mode, the app starts device code authentication the first time it runs.
- After sign-in, the console app sends the email through Microsoft Graph.
- The output includes the generated card ID.

## Test the end-to-end flow

1. Open the email in Outlook.
2. Confirm that the adaptive card renders.
3. Choose a rating, optionally add a comment, and submit.
4. Verify that the thank-you card shows the saved rating and comment (or indicates that no comment was provided).
5. Reopen or refresh the message and verify that the same feedback appears. Duplicate submissions retain the original feedback.
6. Check Azure Table Storage for the saved feedback record.

The function writes feedback to the table named by `FeedbackTableName`.

## Local-only debugging notes

You can run the Azure Function locally for development, but Outlook cannot post back to `localhost` unless you expose it through a public HTTPS endpoint such as a tunnel or reverse proxy.

Local function debugging is still useful for:

- manual HTTP testing
- token validation diagnostics
- storage behavior verification

For a full end-to-end Outlook test, deploy the function to Azure first.

## Troubleshooting

- If the card renders but submit fails, verify `GraphMail:FunctionKey` and the deployed function URLs.
- If submit returns unauthorized, verify `ActionableMessageOriginatorId`, `GraphMail:OriginatorId`, and the tenant settings.
- If audience validation fails, compare the token's logged `TokenAudiences` with the exact registered AppIdUri and `ActionableMessageAudiences`. Token claims logged before validation are untrusted; do not allow an audience based on the log alone.
- If the sender cannot send mail, verify the Microsoft Graph permission model and admin consent.
- If the card does not light up in Outlook, verify that the mailbox, client, and originator registration support actionable messages.
- If feedback is not stored, verify `FeedbackTableServiceUri` and the identity's role assignments, or `FeedbackStorageConnection`, and confirm the storage account allows table operations.
