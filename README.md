# 🎮 PS1 Cheat ROM Editor

A Windows Forms tool for editing PlayStation cheat cartridge ROMs: GameShark, Action Replay, Game Buster, Xplorer / Xploder and Equalizer.

📥 **Download:** see the [latest release](https://github.com/TheRealNextria/PS1CheatRomEditor/releases/latest).

---

## 🕹️ Supported cartridges

| Cartridge | Versions |
|---|---|
| GameShark (USA) | v1.99e – Pro v3.2 (incl. 512 KB) |
| Game Buster (Germany) | v1.99e – v3.2 |
| Action Replay (England / France) | v1.92 – Pro v3.2 |
| Pro Action Replay (Japan) | v1.99, PAR2 v2.1 – v2.6, PAR3 v3.2 |
| Third-party Action Replay | EMS CD 1.0 – 1.55, CCL, Blue Cheetah, Innovation, PSX-Vision, AR 3.3, ver (995), 2M Datel hack |
| Xplorer / Xploder / X-Terminator | Uncompressed and FX compressed |
| Equalizer | |

All ROMs in the test set load, and saving without changes produces a byte-identical ROM.

---

## ✨ Features

- 🧠 Full cheat database editor (games + cheats + codes)
- 🔍 Search and filter cheats instantly
- ➕ Add / remove games and cheats
- 📋 Paste multiple codes at once (auto parsing)
- 💾 Save patched ROMs. Unchanged entries are written back byte for byte.
- 📦 Compressed Xplorer (FX) ROMs: decompress + recompress is built in, so no extra tool is needed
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
- Dump ROM from cartridge
- Flash ROM to cartridge
- Detect cartridge size automatically (for some Xplorers)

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

---

## 🚀 Usage

1. Open a ROM file  
2. Edit games / cheats  
3. Add or modify codes  
4. Save patched ROM  

Optional:
- Dump or flash cartridges via NOPS
- Dump/upload memory cards

---

## ⚠️ Notes

- ROM rebuilding has been verified on many ROMs, but test a patched ROM before flashing it to a real cartridge
- Always keep a backup of original ROMs
- A ROM whose cheat area is full cannot take new games or cheats; the editor refuses the save instead of cutting the list
- Bytes the editor does not understand (shown as `[TK:XX]`) are kept unchanged

---

## 🙏 Credits

- Unirom team – serial/NOPS support  
- lilkuz2005 (Discord) – icon  
