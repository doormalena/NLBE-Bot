# Security policy

## Supported versions

Only the latest [release](https://github.com/doormalena/NLBE-Bot/releases/latest) is supported. Every merge to `main` gets its own version, and fixes are not backported to older versions.

## Reporting a vulnerability

Report a vulnerability privately with GitHub's private vulnerability reporting: open the **Security** tab of the repository, choose **Report a vulnerability**, or go directly to <https://github.com/doormalena/NLBE-Bot/security/advisories/new>.

Do not open a public issue or pull request, and do not post it in the Discord server.

Please include:

- the affected version;
- steps to reproduce;
- the impact;
- a proof of concept, if you have one.

Never include real Discord tokens, Wargaming application IDs or member data. Use dummy values instead.

## What to expect

- You get an acknowledgement and a first assessment within 7 days.
- You are kept informed until the fix is released.
- You are credited in the advisory if you want to be.

## Verifying a download

Every release package (`NLBE-Bot-<version>-win-x64.zip`) built on `main` has a GitHub artifact attestation (build provenance, signed with Sigstore) that proves it was built by this repository's release workflow. Verify a download before you install it, with the GitHub CLI:

```pwsh
gh attestation verify NLBE-Bot-<version>-win-x64.zip --repo doormalena/NLBE-Bot --signer-workflow github.com/doormalena/NLBE-Bot/.github/workflows/release.yml --source-ref refs/heads/main
```

Do not install a package when this fails. The [README](README.md#verifying-a-package) also describes how to verify without a GitHub account or token. This is not an Authenticode signature: Windows does not show the attestation.

## Scope

In scope:

- the bot (`NLBE-Bot`);
- the `WorldOfTanksBlitzApi` library;
- the GitHub workflows.

Out of scope:

- Discord, Wargaming, WotInspector, Blitzstars and BlitzKit: report those to the services themselves;
- the configuration of the NLBE Discord server itself.
