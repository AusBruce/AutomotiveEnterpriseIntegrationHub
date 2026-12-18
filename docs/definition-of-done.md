# Definition of Done

## Submission to In Review

- [ ] Demonstrate each acceptance criterion within scope. Resolve blocking defects and explain inapplicable checks.
- [ ] Record RED, GREEN and refactor evidence for behaviour changes. Pass all applicable [verification gates](git-workflow.md#review-and-verification). Include commands, environment, actual totals, warnings and skips. Report failed or missing required checks as blockers.
- [ ] Complete author self-review of the full diff, including security, contracts, isolation, recovery, migration and rollback impacts where applicable. Exclude secrets, local settings, build artifacts and database files.
- [ ] Update documentation, run instructions, limitations and evidence. Follow [automatic submission](git-workflow.md#automatic-submission), link the single PR and revision, move the open ticket to **In Review** and stop.

## Completion after review

- [ ] A separate review of the submitted revision is recorded. An independent AI-assisted review is permitted. Author self-review cannot fulfil this gate.
- [ ] Resolve blocking findings on the existing branch and PR. Rerun applicable checks and verify the revised submission.
- [ ] Record human acceptance of the final reviewed revision.
- [ ] Confirm the repository owner merged the accepted changes into `main`. Link the merged PR before marking the ticket **Done**.

Only the owner merges. Automation must never approve, merge or enable auto-merge. Record release status separately. Azure provisioning and deployment require separate approval.
