<div align="center">

<picture>
  <source media="(prefers-reduced-motion: reduce) and (prefers-color-scheme: dark)" srcset="assets/readme/pouch-dark-still.webp">
  <source media="(prefers-reduced-motion: reduce)" srcset="assets/readme/pouch-still.webp">
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/pouch-dark.webp">
  <img src="assets/readme/pouch.webp" width="260" alt="Pouch">
</picture>

### Your clipboard holds one screenshot.<br>Pouch holds the rest.

A small pocket in the Windows 11 taskbar, with your latest screenshots and downloads.

<a href="https://github.com/crn-theo/pouch-for-windows/releases/latest/download/Pouch.exe"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/download-dark.webp"><img src="assets/readme/download.webp" height="46" alt="Download for Windows 11"></picture></a>&nbsp;&nbsp;<a href="https://crn-theo.github.io/pouch-for-windows/"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/film-dark.webp"><img src="assets/readme/film.webp" height="46" alt="Watch the film"></picture></a>

<sub>Under 1 MB &nbsp;·&nbsp; no account &nbsp;·&nbsp; fully offline &nbsp;·&nbsp; free and open source</sub>

</div>

<p align="center">
<picture>
  <source media="(prefers-reduced-motion: reduce) and (prefers-color-scheme: dark)" srcset="assets/readme/hero-dark-still.webp">
  <source media="(prefers-reduced-motion: reduce)" srcset="assets/readme/hero-still.webp">
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/hero-dark.webp">
  <img src="assets/readme/hero.webp" alt="Yesterday’s screenshot? Still there. A click on the pocket opens a wall of the latest captures and files, it glides back through the week, and a screenshot of yesterday is dragged into a conversation.">
</picture>
</p>

<p align="center">
<picture>
  <source media="(prefers-reduced-motion: reduce) and (prefers-color-scheme: dark)" srcset="assets/readme/pair-dark-still.webp">
  <source media="(prefers-reduced-motion: reduce)" srcset="assets/readme/pair-still.webp">
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/pair-dark.webp">
  <img src="assets/readme/pair.webp" alt="Pick a few, one drag takes them all. Find it by the words inside: screenshots, PDFs, documents.">
</picture>
</p>

<p align="center">
<picture>
  <source media="(prefers-reduced-motion: reduce) and (prefers-color-scheme: dark)" srcset="assets/readme/path-dark-still.webp">
  <source media="(prefers-reduced-motion: reduce)" srcset="assets/readme/path-still.webp">
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/path-dark.webp">
  <img src="assets/readme/path.webp" alt="Your terminal gets the path: Ctrl V after a screenshot, Copy path on an older one. Made for Claude Code.">
</picture>
</p>

<p align="center">
<picture>
  <source media="(prefers-reduced-motion: reduce) and (prefers-color-scheme: dark)" srcset="assets/readme/mark-dark-still.webp">
  <source media="(prefers-reduced-motion: reduce)" srcset="assets/readme/mark-still.webp">
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/mark-dark.webp">
  <img src="assets/readme/mark.webp" alt="Draw a box around what matters. The marked picture is copied as you let go.">
</picture>
</p>

<p align="center">
<picture>
  <source media="(prefers-reduced-motion: reduce) and (prefers-color-scheme: dark)" srcset="assets/readme/last-dark-still.webp">
  <source media="(prefers-reduced-motion: reduce)" srcset="assets/readme/last-still.webp">
  <source media="(prefers-color-scheme: dark)" srcset="assets/readme/last-dark.webp">
  <img src="assets/readme/last.webp" alt="Three questions, and it is ready. Nothing leaves your computer: no account, no telemetry, no update check.">
</picture>
</p>

## Install

