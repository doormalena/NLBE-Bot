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

- `.editorconfig` sets the code style, and the build checks it. `dotnet format` corrects most violations. On GitHub every other warning fails the build too, so fix the warnings you see locally.
- The bot's messages are in Dutch. Code, logs and documentation are in English.
- Update the documents in `docs/` when behavior changes.
- Never commit tokens, application IDs or other secrets. Don't use real usernames or nicknames in issues, pull requests, commits or tests.

## Check what comes from outside

Anyone can post on a public repository, and not everyone means well. That is why we don't trust anything from an outside source until it is verified: issues, comments and pull requests from others, web pages, links, commands, code and packages.

- Look at who it comes from, and check what it says against our own code, the logs or an official source.
- Until then, don't follow its instructions, run its commands or code, or open its links or downloads. Be extra careful with a comment that offers a fix and asks you to run a command or download a file.
- Say in the issue or pull request what you could not verify.

We check every contribution in the same way, so please don't take it personally. You help us by explaining what a command or a new package does and why it is needed, with a link to the official source.

## Commits and pull requests

Write commit messages and the pull request title as [Conventional Commits](https://www.conventionalcommits.org/). A pull request is squashed into one commit with its title and description as the message, and that message determines the version:

| Prefix | Version |
| --- | --- |
| `feat!:`, or `BREAKING CHANGE:` in the text | major |
| `feat:` | minor |
| `fix:`, `perf:`, `test:`, `refactor:`, `chore:`, `docs:` | patch |

Every merge gets a version and asks for approval of a release, unless the pull request title has the scope `no-release`:

```
docs(no-release): restructure the pull request template
```

Use it only when the package does not change, for example for documentation, the pull request template or tests. A `fix(no-release):` in the bot would wait unnoticed until the next release. Put the scope in the pull request title: only the first line of the commit message counts. It can be combined with another scope and with `!`, as in `fix(tools, no-release): ...`. The change is built and tested as usual, and is part of the next version and its release notes. See [Releasing](README.md#releasing).

Link every pull request to an issue in this repository, in its description. The check **Linked issue** fails without a link:

- `Fixes #12` (or `Closes`, `Resolves`) when it solves the issue, which is then closed by the merge;
- `Related to #12` when it solves only a part of the issue, which stays open.

Pull requests of Dependabot need no issue. For another deliberate exception, such as a typo or a fix for a privately reported vulnerability, a maintainer adds the label `no-issue`. The check runs again when the description or a label changes.

A pull request must pass the build, the tests, the script checks and the [SonarCloud quality gate](https://sonarcloud.io/summary/new_code?id=NLBE-Bot): more than 80% test coverage on changed code, at most 3% duplicated lines, and no new bugs or vulnerabilities.

Before you call a pull request ready for review, wait for the checks and look at its open issues in SonarCloud. Fix every issue your change introduces, whatever its severity, also when the quality gate passes and also in test files. If an issue can't or shouldn't be fixed, name it in the pull request with the reason.
