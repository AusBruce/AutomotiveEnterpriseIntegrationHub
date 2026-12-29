# Git workflow and release gates

Feature branch → Implementation → Automated tests → Commit → Pre-push local CI → Push → Pull request → Separate code review → Human acceptance → Manual merge

## Assignment and branch

The repository owner gives standing authorisation to submit assigned tickets through the steps below. No additional permission is needed for the scoped commits, ticket branch push or PR submission. Respect any narrower instructions for the assignment. Never start another ticket without authorisation.

1. Read the ticket, acceptance criteria, [Ready checklist](definition-of-ready.md) and relevant contracts. Inspect status, staged and unstaged changes, recent history, existing branches, PRs, implementation and tests. Preserve unrelated work.
2. Resume the dedicated branch if it exists. Otherwise branch from current `origin/main`. Use `feature/<ticket>-<summary>`, `fix/` for defects or `docs/` for documentation. Never push directly to `main`, force-push or rewrite published history.
3. Move to **In Progress**. Implement incrementally using failing tests first for new behaviour, then make them pass and refactor. Update relevant documentation and evidence.

## Review and verification

Run applicable checks against the complete proposed revision. Record commands, environment, actual outcomes, warnings, failures and skips. Explain inapplicable checks.

- For code, run `dotnet build AEIH.sln` and `dotnet test AEIH.sln`. Run [Azurite](testing-strategy.md#azurite-verification) separately for storage and end-to-end work. Check SQLite DDL, migrations, restart and replay for persistence changes. Compare OpenAPI and exercise changed routes. Run frontend build, component and affected browser tests when applicable.
- Check documentation links, examples, identifiers and contract references. For documentation-only work, verify instructions against each other and the intended workflow. Run applicable security checks and review authorisation, sensitive data, logs and dependency changes.
- Stage only ticket files. Inspect untracked paths, `git diff --cached` and `git diff --cached origin/main` to review the complete submission including prior ticket commits. Check whitespace with `git diff --cached --check origin/main`. Never commit secrets, local settings, build artifacts or database files. Verify acceptance evidence and rollback steps. This is the author's self-review.

The owner transferred **only hosted execution and evidence for AEIH-007A, AEIH-007B and AEIH-007C** to [AEIH-007E #42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42). For [#36](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/36), verify local CI, hook acceptance and unchanged workflow configuration. For [#37](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/37), require all five [local integration gates](testing-strategy.md#integration-and-end-to-end-automation) and preserve the hosted configuration. For [#38](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/38), require the [private release rehearsal](deployment.md#local-release-rehearsal) separately from pre-push CI. Record actual hosted status even when startup is blocked. This changes no other ticket's gates or branch protections.

If a required check fails or cannot run, report the blocker, evidence and next action. Keep the ticket out of In Review and do not publish it as ready. For a failed check on an existing submission, flag the blocker on that PR and return the ticket to In Progress. Resolve the failure and rerun the applicable checks before resubmission.

## Automatic submission

When the checks and author self-review pass, the developer or coding agent automatically performs these steps.

1. Create scoped Conventional Commits such as `feat(AEIH-009C): apply supplier inventory batches`. Use feat, fix, test, refactor, docs or chore. Explain migration and compatibility impacts, flag breaking changes and follow [API policy](api-versioning.md).
2. Verify the branch and final diff against `origin/main`. [Install or verify the hook](operations/runbook.md#install-and-check-the-hook) and push only the dedicated branch to `origin`. Allow pre-push CI to finish. Never use `--no-verify` or disable validation. On failure inspect the reported commit, correct the cause, commit any fixes and retry normally. If a push is rejected, inspect the remote and report unresolved divergence. Never overwrite remote work.
3. Look up the ticket's existing PR by head branch and ticket ID. Update it or create one PR targeting `main` using the [template](../.github/pull_request_template.md). Include the ticket ID and link, acceptance criteria, actual results, technical decisions, limitations and rollback. Use a non-closing reference such as `Refs #42` so completion remains explicit. If submission is interrupted, inspect remote state before retrying to avoid duplicates.
4. Confirm the PR contains the pushed revision and wait for any required remote checks to pass. Record the PR link and revision on the ticket, move it to **In Review**, and stop for separate review and human acceptance. Keep the issue open. If a submission or status update fails, report the exact remaining step.

## Review, corrections and merge

A separate reviewer examines the submitted revision and records findings. A distinct AI-assisted review is permitted for this solo project. A second GitHub user's approval is optional. The author's self-review never counts as separate review.

For requested changes, return to In Progress, fix the findings on the same branch, repeat the checks and self-review, and push new scoped commits. Update evidence and responses on the same PR. Return to In Review and stop. Recheck the revised work before acceptance.

The human owner records acceptance of the reviewed revision and has exclusive merge authority. Automation must never approve or merge a PR or enable auto-merge. Only after separate review, resolution of blocking findings, human acceptance and confirmation of the owner's merge into `main` may the ticket reach [Done](definition-of-done.md).

## Releases

Recheck `main` after merge. Follow the [release policy](api-versioning.md#release-management) after AEIH-012 acceptance. Verify history, changelog, migration and rollback evidence before proposing v1.0.0. Tags and release publication require separate approval. Cloud deployment is paused. Azure provisioning and deployment each require separate approval.