1. **[Download `Pouch.exe`](https://github.com/crn-theo/pouch-for-windows/releases/latest/download/Pouch.exe)**, put it where you want to keep it, and run it. There is no installer.
2. Windows says that it protected your PC, because the program is not signed. Choose **More info**, then **Run anyway**.
3. Answer three small questions, or press `Enter` three times. Before **Start**, nothing is saved and none of your folders is looked at.

<details>
<summary><b>Windows does not offer "Run anyway"</b></summary>
<br>

Some company computers, and those with Smart App Control turned on, only run signed programs. Pouch cannot run there for now.

</details>

<details>
<summary><b>Make sure that you have the real file</b></summary>
<br>

Compare its SHA-256 with the one on the [release page](https://github.com/crn-theo/pouch-for-windows/releases/latest):

```powershell
Get-FileHash .\Pouch.exe
```

GitHub also signs where the file was made: from these sources, by the public build of this repository. With [GitHub CLI](https://cli.github.com), check it yourself:

```powershell
gh attestation verify Pouch.exe --repo crn-theo/pouch-for-windows
```

</details>

<details>
<summary><b>Update it, or remove it</b></summary>
<br>

**Update:** run the newer `Pouch.exe`. It asks the older one to quit and takes its place, with your list and your settings. Settings shows the version.

**Remove:** turn off **Open at login** in Settings, right-click the pocket, **Quit Pouch**, then delete `Pouch.exe` and the folder `%LOCALAPPDATA%\Pouch`. Your saved screenshots are separate, in `%USERPROFILE%\Pouch`: delete them only if you no longer want them.

</details>

## Gestures

| Gesture | What happens |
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

## Your files stay yours

- **It never moves, changes or deletes them on its own.** Removing from the list leaves the file where it is. The one exception is **Move to Recycle Bin**, when you choose it in the menu of an item. (A marked picture is a file that Pouch made itself: it goes when you take back every box.)
- **What is inside them is read on your computer,** with the tools of Windows: new ones a few seconds after they arrive, older ones while the computer is plugged in and nobody uses it. The words stay in memory until you quit. They are not saved, and nothing is sent anywhere.
- **It watches your screenshots and your Downloads folder.** You can turn each off, or add folders, in Settings.
- **A screenshot that only goes to the clipboard is saved** as PNG in `%USERPROFILE%\Pouch`, outside OneDrive, until you delete it. So is a picture on which you marked a spot, as a new file: the original stays as it was. Content that a password manager marks as private is ignored.

Settings, the list and a small log without file names live in `%LOCALAPPDATA%\Pouch`.

<details>
<summary><b>Everything it asks of Windows, and why</b></summary>
<br>

No administrator rights, no service, no driver. This is all of it:

- **The clipboard.** Windows tells Pouch when it changes: that is how a screenshot is noticed. While it still holds that screenshot, or what you copied in Pouch, and a terminal comes to the front, Pouch writes it again with the file beside the picture, so that pasting gives its path. A window that asks for a file gets the path alone, and the picture is back when you leave it. **Paste as a path in terminals** in Settings turns this off.
- **The keyboard.** Windows tells Pouch about its one shortcut, and nothing else you type. The whole keyboard is listened to only while you record a new shortcut, for 12 seconds at most. Pouch presses keys in one case: you chose an item with `Enter` in the panel, and it pastes for you in the app you came from.
- **The taskbar.** The pocket is a small window inside it. Nothing is loaded into Explorer, and nothing else of it is changed.
- **The start of Windows.** One entry in your own list of startup apps, only while **Open at login** is on.
- **The network.** Pouch opens no connection of its own; a file kept on a server is reached through Windows, as in Explorer. The code uses one thing from `System.Net`, `WebUtility`, which turns `&amp;` into `&`: search the sources for it. A firewall rule that blocks `Pouch.exe` changes nothing.

</details>

<details>
<summary><b>Known limits</b></summary>
<br>

- Windows 11 only, and in English only. It reads pictures in one language, the first of your Windows languages that it knows.
- Text read from a picture can hold a mistake, above all in very small print. Check a code before you rely on it.
- Pasting gives a path in stand-alone terminals (`Ctrl+V` in Windows Terminal, `Shift+Insert` in Git Bash) and where an app asks for a file. In the terminal of VS Code it works as usual. In a WSL tab, use **Copy WSL path** in the menu.
- The pocket and the panel are visible when you share your whole screen. **Show in the taskbar** in Settings, More, hides the pocket.
- It takes 25 MB of memory when it starts and about 50 after a busy day. While it reads a file, a second Pouch shows in Task Manager for a few seconds and takes up to about 350 MB.

More in [the guide](docs/guide.md#good-to-know).

</details>

<details>
<summary><b>Beside ShareX and Win+V</b></summary>
<br>

ShareX captures, edits and shares far more, and `Win+V` also remembers the text you copy. Pouch does not capture. It keeps what those tools and your browser make one gesture away, gives its path to a terminal, and finds it again by the words inside.

</details>

## Build it yourself

[![build](https://github.com/crn-theo/pouch-for-windows/actions/workflows/build.yml/badge.svg)](https://github.com/crn-theo/pouch-for-windows/actions/workflows/build.yml)

It needs only Windows 11 and [PowerShell 7](https://aka.ms/powershell), which brings the compiler, plus Git if you clone. Nothing is downloaded, and there is no dependency.

```powershell
git clone https://github.com/crn-theo/pouch-for-windows
cd REPO
pwsh -File build.ps1        # Pouch.exe
pwsh -File build.ps1 -Test  # unit tests
```

From the ZIP of GitHub instead, first run `Unblock-File build.ps1`: Windows refuses scripts that come from the internet.

The same sources give the same bytes, in any folder, as long as the compiler is the same one. The last line of the build says which it was, and each release names its own, so you can check that a release was made from these sources. [CONTRIBUTING.md](CONTRIBUTING.md) tells how the other tests run.

## Licence

[MIT](LICENSE). The lettering is [Inter](https://rsms.me/inter/), under the [SIL Open Font License](assets/fonts/OFL.txt).
