# Pouch

Your latest screenshots and downloads, one gesture away in the Windows 11 taskbar.

<a href="assets/pouch-small.mp4"><picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/hero-dark.png">
  <img alt="Pouch: a wall of the latest screenshots and files above the taskbar" src="assets/hero-light.png">
</picture></a>

**[Download Pouch.exe](https://github.com/crn-theo/pouch-for-windows/releases/latest/download/Pouch.exe)** (Windows 11, less than a megabyte, no installer) &nbsp;·&nbsp; [Watch the film](assets/pouch-small.mp4) (42 seconds)

- **Rest the pointer on the pocket in the taskbar:** the latest file comes out, ready to drag into any app. Click, or press `Win+Alt+V`, and all of them are there.
- **Take a screenshot, press `Ctrl+V` in a terminal:** you get its path. Made for Claude Code and everything else that wants a file name.
- **Draw a box around what matters:** the marked picture is copied as you let go, so that nobody has to guess what you mean.
- **Type a word you remember seeing:** Pouch finds it inside screenshots, PDFs and documents.

It never connects to the internet. No account, no telemetry, no update check.

## Install

1. Download `Pouch.exe`, put it where you want to keep it, and run it. It asks three small questions, each with a good answer already: `Enter` three times is enough. Before **Start**, nothing is saved and none of your folders is looked at.
2. Windows will probably warn you, because the program is not signed: "Windows protected your PC". Choose **More info**, then **Run anyway**. Some computers, those of companies and those with Smart App Control turned on, do not offer that choice: Pouch cannot run there for now.
3. To be sure that you have the file of the release, compare its SHA-256 with the one on the [release page](https://github.com/crn-theo/pouch-for-windows/releases/latest):

```powershell
Get-FileHash .\Pouch.exe
```

**Update:** run the newer `Pouch.exe`. It asks the older one to quit and takes its place, with your list and your settings. Settings shows the version.

**Remove:** turn off **Open at login** in Settings, right-click the pocket, **Quit**, then delete `Pouch.exe` and the folder `%LOCALAPPDATA%\Pouch`. Your saved screenshots are separate, in `%USERPROFILE%\Pouch`: delete them only if you no longer want them.

## Gestures

| | |
|---|---|
| Rest on the pocket | the latest file comes out as a card |
| Click it, or `Win+Alt+V` | open the panel |
| Drag from it | drop the latest file anywhere |
| Drop files on it | keep them at hand |
| Small square on a card, or `Ctrl+M` | draw a box around what matters |
| Middle click, right click | copy the latest path, menu and settings |
| In the panel: click, `Enter`, `Shift+Enter` | copy, paste, paste the path |
| Type | search by name, by day (`yesterday`, `15 dec`) or by the words inside |
| `Space`, `Ctrl+T`, `Ctrl+P`, `Del` | large preview, copy the text, pin, remove from the list |

A new screenshot floats above the taskbar for a few seconds: drag it, copy it, or let it go home. Several in a row pile up, and one drag takes them all. With several screens, each taskbar has its pocket, and Pouch answers on the screen where you are. [Every gesture and key](docs/guide.md).

## What it does with your files

- **It never moves, changes or deletes them on its own.** Removing from the list leaves the file where it is. The one exception is **Move to Recycle Bin**, when you choose it in the menu of an item.
- It reads what is inside them on your computer, with the tools of Windows: new ones a few seconds after they arrive, older ones while the computer is plugged in and nobody uses it. The words stay in memory until you quit: they are not saved, and nothing is sent anywhere.
- It watches your screenshots and your Downloads folder. You can turn each off, or add folders, in Settings.
- A screenshot that only goes to the clipboard is saved as PNG in `%USERPROFILE%\Pouch`, outside OneDrive, until you delete it. So is a picture on which you marked a spot, as a new file: the original stays as it was. Content that a password manager marks as private is ignored.
- Settings, the list and a small log without file names live in `%LOCALAPPDATA%\Pouch`.

## Known limits

- Windows 11 only. In English only, though it finds words in the languages your Windows can read.
- Text read from a picture can hold a mistake, above all in very small print. Check a code before you rely on it.
- `Ctrl+V` gives a path in stand-alone terminals (Windows Terminal, Git Bash and others) and where an app asks for a file. In the terminal of VS Code it works as usual. In a WSL tab, use **Copy WSL path** in the menu.
- The pocket and the panel are visible when you share your whole screen. **Show in the taskbar** in Settings, More, hides the pocket.
- It takes 25 MB of memory when it starts and about 50 after a busy day. A second Pouch shows in Task Manager while it reads a file.

More in [the guide](docs/guide.md#good-to-know).

## Build

[![build](https://github.com/crn-theo/pouch-for-windows/actions/workflows/build.yml/badge.svg)](https://github.com/crn-theo/pouch-for-windows/actions/workflows/build.yml)

It needs only Windows 11 and [PowerShell 7](https://aka.ms/powershell), which brings the compiler. Nothing is downloaded.

```powershell
pwsh -File build.ps1        # Pouch.exe
pwsh -File build.ps1 -Test  # unit tests
```

The same sources give the same bytes, in any folder, as long as the compiler is the same one. The last line of the build says which it was, and each release names its own, so you can check that a release was made from these sources. [CONTRIBUTING.md](CONTRIBUTING.md) tells how the other tests run.

## Licence

[MIT](LICENSE). The lettering is [Inter](https://rsms.me/inter/), under the [SIL Open Font License](assets/fonts/OFL.txt).
