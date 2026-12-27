## Test framework: xUnit v3

- Tests live in `tests/Modules/<Module>.Tests/` for a module, `tests/Architecture.Tests/` for rules, `tests/Kernel/` for the Kernel. Name tests as sentences with underscores.
- Run one project with `dotnet test --project tests/Modules/<Module>.Tests/<Module>.Tests.csproj`; build first with `dotnet build build.proj`.
- `[Fact]` for one case, `[Theory]` with `[InlineData]` for a table of cases.
- CI fails when a module's Domain or Application, or the Kernel, is below the line coverage `tests/coverage.props` sets for its layer (90 %, 80 % and 90 % as generated). Check before pushing with `bash .github/scripts/test.sh` after a Release build. Add tests; never lower a threshold to get to green.
- `bash .github/scripts/test.sh --modules Billing,Shipping` runs what a change to those modules can break: their tests, every test project that references them, directly or through another project, the architecture tests and the integration test classes tagged with them or with `All`; the coverage gate then checks those modules alone. `--source <test file>` adds the project a test file is in, or of the integration tests the classes tagged as the file is. CI passes both on a pull request whose change stays within modules. `--parallel <n>` sets how many projects run at once (one per core by default); one that starts the AppHost runs alone, after the others.
