![Frame Shift preview](FrameShift/Assets/app-preview.png)

# Frame Shift v1.4.0

[![Tests](https://github.com/lunf/frameshift/actions/workflows/tests.yml/badge.svg?branch=main)](https://github.com/lunf/frameshift/actions/workflows/tests.yml)

A lightweight Windows tray app that updates your desktop wallpaper with photos from the Unsplash API.

## 🚀 Get started

**📥 Install it:** run `FrameShift-v1.4.0-Setup.exe`. It installs for your Windows account without administrator rights, includes .NET, and adds a Start menu shortcut and an uninstaller. See [Build the installer](#-build-the-installer) to create it.

**▶️ Run a release:** extract a ZIP and open `FrameShift.exe`:

- **Standalone — .NET included:** runs without installing .NET.
- **Small — requires .NET 10:** install the [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) first.

Release files are in `artifacts/releases` and include `v1.4.0` in their names.

**💻 Run from source:** install the .NET 10 SDK, open a terminal in the project folder, and run:

```powershell
dotnet run --project FrameShift/FrameShift.csproj -c Release
```

Look for the **green ring** in the Windows tray, including the hidden icons (`^`). The app has no main window. Exit the running app before rebuilding or starting another copy.

## 🖼️ Choose your photos

### 📁 Local folder — no key needed

Right-click the ring and choose **Photo source → Local photo folder…**. Supports JPG, PNG, and BMP images in that folder, without changing the originals.

**Change topic…** filters filenames. Separate several topics with commas to use one at random each time. Leave it empty to use all photos. Subfolders are not included.

### 🌄 Unsplash

Open **Settings → Configure API…**, enter your key, and select **Save key**. Windows Credential Manager remembers it after app restarts and reboots.

You can also create `.env.local` in the project folder when running from source, or beside `FrameShift.exe` for a release:

```dotenv
UNSPLASH_ACCESS_KEY=your-access-key
```

An existing file or `UNSPLASH_ACCESS_KEY` environment value is imported automatically on the first launch without a saved key. Saved keys take priority after that; use **Configure API…** to replace one. Keys are saved per Windows account on this computer, never in `settings.json` or the executable.

Use `.env.local.example` as a template if needed. Keep `.env.local` private; it is excluded from Git and is not copied into releases.

Choose **Photo source → Unsplash** to use it. Unsplash's [API guidelines](https://help.unsplash.com/en/articles/2511245-unsplash-api-guidelines) exclude wallpaper apps; this integration requires separate authorization.

## 🔎 Several topics

Separate topics with commas in **Change topic…**, such as `mountains, sea, city lights`. Each wallpaper change picks one at random. Topics without photos are skipped. Monitors showing different pictures get different topics when there are enough.

## 🖥️ Multiple monitors

Each monitor gets its own picture, sized to fit it. Portrait monitors get portrait photos from Unsplash. All monitors change together, and a monitor you connect later gets its own picture within a few seconds.

To use one picture everywhere, choose **Settings → Multiple monitors → Same picture on all**.

Each picture uses two Unsplash API requests, so three monitors use six per change. Demo keys allow 50 requests per hour. Local folders have no limit.

**Photo source** lists the photo credit for each monitor, numbered from left to right.

## 🖱️ Tray controls

| Action | What it does |
|---|---|
| 🔄 Left-click the ring | Change wallpaper |
| ☰ Right-click the ring | Open the menu |
| 🔎 Change topic… | Choose one or more subjects or local filename filters, separated by commas |
| 🖼️ Photo source | Choose a source; open photo and photographer links |
| 🔑 Settings → Configure API… | Save your API key for future launches |
| ⏱️ Settings → Refresh interval | Choose manual, 15/30 minutes, 1/3/6 hours, or daily |
| 🖥️ Settings → Multiple monitors | Different picture on each (default), or the same picture on all |
| 🪟 Settings → Start with Windows | Enable or disable launch at login |
| ⏻ Exit | Close the app |

- ⏱️ Changes every **hour** by default. Manual-only mode changes at launch and on click.
- 🟢 The ring animates while loading.
- 📶 Temporary network failures retry automatically. Failed requests keep your current wallpaper.

💾 Settings and the last **10 wallpapers** are stored in `%LOCALAPPDATA%\FrameShift`.

## 📦 Build a release

```powershell
.\tools\publish-release.ps1
```

Each run removes old build folders under `artifacts`, refreshes `artifacts/releases`, and creates the current **Standalone** and **Small** ZIPs. Temporary build files are removed afterward. Folders containing a running app, the Windows startup executable, or a private key file are kept.

Run the installed app from a permanent folder outside `artifacts` so its old build folders can be cleaned too. ZIPs contain only the executable and an empty key template.

If NuGet is unavailable, add `-Offline` to use already-cached dependencies.

Keep the extracted executable in a permanent folder before enabling **Start with Windows**. Enable it again if you move the app.

## 💿 Build the installer

Install [Inno Setup](https://jrsoftware.org/isdl.php) 6.3 or later (`winget install JRSoftware.InnoSetup`), then run:

```powershell
.\tools\build-installer.ps1
```

This creates `artifacts/installer/FrameShift-v1.4.0-Setup.exe`. After a successful build, installers for other versions are removed from that folder. Copy an installer elsewhere to keep it, because `publish-release.ps1` also clears old folders under `artifacts`. The installer contains only the app, never your API key.

To update, exit Frame Shift and run the newer installer. If **Start with Windows** is already on, the installer offers to keep it on for the installed copy. Uninstalling keeps your settings, saved wallpapers, and API key.

## ✅ Run checks

```powershell
dotnet run --project FrameShift.Tests/FrameShift.Tests.csproj -c Release
dotnet run --project FrameShift.Windows.Tests/FrameShift.Windows.Tests.csproj -c Release
```

GitHub runs the build and both sets of checks on Windows for every push and pull request.

Checks use fake network responses and do not change your wallpaper or startup registration. The Windows credential check creates and removes a temporary dummy credential without touching your real API key. See [PRODUCT_PLAN.md](PRODUCT_PLAN.md) for the product plan.

## 📄 License

Frame Shift is available under the [MIT License](LICENSE). Photos keep their own licenses.
