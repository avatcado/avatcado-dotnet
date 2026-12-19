# Contributing

Install the .NET 11 SDK and a supported .NET 10 SDK. Keep both runtime patches current. No Avatcado account or credential is needed.

```sh
dotnet format whitespace . --folder --exclude '**/bin/**' '**/obj/**' --verify-no-changes
sh scripts/check.sh artifacts
```

Choose a new destination directory. The first restore needs NuGet.org access. For offline development point `AVATCADO_TEST_FEED` to a local folder with the reviewed dependency packages. Keep that folder separate from build output.

The checks compile with nullable analysis and warnings treated as errors, execute the mandatory xUnit suite on both runtimes, run the checkout and receiver examples, inspect package contents and XML documentation, and prove that missing assemblies and skipped checks fail. A fresh consumer outside the checkout restores only from an isolated local feed and compares the installed package with the candidate. Both runtimes must pass all 53 contract cases, five signed callbacks and callback mutations.

For a faster development cycle, run a single target after restore.

```sh
dotnet run --project tests/Avatcado.Tests -f net10.0 -- -failSkips -failWarns
dotnet run --project examples/Checkout
dotnet run --project examples/Receiver
```

Add a failing offline test before changing a public method, transport rule or response model. Include cancellation, malformed responses, uncertainty and redaction. Avoid real identifiers, keys and receiver addresses. Additive response properties must remain available through the raw envelope. The opt-in installed consumer gateway mode requires a numeric loopback broker and never accepts a real account key.

## Compatibility and release

The first published NuGet version establishes the public API baseline. Keep .NET 10 and .NET 11 consumer coverage while those runtimes are [supported upstream](https://dotnet.microsoft.com/en-us/platform/support/policy). For later releases compare public signatures and run the previous consumer suite against the candidate. Update XML documentation and the changelog with every public API change.

Use semantic versioning. Announce breaking changes in a minor release before 1.0 or a major release afterwards. Mark deprecations with `Obsolete`, include migration guidance and keep replacements available for at least one minor release before removal in the next breaking release. Urgent security changes may need an advisory and shorter timeline.

Public CI verifies and uploads a candidate without release credentials. A protected release process must approve the package digest, candidate revision and intended staging revision. Verify the actual installed NuGet package independently after publication. Stop on failure and use a new version for corrections.
