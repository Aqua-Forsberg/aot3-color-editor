# AOT3 Color Editor

A small, offline Windows tool for custom **hair/eyebrow** and **iris** colors in Attack on Titan 3 (A.O.T. 3). It edits one appearance save chunk (`00000021.bin`) and can unlock the full color range for hair by patching your own installed `data3.arc`.

This repository contains the complete source and build script. The compiled Windows release is distributed separately on Nexus Mods. No AOT3 game assets or personal saves are included.

## Use

1. Save your character and **fully exit AOT3**.
2. Download the compiled release from Nexus Mods, or build this source with `build.cmd`, then run `AOT3ColorEditor.exe`.
3. Check the `AOT3.exe` path and browse to the `00000021.bin` in the save slot you use. The tool tries to find a save automatically. A typical path is `%LOCALAPPDATA%\KoeiTecmo\AOT3\<Steam ID>\SAVEDATA1\00000021.bin`.
4. Click **Load save and palettes**.
5. To select vivid hair colors, click **Unlock full hair colors** once. If Windows denies writing to the Steam game folder, run the editor as administrator for this one step. Restart the game afterward.
6. Choose **Hair / eyebrows** or **Irises**, select a custom swatch (1–16), enter `#RRGGBB` or `#RRGGBBFF`, and click **Set selected swatch**.
7. Launch AOT3, select that custom swatch in character customization, and save your character.

For the same blue used in the original test, enter **`#314A7DFF`**. The hair and iris pickers can encode this exact RGB value. Other hex colors may be rounded to the closest available picker color; the tool reports the actual result.

The hair picker image may still *look* like the original warm gradient after the archive patch. The selectable colors are full spectrum, as verified in game. The preset color row is unchanged. Hair custom colors also affect eyebrows.

## Backups and scope

- Every edit creates a verified backup in `%LOCALAPPDATA%\AOT3ColorEditor\Backups` before replacing a file.
- The save button changes only the chosen custom swatch in the chosen appearance chunk. It does not choose that swatch for your character; select it in game.
- The hair unlock button copies one encrypted full-spectrum BMP entry over the encrypted hair BMP entry within your own `data3.arc`. It leaves the rest of the archive intact. This repository contains **no game archive, save, BMP, or executable from AOT3**.
- Restore a backup by copying its file over the corresponding original while AOT3 is closed.
- This build was tested against AOT3.exe SHA-256 `7025ED923EE5561D4102F3BCB33739039347076D05E8F7625DA41D4D374FEE13`. It validates archive entries, palette pixels, save structure, and a cipher round-trip before writing. A game update may require a new version of this editor.

## Build and source

The full source is `AOT3ColorEditor.cs`. It uses .NET Framework 4.x libraries already present on supported Windows systems; no Python or Cheat Engine is needed. To rebuild with the .NET Framework C# compiler, run `build.cmd` from the extracted folder.

This program is distributed under GPL-3.0-or-later; see `LICENSE-GPL-3.0.txt`. The AOT3 save cipher format was documented by [Universal Save Editor](https://github.com/Lucasifium/universal-save-editor) (GPL-3.0). Archive layout research used [AOT3 Russian Localization](https://github.com/Santaniel0/aot3-ru-localization) (MIT); see `LICENSE-aot3-ru-MIT.txt`.
