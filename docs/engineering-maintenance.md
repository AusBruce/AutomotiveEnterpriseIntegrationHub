# AEIH-010 engineering maintenance

[Issue #11](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/issues/11) · [Local setup](../README.md#work-locally) · [Project references and direct versions](architecture.md#repository-baseline)

## Comparison procedure

Use a clean checkout of each revision with the same toolchain and restored packages. Run from the repository root. Preserve the Git history needed by the [OpenAPI comparator](../tests/backend/contracts.py). Keep discovery logs, package reports and coverage XML in a private temporary directory outside the repository. Use a fresh directory per revision.

```sh
results="$(mktemp -d)"
dotnet build AEIH.sln
dotnet test AEIH.sln
```

Start a dedicated Blob emulator in another terminal with a fresh directory and a free port 10000. The [storage tests](testing-strategy.md#azurite-verification) use the standard development account. Do not reuse a shared emulator for this comparison.

```sh
storage="$(mktemp -d)"
azurite-blob --silent --location "$storage" --blobHost 127.0.0.1 --blobPort 10000
```

Once the emulator is listening, run the following in the original terminal. Stop only that emulator after the storage tests. Inspect and dispose of its temporary directory when finished.

```sh
dotnet test tests/AEIH.Azurite.Tests/AEIH.Azurite.Tests.csproj --logger 'console;verbosity=detailed'
for project in AEIH.Tests AEIH.MockErp.Tests AEIH.Azurite.Tests
do
  dotnet test "tests/$project" --no-build --list-tests > "$results/list-$project.log" || exit 1
done
git grep -n -E 'Class1|UnitTest1|Test1\(' -- src tests
```

Compare the sorted, indented test names in the discovery logs, including theory cases and duplicates. The search should find only the declarations on the baseline and exit 1 with no matches after cleanup.

## Coverage

The existing test SDK supplies Microsoft.CodeCoverage 17.14.1 to both solution suites. Use it for a single comparable application metric. Coverlet is referenced only by AEIH.Tests. Use the same Debug builds as the tests. The following reads the merged Cobertura attachment produced by this SDK on macOS.

```sh
dotnet test AEIH.sln --no-build --collect 'Code Coverage;Format=Cobertura' --results-directory "$results/cov"
python3 -B - "$results/cov" <<'PY'
from pathlib import Path
import subprocess, sys, xml.etree.ElementTree as ET

tracked = {Path(p).resolve() for p in subprocess.check_output(
    ["git", "ls-files", "src/*.cs"], text=True).splitlines()}
modules = ("AEIH.Core", "AEIH.Infrastructure", "AEIH_Functions", "AEIH.MockErp.Api")
lines = {name: {} for name in modules}
reports = list(Path(sys.argv[1]).rglob("*.cobertura.xml"))
assert len(reports) == 1, reports
for xml in reports:
    for package in ET.parse(xml).iter("package"):
        module = package.get("name")
        if module not in lines:
            continue
        for cls in package.findall("./classes/class"):
            path = Path(cls.get("filename")).resolve()
            if path not in tracked:
                continue
            for line in cls.findall("./lines/line"):
                key = (path, line.get("number"))
                lines[module][key] = lines[module].get(key, False) or int(line.get("hits")) > 0

def show(label, counts):
    assert counts, label
    print(label, sum(counts), "/", len(counts), f"{sum(counts)/len(counts):.2%}")

for module, rows in lines.items():
    show(module, rows.values())
show("Total", [covered for rows in lines.values() for covered in rows.values()])
PY
```

Count each tracked line once per assembly and file. A hit in any reported class covers that line. The denominator includes every distinct reported line, including tracked migrations. This avoids weighting shared lines by the number of methods or generated classes. The collector's package rates use different accounting. The independent storage and real-host runs contribute no hits to this solution-only measurement.

Exclude test assemblies, dependencies and untracked build output, specifically `GeneratedFunctionExecutor.g.cs` and `GeneratedFunctionMetadataProvider.g.cs`. The two empty classes and `IOemInventoryAdapter.cs` contributed no executable lines on the baseline. Coverage describes exercised paths under these tests. It gives no guarantee about untested branches or deployed services.

## Dependency review

Run these commands after the solution and standalone builds. The first command gives the complete per-project direct and transitive version inventory. The remaining queries use NuGet feed metadata and may change over time.

```sh
for scope in AEIH.sln tests/AEIH.Azurite.Tests
do
  dotnet list "$scope" package --include-transitive --no-restore --format json
  for check in vulnerable deprecated outdated
  do
    dotnet list "$scope" package --include-transitive --no-restore --format json "--$check"
  done
done
```

The seven tracked projects resolved 20 distinct direct and 147 distinct transitive package/version pairs. Thirteen pairs occur in both roles across projects. All direct versions matched their requests. The [architecture inventory](architecture.md#repository-baseline) records each direct version.

| Project | Direct | Transitive | Purpose and selected resolved dependencies |
| --- | ---: | ---: | --- |
| Core | 0 | 0 | Business rules and ports |
| Infrastructure | 4 | 41 | Blob access and identity via Azure.Core 1.60.0, Azure.Storage.Common 12.29.1 and Microsoft.Identity.Client 4.84.2. HTTP resilience uses Polly.Core 8.7.0. |
| Functions | 8 | 63 | Isolated worker and ASP.NET Core HTTP integration with Worker.Core 2.52.0 and Grpc.Net.Client 2.65.0. JWT validation uses Microsoft.IdentityModel.Tokens 8.19.2. Optional telemetry uses OpenTelemetry 1.15.3. |
| Mock ERP | 2 | 29 | EF Core SQLite and design-time migrations. Microsoft.Data.Sqlite.Core 10.0.16 and SQLitePCLRaw.bundle_e_sqlite3 2.1.14 supply the provider and native library. |
| Application tests | 5 | 100 | Test discovery, execution, coverage and mock boundaries. Moq uses Castle.Core 5.2.1. |
| ERP tests | 4 | 83 | ASP.NET Core test hosting via Microsoft.AspNetCore.TestHost 10.0.16 with real SQLite files. |
| Azurite tests | 3 | 55 | Standalone xUnit runner using the Infrastructure project and its Blob client. |

The three test suites resolve Microsoft.TestPlatform.TestHost and Microsoft.CodeCoverage 17.14.1. Keep the explicit Functions Microsoft.Bcl.Cryptography 10.0.16 override documented in the [project](../src/AEIH.Functions/AEIH_Functions.csproj). Some versions vary by project, including Microsoft.IdentityModel.Abstractions 8.14.0 and 8.19.2, and Newtonsoft.Json 13.0.3 and 13.0.4. There is no tracked packages.lock.json. The comparison covers the seven projects and excludes generated worker extension projects and external host installations.

- The NuGet vulnerability query returned no matches for either scope on the verification date. This is limited to the configured feed's advisory data.
- NuGet marked xunit, xunit.assert, xunit.core, xunit.extensibility.core and xunit.extensibility.execution 2.9.3 as legacy. An xUnit v3 migration would require separate approval and a discovery and runner compatibility check.
- The outdated query flagged 11 direct and 102 transitive package/version pairs, with overlap. Direct candidates included the Azure Monitor exporter, OpenTelemetry hosting, Functions worker SDK, JWT bearer, cryptography override, both EF packages, MVC testing, test SDK, Coverlet and Visual Studio runner. Several candidates cross major versions. No upgrades or removals were made.

## Real-host regression

Follow [the native prerequisites](backend-acceptance.md#reproduce). The [runner](../tests/backend/acceptance.py) copies tracked inputs, so stage intentional file deletions before testing a working tree. It starts Core Tools, local signed-token authentication, a synthetic HTTPS OEM fixture, Kestrel, isolated SQLite and a private Azurite instance. Run once for baseline comparison and twice after cleanup. Keep Python assertions enabled.

```sh
python3 -B tests/backend/test_contracts.py
python3 -B tests/backend/acceptance.py
```

The existing `initial` case checks authenticated health, sync and replay. The `security` case also checks the exact error code and absence of a sync ID on pre-admission failures. The [HTTP helper](../tests/backend/hosts.py) checks response correlation, Bearer challenge and retry hints. The runner checks log redaction and removes its owned processes and temporary tree before reporting success.

## Verification results

On 2026-12-19 the starting revision was [d3a4451](https://github.com/AusBruce/AutomotiveEnterpriseIntegrationHub/commit/d3a44517e46216008f3c8981dbf0af0b09a6b3e5), the merge of #29. Both measurements used macOS 26.0 arm64, .NET SDK 10.0.405, .NET 10.0.16, Core Tools 4.17.0, Azurite 3.38.0, Python 3.13.6, SQLite probe 3.50.4 and OpenSSL 3.5.2.

| Gate | Baseline | After cleanup |
| --- | ---: | ---: |
| Solution build | 0 warnings, 0 errors | 0 warnings, 0 errors |
| AEIH.Tests | 336 | 335 |
| AEIH.MockErp.Tests | 95 | 95 |
| Separate Azurite suite | 55 | 55 |
| Total .NET tests passed | 486 | 485 |
| Failed / skipped | 0 / 0 | 0 / 0 |
| Solution rerun under coverage | 431 | 430 |
| Contract tests | 3 | 3 |
| Isolated HTTP suites passed | 1 | 2 consecutive |

| Tracked application lines | Baseline | After cleanup |
| --- | ---: | ---: |
| AEIH.Core | 533 / 593 (89.88%) | 533 / 593 (89.88%) |
| AEIH.Infrastructure | 892 / 1,881 (47.42%) | 892 / 1,881 (47.42%) |
| AEIH_Functions | 288 / 659 (43.70%) | 288 / 659 (43.70%) |
| AEIH.MockErp.Api | 1,175 / 1,225 (95.92%) | 1,175 / 1,225 (95.92%) |
| Total | 2,888 / 4,358 (66.27%) | 2,888 / 4,358 (66.27%) |

| AC / TC | Evidence |
| --- | --- |
| 01 | Baseline search found empty public `Class1` declarations in Core and Infrastructure and one empty xUnit fact. No other tracked references or runtime type scans were found. Both host entry points use explicit registration. The first disposable emulator launch timed out before tests began. Waiting for the port to listen resolved startup and all 55 cases ran. |
| 02 | Comparing full test names and their occurrence counts showed only `AEIH.Tests.UnitTest1.Test1` was removed. Its body had no setup, action or assertion. The scaffold search now returns no matches under src or tests. |
| 03 | Initial checks found stale delivery, package and test descriptions. Checked local links and headings, project references, shell syntax, Functions startup profile, example keys, ERP binding, sample batch hash and all eleven emitted Functions route/method pairs against OpenAPI. The isolated hosts exercised the APIs. No external Mocki requests or personal settings were used. |
| 04 | Both resolved JSON inventories were byte-identical before and after. No project, solution, package or migration changes. See [NuGet findings](#dependency-review). |
| 05 | In an in-memory probe, the old smoke checks missed six variants with an incorrect code or an unexpected sync ID. The strengthened assertions rejected all six and accepted three valid controls. Both final runs confirmed 401 `unauthorized`, 403 `forbidden` and 400 `invalid_request` without a sync ID, OEM fetch or write. |
| 06 | Every measured line retained its hit or miss status. The three OpenAPI documents were unchanged. Contract checks detected all eight deliberate baseline mutations. A final rerun confirmed the clean build, 430 solution tests, 55 Azurite tests and three contract tests. |

All three isolated runs returned 200 for health and authorised sync on both partners, replayed original results and returned 409 with Retry-After 5 for an active key. SQLite integrity and foreign keys passed, nine process logs per run passed redaction checks, and each run confirmed cleanup. Initial OEM-A sync IDs were `3a2b959a-e977-40fd-8164-6a3c71083e54` before cleanup, then `e2a506ab-570f-42b0-9d4f-4ccfe2b30650` and `739e53c4-142b-4419-ad89-9b4c13d79222`.

## Scope and rollback

The checks use synthetic local identities and data. They exclude live OEMs, external identity services, cloud deployment and browser tests. The two removed public types had no repository consumers. An external assembly referring to a placeholder by name would need that type restored. To roll back, revert this maintenance commit and repeat the comparison. Expect the empty fact to reappear. No storage, schema, credentials or endpoint changes need reversal.
