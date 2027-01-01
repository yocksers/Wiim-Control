# Wiim Control

A program for **Windows, Linux and macOS** that controls **WiiM devices** (Mini, Pro, Pro Plus, Ultra, Sound, Amp,
Amp Pro, Amp Ultra and other WiiM/LinkPlay devices) from your PC.

<img width="428" height="240" alt="1" src="https://github.com/user-attachments/assets/86492f64-243e-4fd6-9bba-1ab5ad0b6814" /><img width="434" height="239" alt="2" src="https://github.com/user-attachments/assets/11b509d7-79a1-4205-9669-1a03fcd8e283" />
<img width="435" height="236" alt="5" src="https://github.com/user-attachments/assets/532e4b1f-2630-4332-809a-1e5c323fd2fb" /><img width="432" height="238" alt="4" src="https://github.com/user-attachments/assets/fceeb541-1983-4806-8cfe-0b425177837f" />

## Features

**Keyboard and tray**
- The volume and media keys control the active WiiM device, with an optional on-screen volume overlay.
- Your own hotkeys that work in every program, a sleep timer, and a tray menu with presets, device switching and more.
- Shows the device in the system's media controls (Windows, Linux MPRIS, macOS Now Playing), with optional song
  notifications showing the cover and title when the song changes.
- Play the computer's sound on a WiiM device with "Stream from computer" in the input menu on its card, in full quality
  with less than a second of delay at 48 kHz. On Windows (10 version 2004 or newer) and Linux you can also choose which
  apps to stream.
  On Linux this needs `parec` (the pulseaudio-utils package, also used with PipeWire). On macOS it needs version 14.2 or
  newer, and macOS asks once for permission to record the sound.

**Devices and playback**
- Finds your devices automatically (rename and reorder them as you like) and shows what each one plays, with play/pause, next/previous, position, volume,
  input switching and presets. Click the artwork for a full-window view, optionally as a spinning vinyl record, or open
  a resizable mini player that can pop up by itself when the device switches to Wi-Fi. The cover of what's playing
  can also be shown blurred as the window's background.
- Plays from DLNA/UPnP servers, shared network folders (SMB), Lyrion Music Server, Roon, internet radio and network streams,
  with Queue and Recent pages. The Browse page can show your music as a list or as big covers you press to play.
- Multiroom: link devices, choose the group leader, set left/right channels, home theater (center and surround speakers)
  and group audio delay. A connection test shows how quickly and steadily each device answers,
  and tests the connection inside the groups and home theaters that are switched on.
- WiiM Bar Home Theater page: surround and height speakers, surround and height levels for TV and music, turning the home theater on or off, and aligning the Bar with its surrounds.

**Sound and device settings**
- Graphic and parametric EQ with presets, quick buttons, REW/AutoEQ import, export and RoomFit.
- Volume limit, knob and remote steps, balance, fade, fixed volume output, DTS Virtual:X (WiiM Bar), headroom, audio channel and Dynamic Bass (on devices that have them).
- Output switching (including USB DAC, Bluetooth and DLNA out), digital filter, optical and coaxial output resolution, input settings and subwoofer settings,
  including WiiM Sub Pro pairing.
- Network, standby, alarms, lights, prompt sounds, automatic updates, restart, and the Amp Ultra screen with your own
  background pictures.
- Backup and restore of settings and EQ presets, and automatic update checks for Wiim Control itself.

## Install

**Windows:** run `WiimControlSetup.exe`.

Wiim Control isn't code-signed so Windows may warn about it or block it the first time. Only do the steps below for
`WiimControlSetup.exe` downloaded from this project's [Releases](../../releases) page.

- **"Windows protected your PC"** (SmartScreen): click **More info**, then **Run anyway**.
- **The installer won't open, or opens and closes straight away** right-click `WiimControlSetup.exe`, choose
  **Properties**, tick **Unblock** at the bottom of the General tab click **OK** and run it again.
- **Microsoft Defender removes or quarantines the file:** open **Windows Security → Virus & threat protection →
  Protection history**, select the entry for Wiim Control, then choose **Actions → Allow** (or **Restore**). Download it
  again if it was deleted.
- **"Smart App Control blocked an app that may be unsafe"** or **"Part of this app has been blocked"**: Smart App
  Control only lets signed apps run and has no exception list. The only way is to turn it off in **Windows Security →
  App & browser control → Smart App Control settings → Off**. Windows tells you there whether it can be turned on again
  later.
