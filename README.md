# RiftEmulation

One launcher for all your game emulators. It shows every game in your games folder on one shelf and starts each one in the right emulator, fullscreen, with an Xbox controller.

RiftEmulation is only the launcher. It includes no games, keys or firmware.

## Get started

1. Download `RiftEmulation.exe` from the [latest release](../../releases/latest). It is a single file for Windows 10/11 (64-bit) and needs nothing installed first.
2. Run it. Windows may warn about an unknown publisher, because the exe is not code-signed.
3. Pick the folder your games are in.
4. Press **Download and set up**. Each emulator is downloaded from its own official source and set up for an Xbox controller (about 660 MB with everything selected).
5. Play. Hold **View + Menu** for 1.5 seconds to quit a game and return to the shelf.

## Good to know

- **Systems:** Wii U, Wii, GameCube, Nintendo 3DS (decrypted games), Switch 2, PSP, and 26 classic systems including NES, SNES, Nintendo 64, Game Boy, Nintendo DS, Sega Genesis, Dreamcast, PlayStation and arcade.
- **Folders:** PlayStation, PSP, Dreamcast and arcade games go in their own subfolder of the games folder (`PlayStation`, `PSP`, `Dreamcast`, `Arcade`).
- **Switch 2:** choose your controller once in Lichii's Controls settings. The other emulators are mapped automatically.
- **No controller?** Games start with keyboard and mouse controls when no controller is switched on: W A S D to move, I J K L for the face buttons, Enter for Start, hold Esc to quit. Options > Controls lists every button for each system.
- **Incompatible games** stay on the shelf with the reason they can't be played.
- **Where it lives:** `%LOCALAPPDATA%\RiftEmulation`. Put an empty `portable.txt` next to the exe to keep everything in that folder instead.
- **Themes and sounds** are in the Options menu.
- **Updates** install themselves: when a newer release is out, it downloads in the background and is used the next time you open RiftEmulation. Put an empty `no-auto-update.txt` next to the exe to turn this off.

## Build

```
dotnet publish src/RiftEmulation -c Release -o out/publish
```

Needs the .NET 8 SDK on Windows. See [RELEASES.md](RELEASES.md) for version history.

## Credits

RiftEmulation only starts these projects and is not affiliated with any of them. All credit for emulation goes to their authors.

- [Cemu](https://cemu.info) (Wii U), MPL-2.0
- [Dolphin](https://dolphin-emu.org) (GameCube, Wii), GPL-2.0-or-later
- [RetroArch](https://www.retroarch.com) and the [libretro](https://www.libretro.com) cores (classic systems), GPL-3.0-or-later; core licences vary, and Snes9x, FinalBurn Neo, Genesis Plus GX and PicoDrive are free for non-commercial use only
- [PPSSPP](https://www.ppsspp.org) (PSP), GPL-2.0-or-later
- [Azahar](https://azahar-emu.org) (Nintendo 3DS), GPL-2.0-or-later
- [Lichii](https://github.com/zortos293/Lichii) (Switch 2), GPL-3.0
- [7-Zip](https://www.7-zip.org) (unpacks downloads), LGPL-2.1

Use only games you own.
