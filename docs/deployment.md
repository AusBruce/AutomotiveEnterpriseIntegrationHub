# Deployment

This is the planned deployment process for AEIH-007. Select an approved region and validate .NET 10 support, identity configuration and HTTP limits for the Functions hosting plan before committing the Bicep parameters. Linux Flex Consumption is the proposed starting plan. Workflows use Logic Apps Consumption. [Azure Functions isolated worker guide](https://learn.microsoft.com/en-us/azure/azure-functions/dotnet-isolated-process-guide) · [Azure Functions hosting options](https://learn.microsoft.com/en-us/azure/azure-functions/functions-scale)

## Resource and identity boundaries

| Component | Deployment intent |
| --- | --- |
| Functions | v4 isolated .NET 10, HTTPS, App Service authentication with Entra, runtime managed identity, and environment-specific partner settings |
| Logic Apps | Consumption workflow definitions under `infra/logicapps`, system-assigned identity, recurrence disabled until smoke checks pass, and secure handling of action inputs and outputs |
| Storage | Private data containers for raw, canonical and run state. Configure host and deployment storage access separately from application data and apply retention by data type. |
| Monitoring | Workspace-based Application Insights, Log Analytics diagnostics, alert rules and action groups |
| Delivery | Modular Bicep with environment parameter files, GitHub Actions and separate federated deployment identity scoped to the target environment |

Use the Logic App HTTP action with an Entra audience matching the Function App registration. Configure the Function App to reject unauthenticated calls, and authorise the Logic App principal and approved operator callers. If the trigger uses Functions `Anonymous` auth level to avoid function keys, verify the Azure authentication layer covers both routes. Give the Function identity narrowly scoped blob data roles and grant host or deployment storage permissions according to the selected plan. Reuse the existing OpenTelemetry pipeline and ensure audit events can be correlated without preserving sensitive action bodies. [Managed identity in Logic Apps](https://learn.microsoft.com/en-us/azure/logic-apps/create-managed-service-identity) · [Functions authentication from Logic Apps](https://learn.microsoft.com/en-us/azure/logic-apps/logic-apps-azure-functions)

## Delivery sequence

Register the integration storage layer with `AddInventoryBlobStorage(configuration.GetSection("Storage"))` alongside the OEM adapters when wiring the host. For Azurite, use `Storage:ConnectionString=UseDevelopmentStorage=true` and the [local test commands](testing-strategy.md#azurite-verification). In Azure, supply an HTTPS `Storage:ServiceUri` and optionally `Storage:ManagedIdentityClientId` for a user-assigned identity. The client uses `DefaultAzureCredential` with Managed Identity available and developer and environment credentials excluded. Deployment owns provisioning the private containers `raw-payloads`, `canonical-snapshots`, and `integration-runs`. Disable account-level public blob access and scope the application's data permissions to these containers. Preserve manifests and any required recovery artifacts for at least seven days from the original acceptance. [Azure Identity credential chains](https://learn.microsoft.com/en-us/dotnet/azure/sdk/authentication/credential-chains)

Configure the [two verified Mocki endpoints](api-contracts.md#verified-oem-http-contracts) in development parameters with their expected envelope identities. Keep the partner list and endpoints deployment-controlled. Use the captured fixtures in PR checks and reserve live calls for approved smoke runs. Verify hosting limits, DNS and outbound HTTPS access from the Function App; successful fetches during contract analysis do not establish Azure reachability.

1. In PR CI, restore, build and test the solution, lint Bicep and validate workflow definitions. Publish a versioned Functions package and test results.
2. For a trusted branch and protected GitHub environment, authenticate with GitHub OIDC. Use environment-specific federated credentials, minimum permissions and explicit approval for deployment. Define role-assignment and Entra bootstrap responsibilities separately where more privilege is required.
3. Run and review Bicep what-if, then apply the approved environment parameters. Deploy the Functions package and workflow configuration from the same revision. Keep schedules disabled while verifying access.
4. Smoke test liveness, scoped authorisation, both external mocks, archives, deduplication and telemetry. Run one approved manual workflow and confirm per-partner results. Enable schedules after sign-off.
5. If rollback is needed, pause affected schedules, restore the last known good package and compatible configuration, and repeat the smoke checks. Review infrastructure rollback separately. Preserve archives and run manifests.

[GitHub Actions for Azure Functions](https://learn.microsoft.com/en-us/azure/azure-functions/functions-how-to-github-actions) · [Bicep deployment gates](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/validation-deployment-gates?tabs=github-actions)
