# Command-line arguments

Validation of a C# solution against an architectural rules file is performed by **`CSharpCodeAnalyst.Cli`**, a dedicated cross-platform console runner (Windows, Linux, macOS).

It ships in two ways:
- **Included in `CSharpCodeAnalyst-win-x64.zip` (Windows):** `CSharpCodeAnalyst.Cli.exe` sits directly next to `CSharpCodeAnalyst.exe` and shares its Roslyn and `CodeGraph` assemblies (no duplicated DLLs).
- **Standalone `CSharpCodeAnalyst.Cli.zip` (Windows, Linux, macOS):** a compact, UI-free package without WPF or WebView2. Because Roslyn's `MSBuildWorkspace` requires an installed .NET SDK on the machine anyway, the standalone package is framework-dependent and runs identically on every OS via `dotnet CSharpCodeAnalyst.Cli.dll ...`.

| Argument                  | Required | Description                                                                                             |
| ------------------------- | :------- | ------------------------------------------------------------------------------------------------------- |
| -sln:<file>               | yes      | Path to the C# solution (`.sln` / `.slnx`) or project (`.csproj`) to validate.                          |
| -rules:<file>             | yes      | Path to the text file containing the rules to check.                                                    |
| -sarif:<file>             | no       | Also write the validation result as SARIF 2.1.0 to this file. See below.                                |
| -source-root:<dir>        | no       | The directory the code was checked out into. Only affects `-sarif`. Defaults to the solution directory. |
| -quiet                    | no       | Suppress progress/info messages on `stderr` (report still goes to `stdout`, errors to `stderr`).        |
| -exclude-projects:<regex> | no       | Semicolon-separated regexes of project names to exclude (overrides `appsettings.json` if present).      |
| -include-external[:bool]  | no       | Include external framework/NuGet types in the graph (overrides `appsettings.json` if present).          |
| -configuration:<name>     | no       | Build configuration to evaluate the projects in, e.g. `Release`. Must have been built before (overrides `appsettings.json` if present, default `Debug`). |
| -validate                 | no       | Optional (validation is the default command when omitted).                                              |
| -help                     | no       | Show the usage.                                                                                         |

`-sarif` creates the directory of the given path if it does not exist, so a CI script can point it straight into a fresh artifacts folder without a preceding `mkdir`.

## Streams (`stdout` vs. `stderr`)

`CSharpCodeAnalyst.Cli` separates data from diagnostics:
- **`stdout`** receives **only** the readable validation report. Redirect with `> result.txt` to save a clean report file, or pipe through `tee` / `Tee-Object` to both see it in CI logs and save it.
- **`stderr`** receives progress, parser diagnostics, warnings, and errors (suppress info/progress lines with `-quiet`, or redirect with `2> run.log`).

## Examples

Windows (using `CSharpCodeAnalyst.Cli.exe` from the desktop release):

```powershell
CSharpCodeAnalyst.Cli.exe -sln:d:\Repositories\MyApp\MyApp.sln -rules:d:\rules.txt > d:\analysis-result.txt
```

Linux / macOS / Windows (using the standalone `CSharpCodeAnalyst.Cli.zip`):

```bash
dotnet CSharpCodeAnalyst.Cli.dll -sln:./MyApp.sln -rules:./architecture.rules.txt -sarif:./artifacts/architecture.sarif
```

> **Linux / macOS note:** Pure `net10.0` / ASP.NET / class-library solutions validate directly on Linux (`ubuntu-latest`) or macOS as long as the .NET SDK is installed and the solution has been restored/built. On non-Windows hosts, `CSharpCodeAnalyst.Cli` also passes `EnableWindowsTargeting=true` to MSBuild automatically, so SDK-style solutions containing `net10.0-windows` / WPF projects can often be validated on Linux as well once restored and built with `-p:EnableWindowsTargeting=true`.

## Generating the command line

The Architectural Rules view has a **Command line** button (clipboard icon) that copies a validation command line to the clipboard.

## Result Code

| Code | Description                       |
| ---- | --------------------------------- |
| 0    | No violation found                |
| 1    | Violation found                   |
| 2    | Validation failed, see log output |

## Running from CI / scripts

`CSharpCodeAnalyst.Cli` is a true console application (`OutputType=Exe`), so stdout, stderr, pipes, output redirection and exit codes (`$LASTEXITCODE` in PowerShell, `$?` in bash) work natively with no `Start-Process` wrapper.

`appsettings.json` (if present next to the CLI, e.g. in the desktop release folder) is resolved relative to `AppContext.BaseDirectory`, not the process's current working directory. In the standalone CLI package no `appsettings.json` is required — built-in defaults are used unless overridden via `-exclude-projects` / `-include-external` / `-configuration`.

## SARIF output

