<div align="center">

<img src="src/IpodMediaGrabber/Assets/icon.png" width="128" alt="iPod Media Grabber icon" />

# ✦ iPod Media Grabber ✦

**Paste a link and get a clean, fully tagged MP3. Log in to your audiobook library and get a DRM-free M4B.**<br/>
*For your phone, car stereo, USB stick, MP3 player… or that iPod Classic you never stopped loving.*

<sub>✧･ﾟ: *✧･ﾟ:* &nbsp; glossy buttons · glass panels · aqua blue · 320 kbps &nbsp; *:･ﾟ✧*:･ﾟ✧</sub>

[![Windows](https://img.shields.io/badge/Windows-x64%20%7C%20ARM64-00b4ff?style=for-the-badge&logo=windows&logoColor=white)](#-get-it)
[![macOS](https://img.shields.io/badge/macOS-Apple%20Silicon%20%7C%20Intel-7fd3ff?style=for-the-badge&logo=apple&logoColor=white)](#-get-it)
[![Linux](https://img.shields.io/badge/Linux-x64%20%7C%20ARM64-3ad0c9?style=for-the-badge&logo=linux&logoColor=white)](#-get-it)
<br/>
[![CI](https://github.com/ithalosena/ipod-media-grabber/actions/workflows/ci.yml/badge.svg)](https://github.com/ithalosena/ipod-media-grabber/actions/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Avalonia 12](https://img.shields.io/badge/Avalonia-12-8b44ac?style=flat-square)](https://avaloniaui.net/)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-9be15d?style=flat-square)](LICENSE)
![MP3 320k](https://img.shields.io/badge/MP3-320%20kbps-00c3ff?style=flat-square)
![Best viewed](https://img.shields.io/badge/best%20viewed%20at-1024×768-c0c0c0?style=flat-square)

**English** · [Português (Brasil)](README.pt-BR.md)

<br/>

<img src="docs/screenshot-dark.png" width="760" alt="iPod Media Grabber, dark theme" />

</div>

---

## ✦ What it does

Two tabs, one queue:

| | |
|---|---|
| 🎵 **Music** | Paste a **YouTube / YouTube Music** link (a song, an album, a playlist or a whole **artist page**) and get **MP3 320 kbps** with proper tags: title, artist, album, album artist, track number, year and a **square cover**. Works in any player: phones, cars, Winamp, foobar2000, VLC, MusicBee, Plex, iTunes/Apple Music, iPods, cheap USB-stick MP3 players… |
| 📚 **Audiobook** | Log in to **your own Audible account**, pick books from your library and the app downloads them and **removes the DRM inside the app** → **M4B** with chapters, cover, author, narrator, series and the *audiobook* flag. |

Everything runs through a single **job queue**: per-phase colored progress bars, real cover thumbnails, cancel anytime, **Open folder** when it's done, plus a collapsible log at the bottom.

> 🌐 The interface is currently in **Portuguese (pt-BR)**. It's simple enough to use without knowing the language, and this README explains every button.

> ⚖️ Only use it with content you have the right to download: audiobooks you bought, and videos whose download is allowed. DRM removal is for personal backup copies, so check the law in your country.

---

## ✦ Contents

[What it does](#-what-it-does) · [Features](#-features) · [Get it](#-get-it) · [Build from source](#-build-from-source) · [How to use](#-how-to-use) · [App data](#-where-your-data-lives) · [External tools](#-external-tools-yt-dlp-ffmpeg-deno) · [Troubleshooting](#-troubleshooting) · [Security](#-security) · [Under the hood](#-under-the-hood) · [License & credits](#-license--credits)

---

## ✦ Features

### 🎵 Music: YouTube / YouTube Music → MP3

| | |
|---|---|
| **Input** | One URL box; paste several links separated by spaces or new lines. Song, video, album, playlist or artist: the app **detects which one** before downloading. |
| **Output** | MP3 CBR **320 kbps**, ID3v2.3 tags (the version every player and car stereo can read). |
| **Clean titles** | `(Official Video)`, `(Lyric Video)`, `"quotes"` and `Label presents:` prefixes are stripped. `Artist - Topic` channels become `Artist`. |
| **One album = one album** | Every track gets the same **album artist**, so features like `Artist, Guest` don't split an album into ten in your library. Mixed-artist playlists become a compilation (`Various Artists` + compilation flag). |
| **Covers** | Albums get the **official album art** on every track. Single videos get their thumbnail **cropped to a square** (no more letterboxed 16:9 art). |
| **Playlists** | A playlist link also creates an `.m3u8` file in playlist order, which you can open in VLC, foobar2000, Winamp, MusicBee or iTunes (*File → Library → Import Playlist…*). |
| **Discography** | Paste an **artist page** (`youtube.com/@artist`, `music.youtube.com/channel/UC…`) and a picker opens with every release (cover, Album / EP / Single, track count). Tick what you want. Singles already included in an album start unticked. Files go to `<output>/<Artist>/<Album>/…`. |
| **Resilient** | 2 downloads in parallel while the previous one converts; flaky tracks are retried automatically; one failed track doesn't kill the whole album. |
| **Cookies** (optional) | Use your browser's login (Firefox / Chrome / Edge) for age-gated, private or Premium-only content. Off by default. |

<details>
<summary>Folder layout</summary>

```
<output>/<Song title>.mp3                                 single song
<output>/<Playlist>/<nn> - <title>.mp3  + <Playlist>.m3u8 playlist
<output>/<Album>/<nn> - <title>.mp3                       album
<output>/<Artist>/<Album>/<nn> - <title>.mp3              discography
<output>/Audiolivros/<Author>/<Title>.m4b                 audiobook
```

A link to a song opened *inside* a playlist (`watch?v=…&list=…`) downloads just that song. Use the `…/playlist?list=…` link to get the whole playlist.
</details>

### 📚 Audiobook: Audible → M4B

| Step | How |
|---|---|
| **Login** | The official Amazon login page opens in **your browser**, so password, 2FA/OTP, email approval and captcha all happen there. You paste the final URL back and the app registers a "device" on your account (the same way Libation does). Your password is never seen or stored. |
| **Library** | Your whole library with search by title / author / narrator / series and multi-select. |
| **Download** | Requests the license from Audible and downloads the AAXC/AAX file. |
| **DRM** | Removed **in memory, inside the app** with AAXClean using the license key/IV. No external tools. |
| **Output** | Lossless **M4B**: the original AAC with no re-encoding, chapters kept, high-res cover, author, narrator, series, year, publisher, description, genre `Audiobook` and `stik = 2`, so players file it under *Audiobooks*. Fast-start index. |

<div align="center">
<img src="docs/screenshot-light.png" width="620" alt="iPod Media Grabber, light theme" /><br/>
<sub>☀️ Light theme too, a bit like a 2007 desktop.</sub>
</div>

---

## ✦ Get it

Builds are **self-contained single files**, so you don't need to install .NET. yt-dlp, ffmpeg and deno are downloaded automatically the first time you use the Music tab.

👉 Grab the build for your system on the **[Releases](../../releases/latest)** page, or [build it yourself](#-build-from-source).

<details>
<summary>🪟 <b>Windows</b></summary>

1. Use `win-x64` for most PCs or `win-arm64` for Snapdragon/ARM.
2. Run `ipod-media-grabber.exe`.
3. If SmartScreen says *"Windows protected your PC"*, click **More info → Run anyway**. The exe isn't code-signed (yet).
</details>

<details>
<summary>🍎 <b>macOS</b></summary>

1. Use `osx-arm64` (Apple Silicon M1/M2/M3/M4…) or `osx-x64` (Intel). Drag **`iPod Media Grabber.app`** to *Applications*.
2. Gatekeeper blocks unsigned apps the first time: right-click → **Open** → **Open**, or:
   ```bash
   xattr -dr com.apple.quarantine "/Applications/iPod Media Grabber.app"
   ```
3. If macOS says the app "is damaged" or it closes right away (Apple Silicon requires a signature), sign it ad-hoc:
   ```bash
   codesign --force --deep --sign - "/Applications/iPod Media Grabber.app"
   ```
   (`build/publish.sh` already does this when run on a Mac.)
</details>

<details>
<summary>🐧 <b>Linux</b></summary>

1. Use `linux-x64` or `linux-arm64`.
2. Make it executable and run it:
   ```bash
   chmod +x ipod-media-grabber
   ./ipod-media-grabber
   ```
3. System libraries (usually already present on desktops): `libfontconfig1 libice6 libsm6 libx11-6 xdg-utils`.
   ```bash
   sudo apt install libfontconfig1 libice6 libsm6 libx11-6 xdg-utils
   ```
   On Wayland it runs through XWayland.
</details>

---

## ✦ Build from source

You need the **.NET 10 SDK** ([download](https://dotnet.microsoft.com/download)). Any OS can build for every OS (cross-publish).

```bash
# run in dev mode
dotnet run --project src/IpodMediaGrabber

# run the tests (offline, no downloads)
dotnet test

# publish every target to ./dist/<rid>
pwsh ./build/publish.ps1        # Windows (PowerShell 7) or any OS with pwsh
./build/publish.sh              # macOS / Linux (bash)

# or just a few
./build/publish.sh osx-arm64 linux-x64
```

<details>
<summary>Plain <code>dotnet publish</code> commands</summary>

| Target | Command |
|---|---|
| Windows x64 | `dotnet publish src/IpodMediaGrabber -c Release -r win-x64 -o dist/win-x64` |
| Windows ARM64 | `dotnet publish src/IpodMediaGrabber -c Release -r win-arm64 -o dist/win-arm64` |
| macOS Apple Silicon | `dotnet publish src/IpodMediaGrabber -c Release -r osx-arm64 -o dist/osx-arm64` |
| macOS Intel | `dotnet publish src/IpodMediaGrabber -c Release -r osx-x64 -o dist/osx-x64` |
| Linux x64 | `dotnet publish src/IpodMediaGrabber -c Release -r linux-x64 -o dist/linux-x64` |
| Linux ARM64 | `dotnet publish src/IpodMediaGrabber -c Release -r linux-arm64 -o dist/linux-arm64` |

Passing `-r` already makes it *self-contained* + *single-file* (see the `.csproj`). These commands don't assemble the macOS `.app` bundle; the scripts do.
</details>

> **Why .NET 10?** AudibleApi only ships for `net10.0` since its 10.x series; the last `net8.0` version is older than Audible's recent license/registration changes. Also, .NET 10 is LTS until 2028.

---

## ✦ How to use

<sub>UI labels are in Portuguese; the English meaning is in brackets.</sub>

1. **Pasta de saída** [output folder], at the top → *Escolher…* [choose]. It's remembered.
2. **🎵 Música** [music]: paste a link → *Adicionar à fila* [add to queue] (or press Enter). Watch the queue; when it's done hit *Abrir pasta* [open folder].
   - Artist link? A window opens: tick the releases → *Baixar selecionados* [download selected].
   - Content that needs a login: *Opções avançadas* [advanced] → *Usar cookies do navegador* [use browser cookies] and pick the browser where you're signed in to YouTube.
   - If YouTube starts refusing downloads: ⚙️ → *Atualizar yt-dlp* [update yt-dlp].
3. **📚 Audiolivro** [audiobook]:
   1. Pick your account's **region** (`us` for audible.com, `uk`, `germany`, `brazil`…).
   2. *Entrar na Audible* [sign in] → *Abrir no navegador* [open in browser] → complete the Amazon login (including the verification code or captcha if asked).
   3. At the end the browser shows an **error / "page not found". That's expected!** Copy the **whole URL** from the address bar (it contains `/ap/maplanding` and `openid.oa2.authorization_code=`), paste it into the app → *Concluir login* [finish].
   4. Your library loads. Tick books → *Baixar selecionados* [download selected].
   - The session is saved, so next time the app reconnects by itself. *Sair* [sign out] deletes the credentials from this computer. The device stays listed under *Account → Devices* on Amazon, where you can remove it.

---

## ✦ Where your data lives

| OS | Path |
|---|---|
| Windows | `%LOCALAPPDATA%\ipod-media-grabber\` |
| macOS | `~/Library/Application Support/ipod-media-grabber/` |
| Linux | `~/.local/share/ipod-media-grabber/` (or `$XDG_DATA_HOME`) |

```
config.json              preferences (output folder, cookies, browser, Audible region, tab, theme)
audible-identity.json    registered Audible device tokens: encrypted, but treat it like a password
bin/                     yt-dlp, ffmpeg, ffprobe, deno (auto-downloaded)
cache/                   temp download/decrypt files (cleaned after each job)
logs/YYYY-MM-DD.log      daily log (same as the panel + full error details)
```

⚙️ → *Dados do app* [app data] opens this folder.

---

## ✦ External tools (yt-dlp, ffmpeg, deno)

On first use of the Music tab the app downloads, for your OS/architecture, into `bin/`:

| Tool | Source |
|---|---|
| yt-dlp | `github.com/yt-dlp/yt-dlp/releases/latest` |
| ffmpeg + ffprobe (Windows) | `github.com/yt-dlp/FFmpeg-Builds` (`win64-gpl` / `winarm64-gpl`, ~190 MB once) |
| ffmpeg + ffprobe (macOS/Linux) | `ffmpeg.martin-riedl.de` (static `amd64` / `arm64` builds) |
| deno (optional) | `github.com/denoland/deno/releases/latest`: the JS runtime yt-dlp uses to solve YouTube's challenges |

If that fails, the app falls back to copies on your `PATH` (and `/opt/homebrew/bin`, `/usr/local/bin` on macOS). Otherwise the job fails with manual install instructions: drop the executables in `bin/`, or use `winget install yt-dlp.yt-dlp Gyan.FFmpeg DenoLand.Deno` / `brew install yt-dlp ffmpeg deno` / `sudo apt install ffmpeg` + yt-dlp from GitHub.

To force a fresh download, delete the file from `bin/`.

---

## ✦ Troubleshooting

| Symptom | Fix |
|---|---|
| *"URL inválida…"* [invalid URL] | Use the full `https://…` link to a song, video, playlist or artist. |
| *"A playlist está vazia…"* [playlist is empty] | No public items. If it's private, turn on browser cookies. |
| *"O YouTube exige login…"* [YouTube requires login] | Turn on *Usar cookies do navegador* with a signed-in browser. |
| Can't read Chrome/Edge cookies on Windows | Those browsers encrypt cookies so other programs can't read them. Close the browser and retry, or sign in to YouTube in **Firefox** and choose `firefox`. |
| HTTP 403 / missing formats | ⚙️ → *Atualizar yt-dlp*. Check the log for `[jsc:deno]`, which confirms deno was found. |
| *"ffmpeg/yt-dlp ausentes…"* [missing] | No internet or GitHub blocked: install manually (see above). |
| Audible login fails | The region must match your account. Finish the whole login and paste the **entire** final URL. 2FA accounts work, since you type the code on Amazon's page. |
| *"A Audible negou a licença…"* [license denied] | The title left Plus, belongs to another account/region, or isn't downloadable. |
| *"Falha ao remover o DRM…"* [DRM removal failed] | Download again (corrupted file). If it keeps happening, *Sair* and log in again to renew the device. |
| On Windows, files won't save to Music/Documents | Windows Security's *Controlled folder access* is on. Allow `ipod-media-grabber.exe` (and `bin/ffmpeg.exe`) or pick another output folder. |
| Anything else | Check `logs/` in the app data folder. A failed job never crashes the app: it's marked *Falhou* [failed] and the queue moves on. |

---

## ✦ Security

- **Audible tokens encrypted at rest.** `audible-identity.json` uses AES-GCM with the master key in your OS vault: **DPAPI** (Windows), **Keychain** (macOS) or **libsecret** (Linux). Copying the file to another machine or user gets nothing. Your Amazon **password is never stored**. With no vault available (e.g. headless Linux) the app warns in the log and falls back to plain text instead of blocking the login.
- **Secrets never hit the log.** Auth codes, tokens and cookie/password values are redacted first.
- **The audiobook decryption key never touches disk.** DRM removal happens in memory.
- **Tight permissions.** On macOS/Linux the identity, config and logs are `0600`.
- **Fail early.** The output folder is checked for write access *before* downloading. If the final write still fails, the decrypted M4B is kept and its path is shown.
- **HTTPS-only, integrity-checked downloads.** TLS 1.2/1.3; HTTP downgrades via redirect are refused. **yt-dlp**, **deno** and **Windows ffmpeg** are verified by **SHA-256** against the official release checksum. macOS/Linux ffmpeg (no stable checksum upstream) is validated by HTTPS + size + a test run. Zip extraction is protected against *zip slip* and *zip bombs*.

<details>
<summary>Residual risks (good to know)</summary>

- The checksum comes from the **same origin** (GitHub) as the binary, which is the same trust model as `yt-dlp -U`. `bin/` is writable by your user, so malware running as you could replace those tools, as with any app that uses external tools.
- The encrypted `audible-identity.json` is still **usable by any program running as your user on this machine**. That's how DPAPI/Keychain work: encryption protects against copying the file elsewhere, not against malware already in your account.
</details>

---

## ✦ Under the hood

- **Stack:** .NET 10, Avalonia 12 (Fluent + a custom glass/aqua theme, dark & light), CommunityToolkit.Mvvm.
- **Queue** (`Jobs/JobQueue.cs`): `Channel<Job>` + worker on `Task.Run`; jobs report log/progress/state through a `JobContext` marshalled to the UI thread. Exceptions become a *failed* state with a friendly message; cancel kills the whole process tree (yt-dlp/ffmpeg) or cancels AAXClean.
- **Music** (`Music/MusicJob.cs`, `Music/TrackTags.cs`): `yt-dlp --flat-playlist -J` probe (validates the URL, detects playlist/album/artist, counts items), then per-item downloads (`--playlist-items N`, 2 in parallel) with `--print-to-file` metadata. Tags are resolved afterwards: artist/title split, album artist vote (≥75% → that artist, otherwise *Various Artists*), then an ffmpeg stream-copy retag + album cover. Arguments go through `ArgumentList` (no shell), with the URL after `--`.
- **Discography:** the channel's `/releases` tab → each release probed (4 in parallel), deduped, singles already contained in albums pre-unticked → picker → each release runs as an album job.
- **Audible** (`Audible/`): `EzApiCreator.GetApiAsync` with an `ILoginChoiceEager` that opens the login dialog; `GetDownloadLicenseAsync` (ADRM/AAXC, AAX fallback), chapters from `GetContentMetadataAsync`; `AaxFile.SetDecryptionKey(key, iv)` + `ConvertToMp4aAsync` (lossless) + `RelocateMoovAsync`. Widevine/Dolby Atmos is never requested; the app always asks for AAC-LC, which plays everywhere.

---

## ✦ License & credits

Licensed under the **GNU General Public License v3.0**. See [`LICENSE`](LICENSE).

The Audible side is built on the open-source libraries of the **[Libation](https://github.com/rmcrackan/Libation)** ecosystem (GPL-3.0) by **rmcrackan**, **Mbucari** and contributors. Huge thanks! This app uses the libraries directly (via NuGet), without running Libation; chapter flattening and tagging follow Libation's logic.

| Component | Used for | License |
|---|---|---|
| [AudibleApi](https://github.com/rmcrackan/AudibleApi) | login, library, download license/keys | **AGPL-3.0** |
| [AAXClean](https://github.com/Mbucari/AAXClean) | AAX/AAXC → M4B, chapters, MP4 tags | GPL-3.0 |
| [Libation](https://github.com/rmcrackan/Libation) | reference implementation | GPL-3.0 |
| [Avalonia UI](https://avaloniaui.net/) | UI | MIT |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MVVM | MIT |
| [yt-dlp](https://github.com/yt-dlp/yt-dlp) | YouTube downloads (external binary, fetched at runtime) | Unlicense |
| [FFmpeg](https://ffmpeg.org/) | conversion/tagging (external binary, GPL builds) | GPL |
| [Deno](https://deno.com/) | JS runtime for yt-dlp (external binary) | MIT |

**About the AGPL:** AudibleApi is AGPL-3.0. GPLv3 §13 allows combining with AGPLv3 code; the whole is distributed under GPL-3.0 and the AudibleApi part remains under AGPL-3.0 (including offering source if a modified version of it is offered to users over a network). If you redistribute binaries, make the corresponding source available.

Not affiliated with Audible, Amazon, Google/YouTube or Apple. iPod and iTunes are trademarks of Apple Inc. The name is a nod to the era. The files work anywhere.

<div align="center">
<br/>
<sub>✧ made with glossy gradients, nostalgia and 320 kbps ✧</sub><br/>
<sub>🎧 &nbsp;·:*¨¨*:·.·:*¨¨*:· &nbsp;🎧</sub>
</div>