- **Another antivirus program blocks it:** add the Wiim Control folder to that program's exceptions. It's normally
  `%LOCALAPPDATA%\Programs\Wiim Control`.

**Linux:** download `WiimControl-<version>-x86_64.AppImage`, then:

```
chmod +x WiimControl-<version>-x86_64.AppImage
./WiimControl-<version>-x86_64.AppImage
```

Settings are stored in `~/.config/wiim-control/`. On GNOME the tray icon needs the **AppIndicator and KStatusNotifierItem
Support** extension (Ubuntu includes it). For the volume keys, use the desktop's global shortcuts (KDE Plasma, GNOME 48+),
bind keys to the commands shown on the General page (for example `--volume-up`), or set hotkeys on the Hotkeys page.

**macOS:** download the `macos-arm64` (Apple Silicon) or `macos-x64` (Intel) zip, unzip it and move **Wiim Control** to
Applications. macOS doesn't let apps take over the volume keys, so set hotkeys on the Hotkeys page. If macOS blocks the
first start, open **System Settings → Privacy & Security** and click **Open Anyway** (on older versions, right-click the
app and choose **Open**).

## Privacy

Wiim Control has no ads, no analytics and no account of its own, and it never sends anything to the developer. It talks
to your devices directly over your home network.

**What it contacts on the internet**

Like any website you visit, these services see your IP address, and most also see that the request comes from Wiim Control.

| Service | When | What is sent |
| --- | --- | --- |
| GitHub | Once a day while the app runs, to look for a new version. Turn it off on the Updates page. | The app's version |
| Deezer, Apple and MusicBrainz / Cover Art Archive | Only if you turn on "Look up artwork online" | The artist, title and album of what's playing, or the channel and title of a video. Apple also gets your country. |
| MusicBrainz | Only if you turn on "Album details" in the big player | The artist, title and album |
| LRCLIB | Only if you turn on lyrics | The artist, title, album and length of the song |
| Radio Browser | When you use the Radio page | Your searches, the country or genre you look at, and which station you play |
| Spotify, TIDAL, Deezer and Plex | Only if you turn them on | What's needed to sign in, browse, search and play. Plex also gets your computer's name and system. |

Covers, station logos and streams are loaded from the address that the station or music service gives. If a station only
gives an Apple Music link, the cover is looked up at Apple. Your WiiM devices also contact WiiM and the music services
themselves; Wiim Control has no control over that.

If you add a Plex, Emby or Jellyfin server, Wiim Control gives it your computer's name and marks the songs you play as
played there.

**What is stored on your computer**

- Your settings, device names and addresses, radio favourites, recently played stations and music, and a list of the songs
  in the folders you add.
- Sign-ins and saved passwords. They are encrypted by Windows, or kept in the macOS Keychain or the Linux keyring. On a
  Linux computer without a keyring they're stored in the settings file without encryption.
- An error log, kept for up to 30 days. It can contain device models, network addresses, file names and TIDAL searches that
  found nothing. The app never sends it anywhere.

The files are in the program's folder on Windows, `~/.config/wiim-control/` on Linux and
`~/Library/Application Support/Wiim Control/` on macOS. On Windows, uninstalling deletes the settings, and it asks whether
to remove everything else too. On Linux and macOS, sign out of your services in the app first, so the sign-ins leave the
keyring or Keychain, and then delete the folder.

**Sound, microphone and sharing**

- "Stream from computer" sends the computer's sound only to the WiiM you choose, over your home network.
- The microphone is only used while you measure the sound level for Dynamic-EQ. The recording isn't saved or sent.
- The DLNA server is off until you turn it on. Devices on your home network can then see and play the music in the
  folders you added.

**Before you share a file**

- A backup contains your settings, device names and addresses, and may contain your sign-ins. Keep it to yourself.
- A device report has names, addresses and other personal details removed. It's only saved on your computer, and you
  decide whether to send it to anyone.

Questions about privacy are welcome in the project's [Issues](../../issues).

WiiM and the WiiM logo are trademarks of their owner, Linkplay Technology. Wiim Control is an independent project and isn't
made, endorsed or supported by WiiM; the logo in the app only links to [the WiiM forum](https://forum.wiimhome.com/). The screen style
previews on the Screen page come from the WiiM Home app and are used with WiiM's permission.
