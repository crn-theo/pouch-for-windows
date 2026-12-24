# Contributing

Thank you for looking. For anything larger than a small fix, open an issue first: Pouch stays small on purpose, and it would be a pity to refuse work already done.

What does not change: one file, no dependency, no connection to the internet, nothing done to the user's files that they did not ask for.

## Build and test

Windows 11 and PowerShell 7, nothing else. If you took the ZIP of GitHub instead of a clone, first run `Unblock-File build.ps1`.

```powershell
pwsh -File build.ps1        # Pouch.exe
pwsh -File build.ps1 -Test  # builds and runs the unit tests, under a minute
```

Two more sets run on an invisible desktop and leave your clipboard alone. GitHub does not run them, so please do before a pull request that touches a window, a drag or the taskbar.

```powershell
$t = "$env:TEMP\pouch-tests\PouchTests.exe"
& $t hands                # clicks, drags and keys on the real windows, about two minutes
& $t hands "Pulled|Pin"   # only those whose name holds one of these
& $t live .\Pouch.exe     # the real program in a stand-in taskbar
```

Do not drag anything yourself while `hands` runs: Windows allows one drag at a time.

## Style

Read the files around yours and write like them: short plain names, dense modern C#, comments that say why. A defect that is fixed gets a check that fails without the fix.

## A release

Change the version in `src/Assembly.cs`, the only place where it is written, and add a chapter to `CHANGELOG.md`. Then push the tag: `v1.0.0` for version 1.0.0. GitHub builds `Pouch.exe`, runs the unit tests and prepares a draft of the release with the file, its SHA-256 and the notes. Try that file, then publish the draft by hand.

Before the repository is public, turn on **Private vulnerability reporting** in its settings, under Security. `SECURITY.md` and `CODE_OF_CONDUCT.md` send people to a button that is not there without it.
