# Releases

## v1.0.0

First release.

- Single `RiftEmulation.exe` for Windows 10/11 (64-bit). Nothing needs to be installed first.
- First-run setup: pick your games folder, choose emulators, and one button downloads and sets them up with a progress bar.
- Emulators: Cemu, Dolphin, RetroArch (26 classic systems), PPSSPP, Azahar and Lichii, each downloaded from its official source, version-pinned and hash-checked.
- Xbox controller mapping is set up automatically for every emulator except Lichii, where you choose your controller once.
- Game shelf that works out each game's system from its file type, disc header, zip contents or console subfolder.
- Games that can't be played are shown as Incompatible with the reason.
- Nine themes, animated backdrops and two sound packs.
- Options pages for Emulators, Games folder and Credits.

Known limits:

- The exe is not code-signed, so Windows shows an unknown-publisher warning on first run.
- Nintendo 3DS games must be decrypted copies.
- No games, keys or firmware are included or downloaded.
