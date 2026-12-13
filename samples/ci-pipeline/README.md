# Sample: CI pipeline

Copy what you need into your product repo. Nothing here is required for day-to-day desktop use of Code Analyst.

## Quick start

1. Write `architecture.rules.txt` (see [`rules/example-layer.rules.txt`](rules/example-layer.rules.txt)).
2. Drop [`workflows/codeanalyst-validate.example.yml`](workflows/codeanalyst-validate.example.yml) into your `.github/workflows/` and edit every line marked `# EDIT ME` in it (your solution path, rules path, default branch name).
3. On a **Linux, Windows, or macOS** runner with the **.NET 10 SDK**, the job restores, builds, downloads `CSharpCodeAnalyst.Cli.zip`, runs `-validate`, and uploads both `validation-result.txt` and the SARIF report.

Or call the composite action from this repository: reference it as
`ATrefzer/CSharpCodeAnalyst/samples/ci-pipeline/action@main` (pin a commit SHA instead of `main`
if you want reproducible runs), or copy the `action/` folder into your repository and use
`./<path-to>/action`. Three things it deliberately leaves to your own workflow, same as step 2 above:

- **Restore/build the solution first** - the action does not do this for you (see "Honesty
  bar" below for when a real `dotnet build`, not just `restore`, actually matters).
- **Upload the results afterward** - the action only writes files into `output-dir` on the
  runner's local disk; nothing is kept once the job ends unless you add your own
  `actions/upload-artifact` step, same as the `Upload results` step in the example workflow.
- **Upload the SARIF report** - the action writes it and reports its path as the `sarif-file`
  output, but uploading needs the `security-events: write` permission, which is the calling
  workflow's decision to grant.

```yaml
jobs:
  validate:
    runs-on: ubuntu-latest # Also works on windows-latest and macos-latest
    permissions:
      security-events: write # Required to upload the SARIF report
      contents: read
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: "10.0.x"

      - run: dotnet restore MyApp.sln            # EDIT ME - your solution's path
      - run: dotnet build MyApp.sln --no-restore # EDIT ME - add -p:EnableWindowsTargeting=true on Linux if your solution includes WPF/Windows projects

      - id: codeanalyst
        uses: ATrefzer/CSharpCodeAnalyst/samples/ci-pipeline/action@main
        with:
          solution: MyApp.sln           # EDIT ME - your solution's path
          rules: architecture.rules.txt # EDIT ME - your rules file's path
          output-dir: artifacts/codeanalyst

      - if: always()
        uses: actions/upload-artifact@v4
        with:
          name: codeanalyst-validation
          path: artifacts/codeanalyst/

      - if: always()
        uses: github/codeql-action/upload-sarif@v4
        with:
          sarif_file: ${{ steps.codeanalyst.outputs.sarif-file }}
          category: architecture-guardrails
```

## SARIF and what fails the build

`-validate` writes a [SARIF 2.1.0](../../Documentation/command-line-arguments.md#sarif-output)
report, one result per offending relationship or element, with repository-relative paths. Upload
it and every finding becomes a code scanning alert, anchored at the line it was found on. To
process the findings further, read the SARIF file rather than the text report in
`validation-result.txt`: the text is meant for people and its layout is not a stable format.

Both the example workflow and the action treat the exit codes by meaning:

| Exit code | Meaning | Effect |
|-----------|---------|--------|
| 0 | Rules clean | Run succeeds |
| 1 | Violations found | Run **succeeds**, findings appear as code scanning alerts plus a workflow warning |
| 2 | Validation failed (load/parse error) | Run fails - the analysis did not happen |

Violations do not fail the run because the alert list is the signal to read, and a red run would
also leave a permanent "tool is reporting errors" banner on the code scanning page where nothing
is wrong with the tool. To block a pull request on violations, use the **Code scanning results**
check in branch protection. If you would rather fail the job itself, set the action's
`continue-on-violation` input to `false`.

## Requirements

| Piece | Notes |
|-------|--------|
| Linux, Windows, or macOS runner | `CSharpCodeAnalyst.Cli` targets plain `net10.0` (`ubuntu-latest` is fastest/cheapest) |
| .NET 10 SDK on runner | Runs `dotnet CSharpCodeAnalyst.Cli.dll` and provides MSBuild for `MSBuildLocator` |
| `-p:EnableWindowsTargeting=true` | Only needed on Linux/macOS when restoring/building solutions that include `net10.0-windows` / WPF projects (`CSharpCodeAnalyst.Cli` sets it automatically for Roslyn) |
## Honesty bar

- Exit code 0 means **rules clean**, not "product wiring proven." The same holds for an empty
  SARIF result list.
- Markup-only paths (Avalonia AXAML, some WPF bindings) may contribute **zero** relationships.
- `dotnet restore` alone can be enough to load a plain solution, but a WPF/Avalonia project
  that references a custom control from another project's XAML needs that project actually
  **built** first - otherwise the affected files fail to load and the graph silently drops
  whatever they would have contributed, with no red flag unless you check the log. The
  example workflow builds by default for this reason; see the comment on its `Build` step
  for when it's safe to skip.
- Prefer dual-track audits: structure here, routes elsewhere.
