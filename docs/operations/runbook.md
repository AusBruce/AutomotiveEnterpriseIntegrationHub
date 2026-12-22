# Operations runbook

## Fast CI

[AEIH-007A](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/36) runs on a developer machine or a hosted Ubuntu runner. Start with a full Git clone, .NET 10 SDK, Python 3.11+, Node 24.24.0 and npm 11.21.3. Allow access to NuGet and npm for restores. If using nvm, select the version from [frontend/.nvmrc](../../frontend/.nvmrc) in the same shell. Check both versions against [package.json](../../frontend/package.json). Use a clean checkout with synthetic fixtures and no local credentials.

### Install and check the hook

On macOS or Linux use Git 2.39+ and a trusted checkout. From the repository root, run the [installer](../../scripts/install_hooks.py) after each fresh clone. Repeat safely to verify installation.

```sh
python3 -B scripts/install_hooks.py
git config --show-origin --get-all core.hooksPath
git rev-parse --git-path hooks/pre-push
test -x .githooks/pre-push
```

Expect one repository-local value `.githooks` and the executable [pre-push hook](../../.githooks/pre-push). The relative path resolves in the pushing worktree. Local config is shared by linked worktrees, so verify the hook exists on the active branch before pushing. Git does not install hooks on clone. The installer stops on conflicting paths or existing active hooks. Inspect the reported configuration and coordinate any migration with the hook owner. Never overwrite a developer's hooks.

A normal push checks each distinct outgoing commit tip once, including annotated tags that resolve to commits. It skips deletions and rejects non-commit objects. The hook uses a disposable local clone with shared Git objects and a detached checkout for each tip. The working tree, index and ignored settings stay outside validation. A failure blocks the entire push. Only push trusted commits because CI executes their scripts. Budget temporary disk space for one build and allow time for dependency restores.

### Diagnose a blocked push

Check the printed commit, failing command, exit code and elapsed time. Inspect the revision with `git show <commit>`. Activate the pinned tools in the shell or Git client that launches the push. If needed, use `nvm use` in `frontend/` before returning to the root. Check available disk space and registry access. Do not push from a CI step. Commit repairs and retry the original push normally. Never use `--no-verify` or disable hooks to avoid failures.

For permanent removal during decommissioning, confirm the one local value above, then use `git config --local --unset core.hooksPath '^\.githooks$'`. Recheck the effective path. This restores Git's prior hook lookup and leaves hook files intact.

### Run the checks directly

From the repository root run the [shared entry point](../../scripts/fast_ci.py).

```sh
python3 -B scripts/fast_ci.py
```

The [workflow](../../.github/workflows/fast-ci.yml) runs on push and pull_request. For a PR, check the head revision in GitHub and the tested merge commit in the checkout log. It uses a fresh hosted runner, pinned actions, read-only contents permission, no persisted checkout credentials and no shared package cache. Keep fork code on the unprivileged pull_request event. Never supply secrets, Azure access, live suppliers or self-hosted runners. Provider and browser checks run separately.

Find the first failing command in the log. Reproduce it in the indicated directory, correct the cause, then rerun the full entry point. Check that both solution suites and Vitest reported tests. The job log includes timings, test totals and the collector's line coverage. Temporary coverage files are removed after the run. The [maintenance metric](../engineering-maintenance.md#coverage) uses a separate source filter.

| Where | Commands and diagnosis |
| --- | --- |
| Root | `python3 -B tests/ci/test_fast_ci.py` checks orchestration and exit handling. Run `python3 -B tests/ci/test_pre_push.py` to isolate hook and installer failures. Correct local Node or npm mismatches before restoring. |
| Root | `python3 -B tests/backend/test_contracts.py` compares ingestion and mock ERP to Git revision `da9c7834aa3e8bcc16a5c4445acef459f9cc1d6f` and checks the Operations pin. Keep checkout depth 0 for full history. For a shallow clone run `git fetch --unshallow origin`. Investigate drift under the [compatibility policy](../api-versioning.md). Never regenerate the pins to pass CI. |
| Root | `dotnet build AEIH.sln` restores and compiles. `dotnet test AEIH.sln` runs the application and mock ERP suites. The entry point uses a single MSBuild node (`-m:1`), builds with `--disable-build-servers` to avoid worker reuse, then tests with `--no-build` and the SDK Cobertura collector. Inspect restore errors or the first failing assertion. |
| frontend | `npm ci --ignore-scripts` replaces node_modules from the committed lockfile. Resolve manifest mismatches through review. Run `npm run typecheck`, `npm test` and `npm run build` for TypeScript, Vitest and Vite. Check `git diff --exit-code -- package-lock.json` afterwards. |

