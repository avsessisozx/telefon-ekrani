# Telefon Ekranı — use a phone with a broken screen from your PC

**English** · [Türkçe](README.tr.md)

**Screen cracked, black or dead? Control your Android phone from Windows with mouse and keyboard.**
A small, portable Windows tool built on [scrcpy](https://github.com/Genymobile/scrcpy) and adb, made for phones whose display no longer works: it finds the phone over USB or Wi-Fi, opens its screen in a window, and tells you clearly what is wrong when it can't.

<p align="center"><img src="screenshot-en.png" width="430" alt="Telefon Ekranı main window"></p>

> ⬇️ **Download:** [latest release (Windows, zip)](../../releases/latest) — unzip and run `TelefonEkrani.exe`. adb and scrcpy are included, nothing to install.

## Why this instead of plain scrcpy?

scrcpy is great when you can see the phone. With a broken screen you can't tap "Allow USB debugging", can't see that the phone dropped into recovery, and can't tell why it disappeared. Telefon Ekranı handles those cases:

- **One click, auto-start:** the screen opens by itself when the phone connects (USB or wireless).
- **Wireless (Wi-Fi ADB, port 5555):** remembers the last IP and reconnects on start and after drops; notices when the phone's IP changes.
- **Key check:** shows your PC's adb key fingerprint and warns *"Key mismatch"* when the phone doesn't trust this PC — with the one-time fix below.
- **One adb only:** always uses its bundled `tools\adb.exe` and stops other adb servers, so different adb versions don't kick each other off.
- **State alerts:** if the phone falls into recovery, bootloader (fastboot) or sideload, the card turns red, the window comes to front and a sound plays. Missing for 30 s or "offline" for 90 s → it tells you what to do.
- **Recovery tools:** *Start Android*, *Recovery*, *Bootloader* buttons (each asks first; there is **no** wipe/format button).
- **View recovery screen:** shows what OrangeFox recovery displays, refreshed every 3 s (view only).
- **What happened? (report):** battery, cable/charger source, uptime, last boot reasons — works in Android and in recovery; *Copy* to share.
- The interface follows your Windows language: Turkish or English.

## Quick start

1. Download `TelefonEkrani-vX.Y.Z-win64.zip` from [Releases](../../releases) and unzip it.
2. Connect the phone by USB (phone on, USB debugging enabled) — or go to step 4 for wireless.
3. Double-click `TelefonEkrani.exe`. If the phone is ready, its screen opens automatically.
4. Wireless: click **Connect wirelessly** and type the phone's IP once. Next time it connects by itself.

Quality: Fast (800) / Balanced (1024) / High (1600) — lower is smoother.

## Troubleshooting

### "Key mismatch" (USB debugging can't be allowed because the screen is broken)

The phone doesn't know this PC's adb key, and you can't tap "Allow". Add the key once from a custom recovery (e.g. OrangeFox):

```bat
:: 1) Power off (hold power 10 s). Hold Volume Up + Power to enter recovery.
:: 2) Run with the bundled adb:
cd tools
adb devices
adb push %USERPROFILE%\.android\adbkey.pub /tmp/k.pub
adb shell "cat /tmp/k.pub >> /data/misc/adb/adb_keys"
adb shell "chown system:shell /data/misc/adb/adb_keys"
adb shell "chmod 640 /data/misc/adb/adb_keys"
adb shell "restorecon /data/misc/adb/adb_keys"
adb reboot
```

If `adb devices` shows `recovery`, you are in the right place. If `/data` is encrypted, decrypt it in recovery first.
If your ROM turns USB debugging off at every boot, see [ekransiz-android-scrcpy](https://github.com/avsessisozx/ekransiz-android-scrcpy).

### "Phone not connected"
- Use a **data** cable (charge-only cables are invisible), plug directly into the motherboard, no hub.
- The phone must be powered on and USB debugging enabled.

### "Phone is in recovery"
Android is off, so the screen can't be mirrored. **Don't touch Wipe / Format.** Use *View recovery screen* to look, *What happened?* to read boot reasons, *Start Android* to boot normally.

### "Phone not responding" (offline)
Usually two adb programs are running at once (v1.2.1+ refuses to open a second copy). Replug the cable; if that fails hold power for 15 s.

## Files

| File | Purpose |
|---|---|
| `TelefonEkrani.exe` | The app (single file, C# WinForms) |
| `tools\adb.exe`, `AdbWin*.dll` | The **only** adb used |
| `tools\scrcpy.exe`, `scrcpy-server`, `*.dll` | Screen mirroring |
| `tools\fastboot.exe` | Detect bootloader mode and reboot from it |
| `data\` | Created at runtime (adb temp files, remembered IP) |

## Build from source

Windows + .NET Framework 4.x (built into Windows) and scrcpy in `tools`:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Output: `release\TelefonEkrani-v<version>-win64.zip`. Self-test without UI: `TelefonEkrani.exe --selftest`.
Force a language for testing: set `TE_LANG=en` or `TE_LANG=tr`.

## Notes

- Windows 10/11 64-bit. The EXE is unsigned, so SmartScreen may ask "Run anyway".
- Not a replacement for a screen repair — it's for using the phone and rescuing data.
- Sends no data anywhere; network is used only for `adb connect` in wireless mode.

## License

MIT
