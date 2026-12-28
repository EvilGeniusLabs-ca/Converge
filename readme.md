<h1 align="center">Converge</h1>

<p align="center"><b>Every computer you connect to, in one window.</b><br>SSH, RDP and VNC as tabs, for Windows, Linux and macOS. Free and open source.</p>

<p align="center">
  <a href="https://github.com/EvilGeniusLabs-ca/Converge/releases/latest"><img alt="Download for Windows, Linux and macOS" src="https://img.shields.io/badge/download-Windows%20%7C%20Linux%20%7C%20macOS-6f42c1?style=for-the-badge"></a>
  <a href="https://github.com/EvilGeniusLabs-ca/Converge/releases"><img alt="Latest release" src="https://img.shields.io/github/v/release/EvilGeniusLabs-ca/Converge?include_prereleases&style=for-the-badge&label=latest%20release&color=6f42c1"></a>
  <a href="https://github.com/EvilGeniusLabs-ca/Converge/stargazers"><img alt="GitHub stars" src="https://img.shields.io/github/stars/EvilGeniusLabs-ca/Converge?style=for-the-badge&logo=github&label=star&color=2b2b3c"></a>
</p>

<p align="center">
  <img alt="CI" src="https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2FEvilGeniusLabs-ca%2FConverge%2Fmain%2F.github%2Fbadges%2Fci.json">
  <img alt="Windows build" src="https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2FEvilGeniusLabs-ca%2FConverge%2Fmain%2F.github%2Fbadges%2Fwindows.json">
  <img alt="Linux build" src="https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2FEvilGeniusLabs-ca%2FConverge%2Fmain%2F.github%2Fbadges%2Flinux.json">
  <img alt="macOS build" src="https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2FEvilGeniusLabs-ca%2FConverge%2Fmain%2F.github%2Fbadges%2Fmacos.json">
  <a href="#verify-your-download"><img alt="Signed: Authenticode and GPG" src="https://img.shields.io/badge/signed-Authenticode%20%2B%20GPG-blue"></a>
  <a href="LICENSE"><img alt="Licence: MIT" src="https://img.shields.io/badge/licence-MIT-green"></a>
</p>

<p align="center"><sub>The build badges show the build of the latest release.</sub></p>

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

## Verify your download

Every release is signed by EvilGeniusLabs.ca, so you can check that a download is the one we published and was not changed on the way.

- **Windows:** `Converge.exe` carries an Authenticode signature. Right-click it, choose **Properties**, open **Digital Signatures**: the signer is **EvilGeniusLabs.ca**. In PowerShell: `Get-AuthenticodeSignature .\Converge.exe`.
- **Every platform:** each release has `SHA256SUMS`, the checksum of every file, and `SHA256SUMS.asc`, a GPG signature of that list. Download both, and the public key `evilgeniuslabs-release.asc` (also attached to each release), beside your file, then:

```
gpg --import evilgeniuslabs-release.asc
gpg --verify SHA256SUMS.asc SHA256SUMS
sha256sum --check --ignore-missing SHA256SUMS
```

`gpg --verify` must say **Good signature from "EvilGeniusLabs.ca"**, and `sha256sum` must say **OK** for your file. On macOS use `shasum -a 256 --check --ignore-missing SHA256SUMS`. The public key is [packaging/evilgeniuslabs-release.asc](packaging/evilgeniuslabs-release.asc). Its fingerprint is:

```
4EFD 7183 3C99 5763 9C1F  831A 3568 151D EB8B FFE3
```

The macOS app is not yet signed by Apple, so macOS asks before opening it the first time; the release notes say how. The GPG check above still tells you the download is genuine.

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

To publish, run `./build.ps1` on Windows or `./build.sh` on Linux and macOS. It builds, runs the tests, and publishes a self-contained single file for this computer into `artifacts/publish/<runtime>/`. Add `-All` (`--all`) for all five runtimes (win-x64, linux-x64, linux-arm64, osx-x64, osx-arm64), or `-Runtime` (`--runtime`) with a runtime name for one. `./build.sh --package` also makes the downloads in `artifacts/packages/`; the macOS `.dmg` can only be made on a Mac. `--sign` (`-Sign`) is for the maintainer's release builds: it signs the Windows exe and the checksums, and needs the EvilGeniusLabs.ca keys; builds without it are simply unsigned.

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