For 007A, 007B and 007C only, hosted execution and evidence moved to [AEIH-007E #42](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/42) after an external account billing restriction prevented startup. A triggered job with zero steps supplies no test evidence. Record the annotation and run link. Keep the workflow enabled and report local results separately.

When hosted access is available, compare the two event runs for that revision and check the logs for sensitive output before sharing evidence. To roll back, remove the local configuration as above, revert the CI change through review and run the underlying commands manually. No data migration or application rollback is required.

## Integration failures

Run `python3 -B scripts/integration_ci.py` from the repository root after checking [native prerequisites](../testing-strategy.md#integration-and-end-to-end-automation). Do not run it alongside standalone suites. The runner locks its script during execution and rejects occupied fixed ports. Stop only your own services or use a free machine. Never kill a process by port.

The emulator gets 30 seconds to announce readiness and accept a connection. Storage tests and solution build each have 360 seconds. Each backend pass has 600 seconds. Frontend install, build and Playwright have 240, 180 and 240 seconds respectively. Each live journey has 420 seconds. Child output and reports stay in a private temporary directory. Only share stage names, counts, safe diagnostics and timings. Reproduce the failing command locally using the [backend](../backend-acceptance.md#reproduce) or [frontend](../../frontend/README.md) instructions. Never publish raw logs or credentials.

Use Ctrl+C or SIGTERM and allow owned groups to shut down. Exit 0 requires all evidence and successful cleanup. Failures return 1, handled interrupts 130 and termination 143. Confirm fixed ports are free and the run's temporary directory is gone before retrying. A machine crash or SIGKILL can require manual inspection of owned processes and temporary paths. Standard ignored dependency and build outputs remain for development.

## Release rollback

Use the [package and verification commands](../deployment.md#package-inspect-and-deploy-separately) first. Run the following commands individually from the root, recording the exit status after each.

```sh
python3 -B scripts/release_ci.py deploy --fault candidate
python3 -B scripts/release_ci.py deploy --fault rollback
python3 -B tests/rehearsal/interrupt.py "$HOME/.local/share/aeih-rehearsals"
python3 -B scripts/release_ci.py deploy
```

Each deployment verifies checksums, rejects a corrupted private copy before startup, then runs a known-good baseline before the candidate. The injected missing frontend asset forces a 404 after the API checks. On failure the runner discards the candidate sandbox, reselects the pinned baseline, checks both DLL revision IDs and repeats the same smoke tests with isolated data.

- Exit 2 preserves candidate failure after successful recovery. Exit 3 reports failure of both candidate and rollback. Stop promotion, inspect the recorded SHAs and verify a known-good store before retrying. Exit 1 indicates a prerequisite, integrity or initial baseline failure.
- The full rehearsal treats the two injected cases as negative tests. It records their individual nonzero outcomes in `run-*.json` and requires a separate clean deployment to pass. The interruption test expects SIGTERM exit 143 and a surviving unrelated sentinel. The final independent deploy must exit 0.
- Ctrl+C (130) or SIGTERM initiates cleanup. Allow time for owned groups to stop. Each smoke has a 180-second deadline. Temporary services, settings, reports with raw output, databases and certificates are removed automatically. After an uncatchable kill inspect ownership before removing only the affected temporary paths. Never kill a process by port.
- Retain the private manifest, proof, test adapter and sanitised run reports. Do not upload bundles or credentials. To undo the automation, revert its scoped change through review. No application migration or persistent environment needs rollback.

## Deployed platform

Use this procedure once the platform is deployed. Integration operations owns triage. Escalate upstream and schema issues to the OEM owner, deployment or identity issues to the Azure platform owner, and repeated processing failures to the AEIH application owner.

## Triage

1. Capture the environment, partner, UTC interval, workflow run ID, sync ID, correlation ID, deployment version and error code. Retrieve the original idempotency key from restricted run evidence when needed. Keep keys and raw payloads out of the incident ticket.
2. Check Logic Apps run history and per-partner outcomes. Use Application Insights request, dependency and exception telemetry with the correlation ID. Check the run manifest and referenced blobs with approved read access.
3. Determine whether the run is terminal, still active or recoverable. Check last successful sync before declaring stale inventory. For partial outcomes, identify successful partners and the rejected-row count before taking action.
4. If recurrence is amplifying failures, pause only the affected partner where possible. Apply the relevant recovery procedure, verify the next successful run and record evidence before resuming the schedule.

| Signal | Action |
| --- | --- |
| Duplicate, active run or lost response | Confirm ownership and lease state. If the caller lacks a confirmed response, retry the same key after the active attempt settles. |
| OEM 429 | Inspect Retry-After and observed attempt volume. Pause or reduce cadence if needed and agree on limits with the OEM. |
| OEM 500 or timeout | Check dependency latency and OEM availability. Wait for recovery before requesting a fresh snapshot after a terminal error. |
| Malformed JSON or schema drift | Inspect the restricted raw archive and checksum. Compare envelope identity, collection, field types and adapter revision against the [verified contract and fixtures](../api-contracts.md#verified-oem-http-contracts). Verify breaking changes with the OEM. Update fixtures and release a compatible adapter before an approved replay. |
| Missing fields or negative inventory | Review safe rejection codes and source row positions. Preserve valid outputs and request a corrected feed or approve a mapping change. |
| Storage, RBAC or network fault | Check Azure status, resource access and runtime identity permissions. Reconcile the manifest, raw archive and canonical object. Resume the original key after recovery. Escalate if the original bytes were never stored. |
| Partial workflow or failed aggregation | Identify failed partners from manifest and workflow history. Recover individual partner runs and reconstruct the summary. Preserve successful artifacts. |
| Authentication failure | Verify token issuer and audience, principal assignments and managed identity state. Do not work around authorisation with a shared key. |

## Replay and verification

Use the original key for uncertain or nonterminal attempts. A terminal key returns its recorded outcome. Use an approved new key for a fresh snapshot after a confirmed terminal failure. Reprocessing archived bytes after an adapter fix requires a separately approved operator procedure that links a new run to the original archive. The public sync route accepts no archive URL or replay selector. Preserve prior manifests and audit records in all cases.

Verify final status and counts, matching archive and canonical artifacts where applicable, a clean next schedule, and no unexpected repeat writes. Use the latest successful AEIH observation time to assess sync cadence. The mock feeds do not expose a source update time, so production source freshness requires a separate signal. Initial alert proposals are two missed scheduled successes per enabled partner, any schema incompatibility or storage write failure, and any partially successful workflow. Calibrate with the development runs and document the approved thresholds, retention, contacts and escalation targets before enabling schedules.
