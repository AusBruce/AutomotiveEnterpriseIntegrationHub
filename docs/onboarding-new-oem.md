# Onboarding a new OEM

1. **Agree on the feed.** Assign a unique lowercase partner code, technical owner and support contact. Agree on authentication, rate limits, timeout, schema version, inventory semantics, volume, freshness and UTC schedule. Confirm that the full-snapshot v1 contract fits or raise a separate contract change.
2. **Collect synthetic fixtures.** Obtain a successful and empty feed plus representative bad data, malformed JSON, newer-version samples and examples for 429, 500 and timeout. Record field and unit mappings, required fields, location policy, filters and expected canonical output.
3. **Add a typed adapter.** Register it by code and configure the HTTPS endpoint per environment. Review allowlisted origins and redirect behavior. Use the shared client, retry policy, archive path and canonical rules. Keep partner credentials in an approved secret store if required by the provider.
4. **Add orchestration configuration.** Define the partner schedule, enablement, concurrency and alert routing. Use the standard sync API with the existing workflow pattern. Review managed identity permissions and log redaction.
5. **Validate before enabling.** Demonstrate single and concurrent sync calls, matching raw and canonical records, correct filtering, error isolation, and the replay procedure. Run both manual and scheduled checks in an approved development environment and record the results.
6. **Hand over to operations.** Record the owner, approved schema and rules revision, normal volume, expected cadence, alert thresholds, escalation contact, and rollback or disable instructions. Enable the schedule after an owner reviews the evidence.

Use the [partner mapping examples](workflows/partner-customisation.md), [testing strategy](testing-strategy.md) and [runbook](operations/runbook.md).
