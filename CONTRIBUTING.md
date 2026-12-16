# Contributing

Thanks for helping make Rayline safer and more useful.

## Ground Rules

- Do not commit real proxy links, credentials, private keys, Apple signing
  certificates, personal logs, or machine-specific paths.
- Use XCTest for macOS and the isolated test runner for Windows. Put
  cross-platform parser examples in `Tests/shared_test_cases.json`.
- Both clients use sing-box. Native protocol experiments are kept
  outside `main`; do not add them back without a separate threat model,
  benchmarks, and review plan.
- Security-sensitive changes should be small, reviewable, and documented.
- Avoid adding dependencies unless the benefit is clear and the license is
  compatible with MIT.

## Local Checks

Run Swift tests:

```bash
swift test
```

On Windows x64, use the .NET 10 SDK. These commands compile the client and
exercise only its core with synthetic data.

```powershell
dotnet restore Windows/Client --locked-mode
dotnet restore Windows/Tests --locked-mode
dotnet build Windows/Client -c Release --no-restore
dotnet run --project Windows/Tests -c Release --no-restore
```

Before opening a pull request, also scan the diff for personal data:

```bash
git diff --check
bash scripts/privacy_scan.sh
```

The scan intentionally allows documented examples in contributor and release
guidance. Review any reported match before pushing.

## Pull Request Checklist

- tests added or updated for behavior changes;
- the applicable platform builds and tests pass;
- no real credentials, logs, certificates, or personal paths are committed;
- README, SECURITY, or PRIVACY docs updated when behavior changes.

## Releases

Release preparation is tracked in [docs/RELEASE_CHECKLIST.md](docs/RELEASE_CHECKLIST.md).
Do not publish release tags until local tests, privacy review, and generated
artifact checks are complete.
