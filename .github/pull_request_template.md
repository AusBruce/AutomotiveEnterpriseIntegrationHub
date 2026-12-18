## Ticket and outcome

Ticket ID and link (use a non-closing reference such as `Refs #<issue-number>`)

Describe the user outcome, scope, exclusions and dependencies.

## Acceptance criteria and verification

| Acceptance criterion | Command or demonstration | Actual result |
| --- | --- | --- |
| Given … when … then … | | |

Include environment, RED/GREEN/refactor evidence where applicable, build warnings, test totals, failures and skips. Explain inapplicable checks. Report any failed or unavailable required verification as a blocker before requesting review.

## Technical decisions and limitations

Explain key decisions, trade-offs, compatibility, security, data integrity and operational impact. Link changed contracts and instructions. Identify limitations and remaining risks.

## Rollback

Describe how to reverse the change safely and verify recovery, including migration or data impacts.

## Author self-review

- [ ] Reviewed the complete ticket diff against main and checked the acceptance evidence.
- [ ] Excluded unrelated changes, secrets, local settings, build artifacts and database files.
- [ ] Passed all applicable build, test, security and documentation checks.

## Review handoff

Link this PR and revision on the open ticket, move it to **In Review** and stop. Address findings with new commits on this branch and refresh the evidence here.

Record separate review (AI-assisted review is permitted) and human acceptance on the final revision. Author self-review cannot replace separate review. Only the repository owner merges. Never automate approval or merge or enable auto-merge. Keep the ticket open until review, acceptance and merge are confirmed. Azure provisioning and deployment require separate approval.
