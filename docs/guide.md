# The guide

Everything Pouch answers to, and what is good to know. Start with the [README](../README.md).

## Gestures

| On the pocket | |
|---|---|
| Rest on it | the latest file comes out as a card (Settings can show all files instead, or nothing) |
| Click | open the panel |
| Drag | drop the latest file anywhere |
| Drop files on it | keep them at hand |
| Middle click | copy the path of the latest file |
| Right click | open, copy the latest path, open the screenshots folder, pause for an hour, settings, quit |

| On a card | |
|---|---|
| Drag | drop anywhere, all of them when several piled up, the oldest first |
| Click | copy |
| Small square | mark a spot: the picture opens large, draw a box around what matters |
| Number on a pile | keep only the last one |
| Pin | keep the card on screen |
| Right click | the same menu as in the panel |

| In the panel | |
|---|---|
| Click | copy and return to your app (once something is picked, a click picks) |
| Drag | drop anywhere |
| Rest on an item | large preview: the picture, the first page of a PDF, the first lines of a document |
| Round button on an item, or `Ctrl`+click | pick several, pasted in the order you picked them |
| `Shift`+click, `Ctrl+A` | pick a whole stretch, pasted from the oldest to the newest |
| Type | search by name (`invoice pdf`, `screenshot`), by day, in English (`yesterday`, `15 dec`), or by the words inside, from three letters on |
| Arrows | move, with `Shift` to pick several |
| `Enter` | paste into the app you were using |
| `Shift+Enter` | paste the path instead |
| `Ctrl+C`, `Ctrl+Shift+C`, `Ctrl+T` | copy, copy the path, copy the text |
| `Ctrl+M` | mark a spot on the picture you point at |
| `Space` | the same preview, as large as the screen allows (empty search, or after an arrow) |
| `Tab` | screenshots, files, everything |
| `Ctrl+P` | pin next to the newest |
| `Del`, then `Ctrl+Z` | remove from the list what you point at or picked, undo (empty search) |

| While marking a spot | |
|---|---|
| Drag | a box; the marked picture is copied when you let go. From the second box on, they are numbered |
| `Ctrl+Z` | take the last box back |
| `Ctrl+C`, `Ctrl+Shift+C` | copy again, copy the path |
| `Tab` | go to the buttons, `Enter` presses the one it is on |
| `Esc`, `Enter`, or a press outside | close |

The original is never touched. The marked picture is a new file, `<name>-marked.png`, at full size, in the folder for screenshots. Take every box back and that file is gone again.

## Several screens

- Every taskbar has its own pocket. Each one shows the same latest file, and what you open from a pocket opens above it. Pockets follow the Windows setting that shows the taskbar on all screens, and come and go as screens are plugged in or out.
- A new file floats on the screen where the pointer is. The shortcut opens the panel on the screen of the window in front.
- While a film or a game fills a screen, no card appears there, and you are told how many files came once it is over. The other screens go on as usual. When the computer is locked or a presentation is on, Pouch says nothing anywhere.

## Paths and terminals

- Take a screenshot, go to Windows Terminal or another stand-alone terminal, press `Ctrl+V`: you get its path. In Git Bash the key for pasting is `Shift+Insert`. The same goes for a window that asks you to choose a file. Elsewhere, VS Code's terminal included, `Ctrl+V` works as usual.
- Where an app asks you to choose a file, `Enter` in the panel writes the path in the box for its name. Pouch never presses Open for you.
- In a WSL tab, `Ctrl+V` gives Windows paths. Right-click the item in the panel and choose **Copy WSL path** instead.

## VS Code

- VS Code normally asks you to hold `Shift` to drop a file on a panel like the one of Claude. Pouch does it for you.
- Over VS Code and the editors made from it, a picture or a PDF goes to the panel under the pointer. With a text file, rest there for a moment before letting go, otherwise the editor opens it. Over an open file, the same drop writes the path in it. Hold `Ctrl` and Pouch stays out of it.

## Where screenshots go

- Screenshots that go through the clipboard, from the Snipping Tool, ShareX or others, are saved as PNG in `%USERPROFILE%\Pouch`, outside OneDrive. They stay there until you delete them. You can choose another folder in Settings, More. If that folder is on a server that does not answer, the screenshot goes to `%USERPROFILE%\Pouch` instead, and Pouch says so.
- Content marked as private, for example by a password manager, is ignored. So are spreadsheet cells and, unless you turn on **Also keep what I copy**, pictures copied from a web page.
- **Move to Recycle Bin** refuses where there is no Recycle Bin.

## Good to know

- The first time, Pouch asks three small questions: what to keep, where to show new files, and which keys open it. **Not now** closes that page without deciding anything: click the pocket to bring it back. To answer again later, choose **Set up again** in Settings, More.
- Pouch remembers the last 300 screenshots and files, plus the pinned ones. The first time, it starts with the newest ones you already have. What came to a server or a USB drive while Pouch was not running is added as soon as it can be reached.
- Text read from a picture or a PDF can hold a mistake or miss a lone sign, above all in very small print. Check a code before you rely on it. Text from documents is exact. Pictures are read in one language, the first of your Windows languages that it can read; with English alone, accents may be lost. Windows Settings, Time and language, adds others.
- New screenshots and downloads are read a few seconds after they arrive, so that a search is ready before you type. Older ones are read only while the computer is plugged in and nobody has touched it for a minute. Files on a USB drive, hidden or encrypted files, and very large ones are never read ahead: those it can read are read when you search. Files on a server are found by name and day only.
- While it reads a file or draws a PDF, a second Pouch shows in Task Manager. It gives way to your other programs and leaves a few seconds later.
- Windows announces each screenshot too, in the corner of the screen, and the card then stands beside that announcement. To keep only the card, press **Open** next to **Windows shows them too** in the Settings of Pouch: it opens the notifications page of Windows, where you turn off Snipping Tool. Pouch never changes that setting itself.
- Give a screenshot a name in Explorer and Pouch shows that name. It is still found by typing `screenshot`.
- Dragging straight out of an archive program may only give a temporary copy. Extract the file first.
- The pocket keeps its place: icons and widgets that come and go beside the clock do not push it around. When something really needs that place, it glides to the next free one, never while you are using it.
- The pocket and the panel show when you share your whole screen. To hide the pocket, turn off **Show in the taskbar** in Settings, More.
- The letters are those of Neue Haas Grotesk where Windows has it (it comes with the optional Pan-European fonts), as in the pictures of the README, and of Inter, which comes inside Pouch, everywhere else.
- Only one Pouch runs at a time. Starting it again opens the panel; starting a newer one replaces the older.
