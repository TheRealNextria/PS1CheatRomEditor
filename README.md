# 🎮 PS1 Cheat ROM Editor

A Windows Forms tool for editing PlayStation cheat cartridge ROMs: GameShark, Action Replay, Game Buster, Xplorer / Xploder and Equalizer.

📥 **Download:** see the [latest release](https://github.com/TheRealNextria/PS1CheatRomEditor/releases/latest).

---

## 🕹️ Supported cartridges

| Cartridge | Versions |
|---|---|
| GameShark (USA) | v1.99e – Pro v3.2 (384 KB; older 512 KB dumps also open) |
| Game Buster (Germany) | v1.99e – v3.2 |
| Action Replay (England / France) | v1.92 – Pro v3.2 |
| Pro Action Replay (Japan) | v1.99, PAR2 v2.1 – v2.6, PAR3 v3.2 |
| Third-party Action Replay | EMS CD 1.0 – 1.55, CCL, Blue Cheetah, Innovation, PSX-Vision, AR 3.3, ver (995), 2M Datel hack, PS Hacker |
| Xplorer / Xploder / X-Terminator | Uncompressed and FX compressed |
| Equalizer | |
| GameShark CDX memory card | 128 KB flash image (code list in block 1, checksum and length are recalculated on save) |

All ROMs in the test set load, and saving without changes produces a byte-identical ROM.

---

## ✨ Features

- 🧠 Full cheat database editor (games + cheats + codes)
- 🔍 Search and filter cheats instantly
- 🔠 Sort the game list A-Z (view only, the ROM order is kept). On by default for Action Replay 1.9x and clones, whose firmware sorts the list on screen
- ➕ Add / remove games and cheats
- 📋 Paste multiple codes at once (auto parsing)
- 💾 Save patched ROMs. Unchanged entries are written back byte for byte.
- 📦 Compressed Xplorer (FX) ROMs: decompress + recompress is built in, so no extra tool is needed. The end code and the size header are written the way the cartridge expects them
- 🔤 Cheat names decoded as the cartridge shows them:
  - word tokens ("Infinite ", "Unlimited ", …);
  - German / Spanish characters;
  - Japanese and Chinese text (katakana / Shift-JIS).
- 🔢 32-bit `90` codes on later Action Replay carts, shown and edited as 8 hex digits
- 📊 Live cheat space calculation (used / free) (not working 100% yet)
- 🧾 Export cheat list to:
  - JSON
  - TXT (Xplorer format)

---

## 🔌 NOPS Integration

Built-in support for dumping and flashing via **NOPS (Unirom / PSXSerial)**

### Cartridge
- **Detect Cartridge**: identifies the inserted cartridge and picks the right dump
  - With Unirom 8.0.K running, the editor lets Unirom identify the flash chip and cart type (the same check as Unirom's *Status & Settings* screen) and reads the result over serial
  - The cartridge header gives the brand (GameShark, Action Replay, Game Buster, Equalizer, Xplorer, clones)
  - Dump method per cart type:

    | Detected as | Dump |
    |---|---|
    | Datel V2 (GameShark / Action Replay V2, Equalizer, Game Buster, clones such as Gold Finger) | 256 KB, second half read from `0x1F040000` |
    | Datel V3 (GameShark / Action Replay Pro) | 384 KB: bank `0x03` (256 KB) + first 128 KB of bank `0x01`. The last 128 KB of the 512 KB chip is not dumped; Unirom leaves it untouched when flashing |
    | Xplorer / Xploder | Size from the firmware version (`roms.json`) |
    | Other carts | Linear dump of the chip size |

  - Tested on a GameShark V3, Equalizer, Xplorer FX, Gold Finger and PS Hacker. Other Unirom versions fall back to header detection
- Manual dump with a chosen size or method
- **GameShark CDX memory card** (RP2040-Zero firmware, over USB): the editor finds the card, offers to read its code list and opens it; *Write to CDX Card* saves a backup of the card first, writes only the changed 4 KB blocks and reads the card back to verify. The card's COM port is left out of the NOPS port list. Take the card out of the PlayStation before reading or writing
- Every dumped part is checked; when NOPS could not read, its last output is shown
- Flash ROM to cartridge

### Memory Cards
- Dump Memory Card Slot 1 / 2
- Upload Memory Card to Slot 1 / 2

---

## ⚙️ Requirements

- Windows (x64)
- .NET 8 Desktop Runtime (if not self-contained build)
- `tools` folder next to the exe with:
  - `nops.exe` (only for dumping / flashing)
  - `roms.json` / `GSroms.json` / `Equalizer.json`
- For dumping / flashing: a PS1 running Unirom (8.0.K for chip detection) and a serial cable

---

## 🚀 Usage

1. Open a ROM file  
2. Edit games / cheats  
3. Add or modify codes  
4. Save patched ROM  

Optional:
- Dump or flash cartridges via NOPS: start Unirom on the PS1, select the COM port and click **Detect Cartridge**
- Dump/upload memory cards

---

## ⚠️ Notes

- ROM rebuilding has been verified on many ROMs, but test a patched ROM before flashing it to a real cartridge
- Always keep a backup of original ROMs
- A ROM whose cheat area is full cannot take new games or cheats; the editor refuses the save instead of cutting the list
- Bytes the editor does not understand (shown as `[TK:XX]`) are kept unchanged
- Checksum errors while dumping are often caused by a long or poor USB / serial cable

---

## 🙏 Credits

- Unirom team – serial/NOPS support  
- lilkuz2005 (Discord) – icon  
