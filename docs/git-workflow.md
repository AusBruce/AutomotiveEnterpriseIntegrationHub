# Git workflow and release gates

Start each implementation ticket from reviewed main on `feature/AEIH-009B-mock-erp-foundation` or the equivalent ticket branch. Use `fix/` for defects and `docs/` for standalone documentation. Inspect status first. Preserve unrelated edits and separate ticket changes into reviewable diffs. Avoid force pushes and history rewrites.

Use Conventional Commits, e.g. `feat(AEIH-009B): establish mock ERP persistence`. Choose feat, fix, test, refactor, docs or chore. Explain migration and compatibility impacts in the body. Mark breaking changes explicitly and follow [API policy](api-versioning.md). Never commit, push, merge or deploy without explicit approval covering that action. Request approval before opening an external PR or publishing a tag.

## Review and verification

Use the [pull request template](../.github/pull_request_template.md). The author checks scope, whitespace, secrets, generated artifacts and acceptance evidence. Require at least one independent reviewer and Technical Lead approval before merge. The Technical Lead may serve as reviewer. Recheck changed code after feedback and resolve blocking comments. No self-approval.

- Run `git diff --check`, `dotnet build AEIH.sln` and `dotnet test AEIH.sln` for code changes. Report warnings, failures and skips. Run [Azurite](testing-strategy.md#azurite-verification) separately for storage and end-to-end gates.
- Verify SQLite DDL, replay, migrations and restart for affected persistence work. Compare OpenAPI and exercise changed routes. Run frontend build, component and affected browser tests when present. For documentation only, verify links, examples, identifiers and contract references.
- Attach reproducible results. Unavailable required evidence is a blocker until resolved or explicitly waived by the Technical Lead. These are manual gates until automation exists.

Merge only the approved revision into main after checks pass and merge authority is explicit. Prefer a focused squash commit per ticket. Recheck main after merge. Apply [semantic release and retirement policy](api-versioning.md#release-management) after AEIH-012 acceptance. Verify release history, changelog, migration and rollback evidence before proposing v1.0.0. Cloud deployment stays paused.
