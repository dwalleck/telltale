# Does Verify.TUnit simplify approved report output enough to justify a joint TUnit upgrade?

Type: prototype
Blocked by: 12, 23

## Question

Compare independent whole-document C# literals, checked-in Markdown fixtures with TUnit assertions and Verify.TUnit for a synthetic report and summary under [the test tooling decision](23-test-tools.md#answer). Show the review workflow for one intentional wording change and one erroneous metric change. What code and review effort disappear? What must remain independent of the renderer?

Check versioned primary package metadata, including the previously reported Verify.TUnit 33.9.0 and 33.3.4 requirements, against TUnit 1.83.8. A lower declared minimum does not prove compatibility. Evaluate a supported joint upgrade where useful. Cover both test projects, Microsoft Testing Platform discovery, existing assertions and execution, and the test-project reference from `eng/SeedStore`. Account for transitive and build-time effects, and how to revert.

Model a fixed synthetic clock, alternate cultures, UTF-8 without BOM, LF and final newline parity for both files. Include a changed byte, missing newline, accidental approval, parallel runs and CI failure. No automatic approval, broad scrubbing or operational inputs. Keep received files and differences private and synthetic. Require a demonstrated failure and human-reviewed diff before changing expectations. Preserve independent metric assertions and privacy scans.

Use versioned sources and a synthetic model only during planning. Identify the actual executable trial and [D177](12-dependency-policy.md#answer) evidence required before adoption. No package installation or upgrade here.
