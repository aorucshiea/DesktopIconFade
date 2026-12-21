# DesktopIconFade

[![build](https://github.com/aorucshiea/DesktopIconFade/actions/workflows/build.yml/badge.svg)](https://github.com/aorucshiea/DesktopIconFade/actions/workflows/build.yml)
[![release](https://img.shields.io/github/v/release/aorucshiea/DesktopIconFade?color=3b82f6)](https://github.com/aorucshiea/DesktopIconFade/releases)
[![license](https://img.shields.io/github/license/aorucshiea/DesktopIconFade?color=3b82f6)](LICENSE)
[![platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078d4)](https://github.com/aorucshiea/DesktopIconFade/releases)

**Fade your desktop icons away the moment the mouse leaves the desktop — and bring them back the instant it returns.**

A tiny single-file native Windows utility: no installer, no runtime, no background service, no telemetry.

[简体中文](README.zh-CN.md)

---

## What it does

Move the mouse off the desktop onto any window — the icons gently fade out, leaving only the wallpaper.
Move the mouse back onto the desktop or the taskbar — they fade back in.

- **Fade** is the default; **instant show/hide** is one switch away in Settings
- **Hide delay** (default 1 s): how long the cursor must stay off the desktop before the fade starts
- **Show delay** (default 0.7 s): how long the cursor must dwell on the desktop before icons appear
- **Fade duration** (default 1 s, 0.1–10 s)
- **Taskbar is neutral** — moving the cursor onto the taskbar (search box, app icons, tray, clock; main and secondary bars) neither reveals nor hides icons; the state stays as it was
- **Double-click lock** — with no application window open, double-clicking blank desktop space hides the icons; double-click again to bring them back. This is a forced state: it overrides the automatic show/hide logic (cursor movement, delays, auto-hide cycles) until you double-click again, trigger the tray Show/Hide/Reset actions, or exit
- **Wallpaper-aware** — if the wallpaper changes (e.g. Bing daily image) the cover is rebuilt automatically
- **Per-monitor DPI aware** — pixel-accurate cover on every display
- **Self-healing** — any failure restores the desktop and falls back to instant mode; never shows a crash dialog
- **Tiny** — one exe (~25 KB), ~30 MB RAM while running

## Install

1. Grab `DesktopIconFade.exe` from [Releases](../../releases/latest)
2. Run it — it sits in the notification area
3. Right-click the tray icon → Settings (or double-click the tray icon)

No installer, no admin rights, no VC++ redistributable, no runtime download — it uses the .NET Framework 4.x that ships with Windows.

## Settings

| Setting | Default | Range |
|---|---|---|
| Enable auto-hide | on | — |
| Hide mode | **Fade** | Fade / Instant |
| Fade duration | 1.0 s | 0.1–10 s |
| Hide delay | 1.0 s | 0–10 s |
| Show delay | 0.7 s | 0–10 s |
| Start with Windows | off | — |

Tray menu: Settings · Show icons now · Hide icons now · Restore default (emergency) · Exit.

## Double-click lock

When the desktop has no application window open (minimised windows, tool windows, cloaked UWP
windows, context menus / popups, shell flyouts and shell windows such as Progman / WorkerW / the
taskbar do not count), double-clicking **blank desktop space** toggles a forced state:

- icons visible → forced hidden: they stay hidden even while the cursor rests on the desktop
  (the automatic show logic is ignored)
- icons hidden → forced shown: they stay visible even when the cursor leaves the desktop, across
  later auto-hide cycles, and when coming back to the windowless desktop

Only blank space counts — a double-click on a desktop icon cell never toggles the lock. The lock is
kept in memory only (not written to `config.ini`); restarting/exiting the program, the tray
Show icons now / Hide icons now actions, or Restore default clear it.

## How it works

The program **never touches the desktop icon view** (`SysListView32`). Instead it puts a
click-through window that paints the current wallpaper directly **above the desktop and
below every other window**, then animates that window's opacity:

```
opacity 0    -> icons fully visible
opacity 255  -> icons covered, desktop looks like bare wallpaper
```

The icon view keeps its native rendering the entire time — no black screen, no tinted
desktop, no broken transparency.

> Earlier prototypes tried to make the icon view itself layered. That was a dead end:
> a layered child window does not composite what its parent painted, so the wallpaper turned
> black; a colour key on that child window's background was ignored, leaving a solid magenta
> screen. The cover-window approach avoids all of that.

The wallpaper path, style, tile flag and file timestamp form a signature checked once a
second; when it changes the old cover is discarded and rebuilt, so the fade never reveals a
stale wallpaper.

## Config

`%APPDATA%\DesktopIconFade\config.ini`

```ini
enabled=1
mode=fade
fade=1
delay=1
showdelay=0.7
```

Error log (capped at 256 KB): `%APPDATA%\DesktopIconFade\error.log`

## Troubleshooting

If icons ever look wrong:

1. Tray → Restore default (恢复默认显示)
2. Run `DesktopIconFade.exe --reset` — it also stops a running instance first
3. Restart Explorer: `taskkill /f /im explorer.exe` then `start explorer`

## Known limitations

- Fading requires the background to be a **plain picture or solid colour**. Slideshows,
  Windows Spotlight and dynamic wallpaper apps (e.g. Lively) cannot be reproduced, so the
  program falls back to instant mode; switch the background back to "Picture" and fading
  resumes within ~2 s without restarting.
- The cover is painted from the registry wallpaper path + `WallpaperStyle`; any sub-pixel
  difference is only visible during the brief fade.
- Windows 10 / 11 only (developed on Windows 11 24H2, build 26100).

## Build from source

No SDK needed — only the C# compiler bundled with .NET Framework 4.x:

```
build.cmd
```

or manually:

```
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /optimize+ ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /out:DesktopIconFade.exe DesktopIconFade.cs
```

## Contributing

Issues and PRs are welcome. The UI strings are Chinese at the moment — an English
localization (and other languages) is a great first PR.

## Credits

- Behaviour inspired by [AutoHideDesktopIcons](https://www.softwareok.com/?seite=Microsoft/AutoHideDesktopIcons) (SoftwareOK, closed source — no code used)
- Fade idea inspired by [HideMyIcon](https://github.com/bceenaeiklmr/HideMyIcon) (MIT)

Independent implementation; no code from those projects is included.

## License

MIT — see [LICENSE](LICENSE).
