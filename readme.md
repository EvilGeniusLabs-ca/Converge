# Converge

Converge keeps the computers you connect to in one list and opens them as tabs in one window: SSH terminals, Windows desktops over RDP, and Linux desktops and Macs over VNC. It runs on Windows, Linux and macOS.

![The Converge main window: connections in folders on the left, open sessions in tabs on the right.](Documentation/Manual/markdown/assets/main-window.png)

Version 0.5 is the first public release, a preview. What it does and what is not there yet are in the [0.5.0 release notes](Documentation/releases/v0.5.0.md).

There is no account and no cloud, and Converge sends nothing about you anywhere. Your connections and saved passwords are kept in one file on your own computer, encrypted with a master password only you know.

## Download

Get Converge from the [Releases page](https://github.com/EvilGeniusLabs-ca/Converge/releases). There is one download for each platform:

- Windows x64: a `.zip`.
- Linux x64 and arm64: a `.tar.gz`, with `install.sh` to add a menu entry and a desktop shortcut.
- macOS, Apple silicon and Intel: a `.dmg`.

Each download is the whole program, so you do not need to install .NET. The release notes say which file to pick and how to start it on each platform.

## Help

The user manual is online at [evilgeniuslabs.ca/books/converge-help](https://evilgeniuslabs.ca/books/converge-help), and each release has it attached as a PDF. Its source is in [Documentation/Manual/markdown/](Documentation/Manual/markdown/), one file per chapter.

To report a problem or ask for something, open an issue here. For a security problem, read [SECURITY.md](SECURITY.md) first instead.

## Building from source

You need the .NET 10 SDK, and the IronRDP package described below.

```
dotnet build Converge.slnx
dotnet test Converge.slnx
dotnet run --project src/Converge
```

Do not pass `--nologo` to `dotnet test`: it is handed on to the test program, and no tests run.

To publish, run `./build.ps1` on Windows or `./build.sh` on Linux and macOS. It builds, runs the tests, and publishes a self-contained single file for this computer into `artifacts/publish/<runtime>/`. Add `-All` (`--all`) for all five runtimes (win-x64, linux-x64, linux-arm64, osx-x64, osx-arm64), or `-Runtime` (`--runtime`) with a runtime name for one. `./build.sh --package` also makes the downloads in `artifacts/packages/`; the macOS `.dmg` can only be made on a Mac.

The database is `converge.db` next to the program (on macOS, in `~/Library/Application Support/Converge`). Set `CONVERGE_DB` to the full path of another file to use that instead, so a development build never touches your own connections.

Converge uses its own build of IronRDP (`Devolutions.IronRdp`), with changes Converge needs and native libraries for all five runtimes. It is not on nuget.org. Before you build, download the `.nupkg` attached to the release you are building from the [Releases page](https://github.com/EvilGeniusLabs-ca/Converge/releases) into a folder named `packages` at the top of the repository, next to `nuget.config`. Everything else comes from nuget.org.

Built with .NET 10, Avalonia 12, CommunityToolkit.Mvvm, Entity Framework Core on SQLite (SQLite3 Multiple Ciphers), SSH.NET and IronRDP. The VNC client is Converge's own, built from MarcusW.VncClient's code.

## Documents

- [CHANGELOG.md](CHANGELOG.md) - what changed in each release.
- [design.md](Documentation/design.md) - how Converge is put together.
- [sessions.md](Documentation/sessions.md) - how sessions, tabs and session windows work.
- [glossary.md](Documentation/glossary.md) - terms used in the project.
- [CONTRIBUTING.md](CONTRIBUTING.md) - how to report issues and send changes.
- [SECURITY.md](SECURITY.md) - how to report a vulnerability.
- [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md)
- [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) - the software Converge includes, and its licences.

## Licence

Converge is free and open source, under the MIT licence. See [LICENSE](LICENSE).
