# Contributing to Converge

Thanks for your interest in Converge - an open-source (MIT) desktop application for opening SSH, RDP, and VNC connections from one window. Contributions are welcome: bug reports, fixes, features, docs, and test reports against servers we don't have.

## Where the code actually lives

The **canonical upstream is the self-hosted GitLab instance at `gitlab.evilgeniuslabs.ca`**. All development, CI, and releases happen there.

**The GitHub repository is a one-way mirror** (GitLab --> GitHub). It exists to give the project a public home and a download host. It is updated once per release: each release is one commit on GitHub `main`, holding that release's source. The day-to-day history stays on GitLab. Because the mirror only goes one way, **a pull request merged on GitHub would not flow back to the upstream and would be replaced at the next release.** That is not a snub, just how the mirror works, so the contribution flow has one extra step, described below.

## How to contribute right now

**Issues - bug reports and feature requests:** open them on **GitHub Issues**. Include your OS, the protocol (SSH, RDP, VNC), what the remote server is (for example Windows Server 2025, Ubuntu with xrdp, macOS Screen Sharing), and steps to reproduce.

**Security issues:** do not open an issue - see [SECURITY.md](SECURITY.md).

**Code - pull requests:**

1. Fork the GitHub mirror and create a branch off `main`.
2. Make your change. Keep one logical change per PR, match the surrounding code style, and make sure the test suite still passes (`dotnet test Converge.slnx` - see [Building from source](readme.md#building-from-source) in the README).
3. **Sign your commits** with the Developer Certificate of Origin: `git commit -s` (adds a `Signed-off-by:` line certifying you wrote the change and can submit it under the project licence).
4. Open the PR against the GitHub mirror.
5. A maintainer reviews it, then **lands your commits in the GitLab upstream** with your authorship kept, and closes your PR with a comment saying which release it will be in.
6. When that release is published, its commit on GitHub lists you in a `Co-authored-by:` line, so GitHub shows you as a contributor, and the CHANGELOG names your change. Your commits themselves stay in the GitLab history, because GitHub gets one commit per release.

No CLA is required. Converge is MIT-licensed and **inbound contributions are accepted under the same licence** (inbound = outbound). The DCO sign-off is all we ask for provenance.

## Contributing directly on GitLab (future)

Once the GitLab instance is opened to public registration, you'll be able to skip the GitHub round-trip and submit **merge requests directly on `gitlab.evilgeniuslabs.ca`**, where CI runs natively. Until then, the GitHub PR flow above is the path in. This document will be updated when that opens.

## Development setup

See [Building from source](readme.md#building-from-source) in the README: you need the **.NET 10 SDK** (not just the runtime), and the IronRDP package attached to the release. The normal loop is `dotnet build Converge.slnx` / `dotnet test Converge.slnx`; run it with `dotnet run --project src/Converge`.

Keep the interface and the working code apart: database, encryption, and connection logic go in `Converge.Data` or `Converge.Sessions`, with no Avalonia types, and get tests. Views hold only visual behaviour. See [design.md](Documentation/design.md) and [sessions.md](Documentation/sessions.md).

## Test reports

Converge is tested against a handful of servers: Windows Server 2025 and Windows 7 over RDP, a Linux XFCE desktop and macOS Screen Sharing over VNC, and Linux and macOS over SSH. If you connect to something else - another Windows version, xrdp, a different VNC server - a report of what worked and what didn't is a genuinely valuable contribution. Open it as an issue.

## Conduct

See [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md). Be respectful and constructive, assume good faith, and help keep this a welcoming project for everyone.
