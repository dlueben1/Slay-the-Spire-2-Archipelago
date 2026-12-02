# Domain tests

Run from the repository root:

```powershell
dotnet test client/StS2AP.Domain.Tests/StS2AP.Domain.Tests.csproj -c Release
```

These are discoverable xUnit tests for `StS2AP.Domain`. They reference only the domain
library, not the client, MegaCrit, Godot, Harmony, or RitsuLib. No game installation,
AP server, local.props, or packaging/export step is needed. This is intentional: the domain
project holds self-contained business logic so it is easier to test.

The domain uses C# 15 union types, so building needs the .NET 11 SDK. The tests target net9.0,
like the domain library. `RollForward=Major` lets the runner use a newer runtime on development
machines without .NET 9 installed; CI installs the .NET 9 runtime as well.

Use `[Fact]` for examples and `[Theory]` for explicit boundary cases. Where a case needs many
inputs, loop over a fixed grid in one `[Fact]` so failures are reproducible.

Current coverage includes both supported assignment provenances, malformed/null wire
values, provenance identity, complete reward shapes, immutable snapshots, card recipes and
deferred/revealed card rules, participant readiness and blocker priority, receipt validation,
and resume identity matching. They do not claim to test native RNG advancement, network
ordering, reward grants, saves, or reconnection. The C# adapter tests reject obsolete
replica-generation requests; generation is no longer a representable case in the domain model.

Warnings are errors in both the domain library and these tests.

The separate xUnit project, `StS2AP.RegressionTests`, checks adapter calls and packaging.
Keep adapter-boundary tests distinct from domain unit tests.
