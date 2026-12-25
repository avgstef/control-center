# Code signing policy

**Status:** the files are not signed yet. avgstef is preparing its application to the open source program of
[SignPath Foundation](https://signpath.org). Until a release says that it is signed, check it with `SHA256SUMS.txt` and
GitHub's proof of origin, see [Build and publish](build-and-publish.md).

After the application is accepted: Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by
[SignPath Foundation](https://signpath.org). Windows then shows **SignPath Foundation** as the publisher.

## Who does what

| Role | Who | What |
|---|---|---|
| Committers and reviewers | [avgstef](https://github.com/avgstef) | Changes the source code, and reviews every change that somebody else suggests |
| Approvers | [avgstef](https://github.com/avgstef) | Approves every single signing request by hand |

Everybody with one of these roles uses two-factor login for GitHub and SignPath.

## What gets a signature

Only avgstef's own files, built from this repository by [GitHub Actions](../.github/workflows/release.yml) from a version tag:

- `avgstef.exe`
- `avgstef_native.dll` and `avgstef_video.dll`, compiled in the same run from [their source](../native)
- the uninstaller and the setup `avgstef-setup-<version>.exe`

Each names the product **Control Center by avgstef** and the same version. Libraries and drivers of others keep the
signature of their own makers, or none. A build from a developer's PC is never signed.

## Privacy

avgstef has no account, no advertising and no tracking. The [privacy page](privacy.md) lists every place it contacts. The
setup shows that list before it installs anything and lets you turn the daily connections off.

## Changes to Windows

avgstef changes settings of Windows only after you confirmed a list of the changes, and it can take every one back. The
uninstaller offers to take everything back as well. avgstef never turns off Windows Defender, the Firewall, SmartScreen or
Windows' core protection.

## Report a problem

If a signed file looks wrong or does something it should not, open an [issue](https://github.com/avgstef/control-center/issues).
