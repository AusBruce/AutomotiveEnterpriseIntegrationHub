# Deployment

[Fast CI and pre-push validation](operations/runbook.md#fast-ci) need no deployment identity or cloud resources. Keep the read-only Actions workflow enabled. Hosted validation for 007A–C is deferred to [AEIH-007E #42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42). Future Azure delivery stays under 007D with separate provisioning and deployment approvals.

## Local release rehearsal

For [007C #38](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/38), use the [native integration prerequisites](testing-strategy.md#integration-and-end-to-end-automation) and a clean full Git clone. Select the pinned Node and npm versions. Run from the root. Keep ports 10000, 5173 and 4173 free. Allow space for temporary checkouts, restores and two retained bundles.

```sh
python3 -B scripts/release_ci.py
```

The first run bootstraps the [007B merge](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/pull/43) at `4689ff8bee750a37302e805a98062a146db018c3` as the known-good baseline. The candidate is HEAD. To select another trusted, compatible prior commit with both CI scripts, pass `--baseline <full-sha>` to every command. Each uncached revision runs fast CI and full integration CI separately in a detached local clone. This includes the locked frontend install and `npm run build`. Release publishes use `dotnet publish` for each server with `-c Release`, framework-dependent DLLs and the source revision. Standard output and dependency names must match the [reviewed inventory](../scripts/release-files.txt). Review changes to that list alongside SDK or dependency changes.

### Package, inspect and deploy separately

```sh
python3 -B scripts/release_ci.py package
store="$HOME/.local/share/aeih-rehearsals"
candidate="$(git rev-parse HEAD)"
python3 -m json.tool "$store/$candidate/bundle/manifest.json"
python3 -B scripts/release_ci.py verify
python3 -B scripts/release_ci.py deploy
```

Each SHA has a private directory. Its bundle contains versioned Functions, ERP and frontend ZIPs and a manifest with UTC build time, test gates, filenames, byte sizes and SHA-256 for every archive and member. The local proof pins the manifest and the separate test adapter. Keep the mode-700 store outside the checkout. Pass `--store <directory>` consistently to use another location. Cached bundles are verified before reuse. A mismatch stops the run. Preserve the suspect directory for investigation and use a new store to rebuild. Local checksums assume a trusted store and do not establish publisher authenticity.

Deployment works from verified archives without building. Each activation gets fresh loopback hosts, TLS material, short-lived synthetic identities, Azurite and SQLite. The test adapter uses the existing local fixture via a worker startup hook outside the archives. Token validation, issuer, role checks and application code remain in the packaged worker. The production frontend is served statically without an API proxy. See [smoke verification](testing-strategy.md#release-verification) and the [rollback runbook](operations/runbook.md#release-rollback).

### Future Azure boundary

Any separately authorised 007D stage should consume the same verified ZIPs by full revision and digest, with independent provenance validation and target configuration. Exclude the local adapter, test identities and disposable data. The mock ERP is development-only. Rehearsal never provisions resources or publishes artifacts.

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

## Functions HTTP authentication

Require App Service Microsoft Entra authentication for both routes, limit allowed audiences to the API registration, and configure unauthenticated requests to return HTTP 401. Use Functions trigger level `Anonymous` to allow Entra bearer authentication without a shared Functions key. The worker verifies the bearer token against the configured tenant's v2 Entra issuer, signing keys, audience and token lifetime. Set `Authentication__TenantId` and `Authentication__Audience` to the approved tenant and the exact `aud` value. Use v2 access tokens. For app-only callers, configure the API registration to emit the `idtyp` optional access-token claim with value `app`. Delegated access tokens carry a scope in `scp`. [App Service Entra authentication](https://learn.microsoft.com/en-us/azure/app-service/configure-authentication-provider-aad) · [Entra optional claims](https://learn.microsoft.com/en-us/entra/identity-platform/optional-claims-reference)

Define the API app roles `Inventory.Sync.oem-a` and `Inventory.Sync.oem-b` and assign each caller only the requested partner role. Apply the assignments to managed identities and authorised operators as appropriate. Health requires a validated access token. Sync additionally requires the role for the normalized partner code. The worker uses signed bearer claims for its decision. `Authentication__AllowLocalAnonymous` defaults to off and only applies in Development without Azure hosting markers. Azure remains an AEIH-007 deployment and verification task.

## Delivery sequence

The Functions host registers integration storage alongside the OEM adapters. For Azurite, use `Storage:ConnectionString=UseDevelopmentStorage=true` and the [local test commands](testing-strategy.md#azurite-verification). In Azure, supply an HTTPS `Storage:ServiceUri` and optionally `Storage:ManagedIdentityClientId` for a user-assigned identity. The client uses `DefaultAzureCredential` with Managed Identity available and developer and environment credentials excluded. Deployment owns provisioning the private containers `raw-payloads`, `canonical-snapshots`, and `integration-runs`. Disable account-level public blob access and scope the application's data permissions to these containers. Preserve manifests and any required recovery artifacts for at least seven days from the original acceptance. [Azure Identity credential chains](https://learn.microsoft.com/en-us/dotnet/azure/sdk/authentication/credential-chains)

Configure the [two verified Mocki endpoints](api-contracts.md#verified-oem-http-contracts) in development parameters with their expected envelope identities. Keep the partner list and endpoints deployment-controlled. Use the captured fixtures in PR checks and reserve live calls for approved smoke runs. Verify hosting limits, DNS and outbound HTTPS access from the Function App; successful fetches during contract analysis do not establish Azure reachability.

1. In PR CI, restore, build and test the solution, lint Bicep and validate workflow definitions. Publish a versioned Functions package and test results.
2. For a trusted branch and protected GitHub environment, authenticate with GitHub OIDC. Use environment-specific federated credentials, minimum permissions and explicit approval for deployment. Define role-assignment and Entra bootstrap responsibilities separately where more privilege is required.
3. Run and review Bicep what-if, then apply the approved environment parameters. Deploy the Functions package and workflow configuration from the same revision. Keep schedules disabled while verifying access.
4. Smoke test liveness, scoped authorisation, both external mocks, archives, deduplication and telemetry. Run one approved manual workflow and confirm per-partner results. Enable schedules after sign-off.
5. If rollback is needed, pause affected schedules, restore the last known good package and compatible configuration, and repeat the smoke checks. Review infrastructure rollback separately. Preserve archives and run manifests.

[GitHub Actions for Azure Functions](https://learn.microsoft.com/en-us/azure/azure-functions/functions-how-to-github-actions) · [Bicep deployment gates](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/validation-deployment-gates?tabs=github-actions)
