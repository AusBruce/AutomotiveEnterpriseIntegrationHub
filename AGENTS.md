# Automotive Enterprise Integration Hub

AEIH integrates OEM inventory through reusable .NET 10 APIs and partner workflows. Follow the active ticket and approved design. Inspect existing code and tests first, propose a focused plan, work incrementally and leave requested manual tasks to the developer.

- Keep AEIH.Core independent of Azure SDKs and Infrastructure. Infrastructure owns OEM clients, mappings and storage. Preserve AEIH_Functions.csproj and the isolated worker's HTTP boundary. The mock ERP owns SQLite. Keep business rules in C# and workflow orchestration in Logic Apps when approved.
- Preserve [ingestion contracts](docs/api-contracts.md), [ERP decisions](docs/decisions/002-erp-delivery-architecture.md) and [API compatibility](docs/api-versioning.md). Retain original payloads, correlation and recovery evidence. Never accept caller-defined upstream URLs.
- Follow [engineering standards](docs/engineering-standards.md), [Agile workflow](docs/agile-development.md), [Ready](docs/definition-of-ready.md), [Done](docs/definition-of-done.md) and [Git workflow](docs/git-workflow.md). Use [Sprint 2 tickets](docs/sprint-2-backlog.md) and [test instructions](docs/testing-strategy.md).
- Write failing tests for new behaviour first. After code changes run `dotnet build AEIH.sln`, `dotnet test AEIH.sln` and relevant separate integrations. Review the diff, update documents and report actual results, limitations and remaining risks. Never claim unexecuted verification.
- Use synthetic data only. Keep credentials, local.settings.json, database files and secrets out of Git and logs. No Azure provisioning without explicit approval. Cloud deployment is paused. Never commit, push, merge or deploy without approval.
