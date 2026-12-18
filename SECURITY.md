# Security Policy

Converge is a local desktop application: no account, no cloud, no telemetry. Your connections and saved passwords stay on your machine, in a database encrypted with your master password. It does hold credentials and talk to remote servers over SSH, RDP, and VNC, so security issues matter here more than in most desktop tools.

## Reporting a vulnerability

Please report security issues privately, not in a public issue or pull request.

Email **evilgenius@evilgeniuslabs.ca** with:

- what the problem is and where (component, file, or feature),
- how to reproduce it, ideally with a minimal example,
- the impact you think it has.

You will get an acknowledgement within a few days. This is a small project run by one maintainer, so fixes are best-effort rather than on a guaranteed clock, but real issues are taken seriously and a fix or mitigation will be worked out. Once it is resolved you are welcome to be credited, or to stay anonymous.

## Scope

In scope:

- Anything that exposes a saved password, key passphrase, or the master password - in memory longer than needed, in a log, in a crash report, on the clipboard, or on disk unencrypted.
- Weaknesses in how the database is encrypted or unlocked.
- Server identity checks that can be bypassed: SSH host keys, RDP certificates, and (once built) VNC certificates.
- A crafted server response, clipboard transfer, or imported file that reads or writes outside its lane, runs code, or crashes Converge in a way that loses data.

Out of scope:

- The absence of code signing on the binaries (a known, deliberate state for early releases).
- VNC traffic being unencrypted today. VNC uses the classic VNC password until VeNCrypt support is built; the manual says so.
- Older TLS on Linux: Converge lowers OpenSSL's security level so it can reach older Windows Remote Desktop servers. This is a known trade-off, not a vulnerability.
- Issues in the remote servers themselves, or in the libraries Converge uses (report those upstream - though a heads-up here is welcome).

## Supported versions

Fixes land on the latest release; there is no back-porting to older versions. Update to the newest build before reporting.
