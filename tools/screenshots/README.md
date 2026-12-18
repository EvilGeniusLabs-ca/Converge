# Screenshots

Renders every Converge window offscreen with Avalonia's headless mode, in dark and light, with made-up data. Used for the UX audit (Documentation/Internal/ux-audit-2026-12-18.md) and for the manual's screenshots (light versions). Not part of Converge.slnx or any release.

Run from the repository root:

```
dotnet run --project tools/screenshots -- <output folder> <work folder>
```

The output folder gets one PNG per window and theme (`01-create-master-password-light.png` and so on). The work folder holds a throwaway encrypted database with invented connections; delete it afterwards. Nothing touches `.dev/` or a real database.

Limits: headless mode draws no title bars; what shows inside a session tab is a stand-in; dialogs are clamped to their minimum sizes. The Confirm, Notice and System keys boxes are built in code in `DialogService`, which needs a desktop lifetime, so `Program.cs` carries a copy of that code: when `DialogService` changes those boxes, change the copy too.

Screens 21 to 23 are for the manual: Settings as on a Mac (with the Keyboard section), the System keys notice, and the first-connection question for an SSH server.

When an interface the harness fakes changes (`IDialogService`, `IKeyboardSettings` and the rest), update the fakes at the end of `Program.cs`.
