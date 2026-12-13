# TestSuiteClangd

Parser input for the clangd importer (`CSharpCodeAnalyst.Importers.Clangd`), the C++ counterpart of
`TestSuite/` and `TestSuiteDart/`. Do not consume it from production code: it is a small Qt 6 library
full of constructs whose clangd representation is easy to get wrong (unscoped and anonymous enums,
partial and explicit template specializations, local classes, anonymous unions, type aliases,
member pointers passed without a call, factory methods, delegating constructors, and every
`connect` / `disconnect` form the Qt signal/slot mapping handles).

The layout is deliberate: headers in `include/`, sources in `src/`, and the build directory (with
the moc output) inside the fixture. That way the tests can choose a source root that covers
everything, only `src/`, or excludes the build directory.

## How the tests use it

The fixture is never built on the test machine. `tests/Tests/TestData/clangd-fixture-index.yaml` holds the
recorded `clangd-indexer --format=yaml` output, reduced by `docker/filter_index.py` to the fixture's
own symbols (plus `QObject::connect` / `disconnect`). Its file URIs point to `/work/TestSuiteClangd`,
the path inside the container; `ClangdFixture` rewrites them to this directory, so the Qt step can
read the sources. `ClangdFixtureApprovalTests` asserts on the converted graph and needs neither
Docker, Qt nor clangd.

## Re-recording

Needs Docker (Rancher Desktop works). After changing the fixture:

```powershell
.\tests\Fixtures\TestSuiteClangd\record.ps1
```

The image (Ubuntu 24.04, Qt 6 from the distribution, `clangd_indexing_tools` pinned in
`docker/Dockerfile`) copies the fixture to `/work/TestSuiteClangd`, builds it with CMake/Ninja so the
moc output exists, runs `clangd-indexer --executor=all-TUs`, filters the result and writes it to
`tests/Tests/TestData/`. Pass `-RawDirectory <dir>` to also get the unfiltered index for inspection (large,
never commit it). Then run `ClangdFixtureApprovalTests` and update the expectations.
