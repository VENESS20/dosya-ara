# DosyaAra

**English** | [Türkçe](README.tr.md)

Instant file search for Windows. It indexes the file names on your computer once, then shows results as you type. It can also search **inside** your files.

![DosyaAra main window](docs/ekran.png)

- **No administrator rights** and no background service to install.
- **No internet connection** and no data collection.
- **Never changes your files;** it only reads them.
- Pauses background work while a game or full-screen app is running.

The name means "file search" in Turkish. The app's interface is in Turkish only for now.

## Speed

Measured on a real index of 2,354,858 files and folders (i7-13700H):

| Search | Time |
|---|---:|
| Typical name search (`rapor`, `chrome`, `ext:pdf`) | 12–17 ms |
| `*.txt` (81,606 results) | 33 ms |
| Single letter `a` (1,469,383 results) | 83 ms |
| `yol:Desktop` (718,245 results) | 213 ms |

Times cover preparing the result list, not drawing it on screen.

Method and more results: [docs/TEKNIK.md](docs/TEKNIK.md) (in Turkish).

## Installation

You need Windows 10/11 and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
git clone https://github.com/VENESS20/dosya-ara.git
cd dosya-ara
dotnet build DosyaAra.App -c Release
.\DosyaAra.App\bin\Release\net8.0-windows\DosyaAra.App.exe
```

The first start scans all local drives; you can use the window while it runs. Scanning 2.4 million files and folders took between one and two and a half minutes on the computer above; a slower or busier disk takes longer. The index is saved to disk, so it is ready right away on later starts.

## Usage

| Key | Action |
|---|---|
| `Ctrl+Alt+Space` | Show or hide the window (can be changed in settings) |
| `Enter` | Open the selected file |
| `Ctrl+Enter` | Show it in File Explorer |
| `Ctrl+C` | Copy the path |

Closing the window keeps the app running in the system tray. To quit completely, choose **Çıkış** (Exit) from the tray menu.

### Search syntax

Terms separated by spaces must all match. Upper and lower case are treated the same, and so are the Turkish letters `I/İ/ı/i`. The keywords are Turkish.

| Type | Finds |
|---|---|
| `report 2026` | Names containing both |
| `"annual report"` | The exact phrase, including the space |
| `report !draft` | Names without `draft` |
| `*.pdf` | Wildcards: `*` and `?` |
| `ext:jpg;png` | By extension |
| `size:>10mb`, `size:1kb..5mb` | By size |
| `dm:bugun`, `dm:son7gun`, `dm:2026-01-01..2026-06-30` | By modified date: today, last 7 days, a range |
| `klasor:project`, `dosya:project` | Folders only, or files only |
| `yol:Documents`, `C:\Projects` | Anywhere in the full path |
| `regex:^report.*[.]txt$` | Regular expression |

### Searching inside files

The **İçerik** (Content) mode searches text files in the folders you choose, using plain text or regex. To search inside files you found in the **Ad** (Name) mode, use **Seçilenlerin içinde ara** (search in selected) or **Tüm bulunanların içinde ara** (search in all results).

## Limits

- Network drives, symbolic links, and folders you cannot access are not indexed.
- `$Recycle.Bin`, `System Volume Information`, and `Windows\WinSxS` are excluded by default.
- Because it does not ask for administrator rights, it cannot read the NTFS file table directly. The first scan therefore takes longer than in tools like Everything.
- Content search reads UTF-8 and UTF-16 text. It does not look inside Office or PDF files.
- For safety, executable files such as `.exe`, `.bat`, `.ps1`, and `.lnk` cannot be opened from the app. You can still show them in File Explorer.

## Development

```powershell
. ./build-env.ps1
dotnet build -c Release
dotnet test -c Release
```

`DosyaAra.Core` is the index and search engine and uses no external packages. `DosyaAra.App` is the WPF interface, `DosyaAra.Tests` holds the tests, and `DosyaAra.Benchmarks` measures speed. Design notes are in [SPEC-V2](docs/SPEC-V2.md) and [PLAN](docs/PLAN.md) (in Turkish).

## License

[MIT](LICENSE)
