# Privacy statement

Wiim Control has no ads, no analytics and no account of its own, and it never sends anything to the developer. It talks
to your devices directly over your home network.

## What it contacts on the internet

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

## What is stored on your computer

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

## Sound, microphone and sharing

- "Stream from computer" sends the computer's sound only to the WiiM you choose, over your home network.
- The microphone is only used while you measure the sound level for Dynamic-EQ. The recording isn't saved or sent.
- The DLNA server is off until you turn it on. Devices on your home network can then see and play the music in the
  folders you added.

## Before you share a file

- A backup contains your settings, device names and addresses, and may contain your sign-ins. Keep it to yourself.
- A device report has names, addresses and other personal details removed. It's only saved on your computer, and you
  decide whether to send it to anyone.

Questions about privacy are welcome in the project's [Issues](../../issues).
