# This mod is obsolete and should no longer be used. Please use this mod instead: Full Color Sliders - Hair and Eyes

https://www.nexusmods.com/attackontitan3/mods/144

# AOT3 Color Editor

Choose custom hair, eyebrow and iris colors in **Attack on Titan 3** on Windows. The editor supports the **full Steam game (1.04.00)** and the **Steam demo**. Each save has 16 custom swatches shared by hair and eyebrows and 16 more for irises.

[Download AOT3 Color Editor 1.1.0 for Windows](https://github.com/Aqua-Forsberg/aot3-color-editor/releases/download/v1.1.0/AOT3-Color-Editor-1.1.0.zip)

## Set a custom color

1. Save your character, close both editions and let Steam Cloud finish syncing. Keep a copy of the save folder.
2. Extract the ZIP anywhere convenient and run `AOT3ColorEditor.exe`. The editor runs on its own with .NET Framework 4.x.
3. Choose **Full game** or **Steam demo**. Check the detected game and save paths, especially if you use several save slots. Use **Browse** to change either path, then click **Load save and palettes**.
4. For hair colors beyond the original warm range, click **Unlock full hair colors** once per installation. Check the archive path before confirming. Iris colors work with the original palette.
5. Choose **Hair / eyebrows** or **Irises** and select a numbered swatch. Pick an empty slot to keep existing colors.
6. Enter a color in `#RRGGBB` or `#RRGGBBFF` format, such as `#314A7D`. Click **Set selected swatch**. The editor shows the closest color the game can store.
7. Launch the same edition, select that numbered swatch in character customization and save the character. The hair picker background may still show the warm gradient.

To share a demo character, save the finished look in the demo before exporting the player or preset with Preset Exchange.

## Switching editions and updating the game

The editor searches Steam libraries for the selected edition. Switching editions clears the loaded files. Each installation uses its own `asset\archive\data3.arc` for the hair palette.

| Edition | Executable | Typical appearance file |
| --- | --- | --- |
| Full game | `AOT3.exe` | `%LOCALAPPDATA%\KoeiTecmo\AOT3\<Steam ID>\SAVEDATA1\00000021.bin` |
| Steam demo | `AOT3_Demo.exe` | `%LOCALAPPDATA%\KoeiTecmo\AOT3_Demo\AUTOSAVE\00000021.bin` |

Steam updates and file verification can restore the original hair palette. Click **Load save and palettes** to check its status. If it says **Full hair colors locked**, use **Unlock full hair colors** again for that edition.

## Backups and recovery

**Set selected swatch** edits one swatch in `00000021.bin`. **Unlock full hair colors** replaces the hair palette entry in `data3.arc`. The editor checks for file changes before writing and creates a verified backup in `%LOCALAPPDATA%\AOT3ColorEditor\Backups` for each edit.

To undo a change, close both editions and find the backup made just before the edit. Match the timestamp, edition (`full-` or `demo-`) and save slot. Copy the backup to the original folder and rename it to `00000021.bin` for a save or `data3.arc` for a palette. Restoring a file also rolls back later changes to that file. Use an archive backup from the same game version.

## Build and credits

Run `build.cmd` to compile `AOT3ColorEditor.cs` with the .NET Framework C# compiler.

AOT3 Color Editor is licensed under [GPL-3.0-or-later](LICENSE-GPL-3.0.txt). [Universal Save Editor](https://github.com/Lucasifium/universal-save-editor) (GPL-3.0) documented the AOT3 save format. Archive layout research comes from [AOT3 Russian Localization](https://github.com/Santaniel0/aot3-ru-localization) under the [MIT license](LICENSE-aot3-ru-MIT.txt).