`-sarif:<file>` writes the same result as a [SARIF 2.1.0](https://docs.oasis-open.org/sarif/sarif/v2.1.0/sarif-v2.1.0.html)
log, the format CI systems read to turn findings into annotations on a pull request. It does not
replace `stdout`: the readable text report is still printed to `stdout` for the CI log while SARIF
is written to the file in the same single run.

What ends up in the file:

- **One result per offending place.** A dependency rule produces one result per violating relationship, a `MAXLINES` rule one per element above the threshold. A `NOCYCLES` violation stays one result — a cycle is a property of the whole group — with its participants as locations.
- **`ruleId` is the rule keyword** (`DENY`, `RESTRICT`, `ISOLATE`, `NOCYCLES`, `MAXCYCLICITY`, `MAXLINES`), not the individual rule line. The concrete line is in the message and in `properties.ruleText`, and every result points back at it through `relatedLocations`. Editing a pattern therefore does not orphan the alerts of that rule.
- **Paths are relative to the source root**, with `originalUriBaseIds.SRCROOT` naming the root. See [What to pass as `-source-root`](#what-to-pass-as--source-root) below.
- **`partialFingerprints`** identify a finding by what it says about the architecture — the two elements and the relationship type — never by file or line. Moving code does not turn an acknowledged alert into a new one.
- **Rules that match nothing, and parser failures, are `toolConfigurationNotifications`**, not results. They are problems with the run, not findings about the code, which keeps "no results" equivalent to exit code 0.

### What to pass as -source-root

**The directory the code was checked out into** — the one from which you see `src\`, `README.md`
and the rest of the repository. Nothing more clever than that.

It is not related to `-sarif`. `-sarif` is only the destination the report file is written to;
`-source-root` is applied to the source file paths *inside* the report.

| Where you run it            | What to pass                  |
| --------------------------- | ----------------------------- |
| GitHub Actions              | `${{ github.workspace }}`     |
| Azure DevOps                | `$(Build.SourcesDirectory)`   |
| GitLab CI                   | `$CI_PROJECT_DIR`             |
| Jenkins                     | `$WORKSPACE`                  |
| Locally                     | the directory you cloned into |


The default is the directory of the `.sln`, which is right only when the solution sits at the root of the checkout. With `src\MyApp.sln`, `<root>\src\App\Foo.cs` would be written as `App/Foo.cs`, the consumer would look for `App/Foo.cs` at the root, find nothing, and drop the finding without saying so.

**How to tell you got it right:** open the generated file and look at any `artifactLocation.uri`. It has to read like a path you would see when browsing the repository (`src/App/Foo.cs`) and carry `"uriBaseId": "SRCROOT"`. A `uri` starting with `file:///` means that file lies outside the root you
passed, and no consumer will match it.

### GitHub Actions

```yaml
- name: Validate architecture
  id: validate
  continue-on-error: true
  run: |
    dotnet "${{ github.workspace }}/tool/CSharpCodeAnalyst.Cli.dll" \
      -sln:"${{ github.workspace }}/src/MySolution.sln" \
      -rules:"${{ github.workspace }}/architecture.rules.txt" \
      -source-root:"${{ github.workspace }}" \
      -sarif:"${{ runner.temp }}/architecture.sarif"

- name: Upload SARIF
  uses: github/codeql-action/upload-sarif@v3
  with:
    sarif_file: ${{ runner.temp }}/architecture.sarif
    category: architecture

- name: Fail on validation error
  if: steps.validate.outcome == 'failure'
  run: exit 1
```

`continue-on-error` on the validation step is what lets the upload run even when violations were found — the findings are the point of the upload. The last step still fails the job.

The report is deliberately written outside the checkout here: `-sarif` and `-source-root` have nothing to do with each other. `-sarif` is only the destination of the file and is never read back; `-source-root` is applied to the source file paths *inside* the report. Writing the report into
`artifacts\` or a temp directory must not change how the findings point at the code.

## Doxygen import on Linux

`CSharpCodeAnalyst.exe` is a WPF application and runs on Windows only. For codebases that live on a Linux machine there is a second, much smaller tool, **`CSharpCodeAnalyst.Linux`**. It supports two commands and writes the resulting code graph in the [plain text graph format](plain-text-graph-format.md). You then copy that file to Windows and open it with **Import > Plain text** — and analyze it there as usual:

- **`-doxygen`** — runs doxygen over a C++, Python or Java source directory and converts its XML output.
- **`-clangd`** — converts one or more YAML index files produced by `clangd-indexer --format=yaml` (filtering out system and third-party headers right on Linux, shrinking multi-hundred-MB YAML files to a few megabytes before copying to Windows).

The plain text format loses nothing here: it carries elements, roles, relationships, attributes and source locations, and neither doxygen nor clangd reports source metrics.

### Building it

The release build attaches it as `CSharpCodeAnalyst.Linux-x64.zip` next to the application. The tool is published as **one self-contained file** — no .NET installation needed on the target. It can be built on Windows for Linux:

```powershell
dotnet publish .\src\CSharpCodeAnalyst.Linux\CSharpCodeAnalyst.Linux.csproj -c Release -r linux-x64 -o artifacts\publish-linux
```

Any other runtime identifier works as well (`linux-arm64`, `osx-arm64`, `win-x64`). The project switches on self-contained, single file and trimming as soon as a runtime identifier is given; the result is a single file of roughly 18 MB.

> Unlike the C# import, this tool contains neither Roslyn nor MSBuild. That is what makes the single file possible: Roslyn's `MSBuildWorkspace` and `Microsoft.Build.Locator` look for files next to their DLLs, which do not exist inside a single-file bundle. The C# solution import is therefore not available in this tool — to validate C# solutions on Linux, use **`CSharpCodeAnalyst.Cli`** above instead.

### Running `-doxygen`

```bash
sudo apt install doxygen                # once
chmod +x CSharpCodeAnalyst.Linux          # a file copied from Windows has no executable bit
./CSharpCodeAnalyst.Linux -doxygen -source:/home/me/myproject -out:myproject.graph.txt
```

| Argument             | Required | Description                                                                                         |
| -------------------- | :------- | --------------------------------------------------------------------------------------------------- |
| -doxygen             | yes      | The command: import via doxygen.                                                                    |
| -source:<dir>        | yes      | Source directory doxygen runs over, recursively.                                                    |
| -out:<file>          | yes      | Graph file to write. The directory is created if it does not exist.                                 |
| -language:<language> | no       | `cpp` (default), `python` or `java`. Decides which files doxygen reads and which directories are excluded. |
| -hierarchy:<mode>    | no       | `declared` (default): namespaces / packages as declared in the code. `directories`: namespaces from the directory structure below `-source`. |
| -name:<name>         | no       | Project name, the root element of the graph. Default: the name of the source directory. Whitespace is removed (`My Project` becomes `MyProject`), because the graph file cannot carry it — the same rule the import applies to all C++ names. |
| -work-dir:<dir>      | no       | Keep the generated Doxyfile and doxygen's XML in this directory. Default: a temporary directory that is deleted afterwards. |
| -help                | no       | Show the usage.                                                                                     |

### Running `-clangd`

First generate a YAML index with `clangd-indexer` (see [C++ via clangd YAML](other-languages.md#via-clangd-yaml)), then convert it into a compact plain text graph file:

```bash
clangd-indexer --executor=all-TUs --format=yaml /home/me/myproject/build/compile_commands.json > index.yaml
./CSharpCodeAnalyst.Linux -clangd -yaml:index.yaml -source:/home/me/myproject/src -out:myproject.graph.txt
```

To merge several subprojects into one graph, pass `-yaml:` multiple times:

```bash
./CSharpCodeAnalyst.Linux -clangd -yaml:projA.yaml -yaml:projB.yaml -source:/home/me/repo/src -out:repo.graph.txt
```

| Argument          | Required | Description                                                                                         |
| ----------------- | :------- | --------------------------------------------------------------------------------------------------- |
| -clangd           | yes      | The command: convert clangd-indexer YAML output.                                                    |
| -yaml:<file>      | yes      | YAML index file produced by `clangd-indexer --format=yaml`. May be passed multiple times.           |
| -out:<file>       | yes      | Graph file to write. The directory is created if it does not exist.                                 |
| -source:<prefix>  | no*      | Source root prefix used to filter out system and third-party headers. Optional for `declared`, required for `directories`. |
| -hierarchy:<mode> | no       | `declared` (default): C++ namespaces from the code. `directories`: namespaces from the folders below `-source`. |
| -name:<name>      | no       | Project name, the root element of the graph. Default: last segment of `-source`, or the first YAML file name. Whitespace is removed. |
| -help             | no       | Show the usage.                                                                                     |

The options and their defaults match the corresponding import dialogs in the Windows application. Unknown arguments are rejected rather than ignored, so a typo fails the run instead of silently falling back to a default.

| Exit code | Description                                   |
| --------- | --------------------------------------------- |
| 0         | Graph written                                 |
| 2         | Wrong arguments or the import failed, see the error output |

Ctrl+C stops doxygen (or cancels conversion) and removes any temporary working directory.

**Source locations** in the graph are the paths from the Linux machine (`/home/me/myproject/...`). They are kept as they are, so jumping to the source from the application on Windows does not find the files unless the same paths exist there.

## Rules file syntax

See [README.md](../README.md) and [Architectural rules](architectural-rules.md).
