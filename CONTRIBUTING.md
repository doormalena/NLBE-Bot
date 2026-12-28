# Contributing

This is the short version of how to change NLBE-Bot. [CLAUDE.md](CLAUDE.md) has all conventions and the design in detail; [docs/architecture.md](docs/architecture.md) shows the design in diagrams.

Report a vulnerability privately, not in an issue or pull request: see [SECURITY.md](SECURITY.md).

## Build and test

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```pwsh
dotnet build
dotnet test
```

The README describes how to [run the bot](README.md#development) on a test server and how to test the [PowerShell scripts](README.md#powershell).

After a package change, run `dotnet restore` and commit the changed `packages.lock.json` files.

## Work test-first

1. Write a test that fails. For a bug, the test reproduces the bug.
2. Make the smallest change that makes it pass.
3. Clean up, with all tests passing.

Show the failing run in the pull request, under "Validation". When a new or corrected test passes right away, break the code temporarily to prove that the test can fail. A change without behavior, such as documentation, needs no new test.

Name a test `Method_ExpectedBehavior_WhenCondition` and mark its parts with `// Arrange.`, `// Act.` and `// Assert.`.

## Code and text

- `.editorconfig` sets the code style; many rules are errors.
- The bot's messages are in Dutch. Code, logs and documentation are in English.
- Update the documents in `docs/` when behavior changes.
- Never commit tokens, application IDs or other secrets. Don't use real usernames or nicknames in issues, pull requests, commits or tests.

## Commits and pull requests

Write commit messages and the pull request title as [Conventional Commits](https://www.conventionalcommits.org/). A pull request is squashed into one commit with its title and description as the message, and that message determines the version:

| Prefix | Version |
| --- | --- |
| `feat!:`, or `BREAKING CHANGE:` in the text | major |
| `feat:` | minor |
| `fix:`, `perf:`, `test:`, `refactor:`, `chore:`, `docs:` | patch |

A pull request must pass the build, the tests, the script checks and the [SonarCloud quality gate](https://sonarcloud.io/summary/new_code?id=NLBE-Bot): more than 80% test coverage on changed code, at most 3% duplicated lines, and no new bugs or vulnerabilities.

Before you call a pull request ready for review, wait for the checks and look at its open issues in SonarCloud. Fix every issue your change introduces, whatever its severity, also when the quality gate passes and also in test files. If an issue can't or shouldn't be fixed, name it in the pull request with the reason.
