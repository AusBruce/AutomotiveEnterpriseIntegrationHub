# Automotive Enterprise Integration Hub

## Project Objective

Build a reusable enterprise integration platform inspired
by automotive OEM and third-party integration requirements.

Support standard APIs and partner-specific workflows.

## Technology Stack

- C# and .NET 10
- Azure Functions v4 Isolated Worker
- Azure Logic Apps Consumption
- Azure Blob Storage
- Azure API Management (future sprint)
- Azure Service Bus (future sprint)
- HttpClientFactory
- Dependency Injection
- Adapter Pattern
- xUnit and TDD
- Managed Identity
- Application Insights
- Bicep
- GitHub Actions

## Architecture

- AEIH.Core: domain models, interfaces, business logic.
- AEIH.Infrastructure: OEM adapters, HTTP clients,
  data transformation and storage.
- AEIH.Functions: standard API endpoints and DI.
- AEIH.Tests: unit and integration tests.
- infra/logicapps: workflow definitions.
- docs: architecture, requirements and runbooks.

Core must not depend on Azure SDKs or Infrastructure.

Preserve the existing AEIH_Functions.csproj filename.

## Integration Requirements

- Consume externally hosted mock REST APIs.
- Support multiple OEM-specific JSON schemas.
- Transform data into a canonical inventory model.
- Expose standard, versioned REST APIs.
- Archive original payloads in Azure Blob Storage.
- Use Logic Apps for scheduling and orchestration.
- Support partner-specific workflow customisation.
- Handle failures without losing integration records.

## Engineering Rules

- Follow SOLID and pragmatic design principles.
- Develop incrementally using Agile and TDD.
- Use typed DTOs and async/await.
- Propagate CancellationToken.
- Use decimal for monetary values.
- Validate all external data.
- Use dependency injection and HttpClientFactory.
- Avoid premature abstractions.
- Keep complex business logic in C#.
- Keep workflow orchestration in Logic Apps.

## Reliability and Security

- Handle HTTP 429, 500, timeouts and malformed JSON.
- Use bounded retries for appropriate transient failures.
- Avoid retry amplification across multiple layers.
- Use correlation IDs and structured logging.
- Never hardcode credentials or function keys.
- Never accept arbitrary upstream URLs from API callers.
- Use synthetic data only.
- Never commit local.settings.json or secrets.
- Do not provision Azure resources without approval.

## Development Workflow

1. Read the Jira ticket and acceptance criteria.
2. Inspect existing code before making changes.
3. Propose a focused implementation plan.
4. Write failing tests for new business logic.
5. Implement the minimum required functionality.
6. Run tests and refactor.
7. Explain technical decisions and review the diff.
8. Update relevant documentation.

Allow the developer to implement important business
logic manually when requested.

## Verification

Run after code changes:

dotnet build AEIH.sln
dotnet test AEIH.sln

Do not claim that tests or deployments succeeded
unless they were actually executed successfully.

Do not commit, push or deploy without approval.


