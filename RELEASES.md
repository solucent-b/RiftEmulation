# Releases

## v1.2

- Quitting a Wii U game that hasn't saved since you started it now warns you first. Go back and save, or hold the quit buttons again to quit anyway.
- Play time is kept when RiftEmulation is closed while a game is running.

## v1.1.1

- Wii U disc images (.wud / .wux) with a .key file beside them now play. Put Game.key next to Game.wud and RiftEmulation adds the disc key to Cemu when the game starts, so Cemu no longer says it could not decrypt the game.

## v1.1.0

- Keyboard and mouse: start a game with no controller switched on and it is set up for the keyboard instead. Your controller setup comes back untouched the next time a controller is on.
- One keyboard layout on every system: W A S D to move, arrow keys for the right stick, I J K L for the face buttons, Q / E and U / O for the shoulders and triggers, Enter for Start. On Wii the mouse is the pointer.
- New Options > Controls page showing the controller and keyboard buttons for every system.
- Hold Esc for 1.5 seconds to quit a game from the keyboard.
- The launcher shows keyboard keys instead of controller buttons while you use the keyboard or mouse, and switches back as soon as you touch the controller.
- Every button hint can be clicked, right-click goes back, and the volume bars and sound pack arrows work with the mouse.

Known limits:

- Switch 2 (Lichii) keeps its own controls and is not switched automatically.
- A controller switched on in the middle of a game is picked up the next time you start one.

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
