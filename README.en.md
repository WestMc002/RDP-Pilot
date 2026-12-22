# RDP Pilot

[Deutsche Fassung](README.md) · **English**

<table>
  <tr>
    <td><img src="Screenshots/hell.png" alt="Main window, light mode"></td>
    <td><img src="Screenshots/dunkel.png" alt="Main window, dark mode"></td>
  </tr>
  <tr>
    <td align="center">Light</td>
    <td align="center">Dark</td>
  </tr>
</table>

<table>
  <tr>
    <td><img src="Screenshots/liste-hell.png" alt="Connection list, light mode"></td>
    <td><img src="Screenshots/liste-dunkel.png" alt="Connection list, dark mode"></td>
  </tr>
  <tr>
    <td align="center">Connection list</td>
    <td align="center">Connection list</td>
  </tr>
</table>

<table>
  <tr>
    <td><img src="Screenshots/info-hell.png" alt="About window, light mode"></td>
    <td><img src="Screenshots/info-dunkel.png" alt="About window, dark mode"></td>
  </tr>
  <tr>
    <td align="center">About window</td>
    <td align="center">About window</td>
  </tr>
</table>

<table>
  <tr>
    <td><img src="Screenshots/einstellungen-hell.png" alt="Settings, light mode"></td>
    <td><img src="Screenshots/einstellungen-dunkel.png" alt="Settings, dark mode"></td>
  </tr>
  <tr>
    <td align="center">Settings</td>
    <td align="center">Settings</td>
  </tr>
</table>

The screenshots show the German interface.

Author: Günther Schoder · [www.westmc002.de](https://www.westmc002.de)

---

Choose once on which monitor – or monitors – a Remote Desktop connection starts. RDP Pilot writes the setting directly into the connection file (`.rdp`), so the connection starts there every time, even when opened by double-click. RDP Pilot is not needed afterwards.

The interface is available in **German and English** (follows the Windows display language, adjustable in the settings).

## Features

- **Monitor map** showing your screens in their real arrangement – click to select, click again to deselect
- **One or several monitors:** full screen on one monitor, or spanning several monitors (`use multimon`, `selectedmonitors`)
- **Main monitor** (taskbar and start menu of the remote session) chosen by right-click
- **Identify:** briefly shows each screen's number on the screen itself
- **Stays up to date:** detects changed screens (docking, undocking) and new or deleted connections in the folder, and warns when a connection is set to screens that are currently not attached
- **Connection list** with all `.rdp` files from the program folder, including server and user; other files via file dialog or drag & drop (remembered for the next start, the last selection is restored; right-click to remove them from the list again)
- **Optional backup** of the original connection as `.rdp.bak`, restorable with one click
- **Command line** for shortcuts and scripts
- **Windows 11 design:** light/dark mode and Windows accent color, help texts on mouse-over
- **Connect only:** starts the connection on the monitors currently selected without changing the file
- **German and English:** language follows Windows or is set in the settings (Automatic / Deutsch / English)
- **Settings:** language, window (remember position, default size) and updates as a page in the main window; size and screen are remembered
- **Update check:** at every start; optionally installs new versions automatically ("Update automatically", off by default); only releases signed by the publisher are installed

## Installation

1. Download `RDP-Pilot-<version>.zip` from the [Releases](https://github.com/WestMc002/RDP-Pilot/releases).
2. Unzip it into a folder of its own with write access, ideally the folder that contains your connections (`.rdp` files).
3. Double-click `RDP Pilot.exe` to start. No installation needed.

Requirements: Windows 10 or 11 with .NET Framework 4.x.

## Command line

```
"RDP Pilot.exe" Test.rdp 2              only monitor 2
"RDP Pilot.exe" Test.rdp 2,1            monitors 1 + 2, main monitor 2
"RDP Pilot.exe" Test.rdp 2,1 /connect   set and connect
add /backup to save the original as .rdp.bak first
```

## Building from source

Run `Erstellen.bat` in the project folder. It compiles with the C# compiler of .NET Framework 4 (no other software needed), assigns the version number automatically (Major.Minor.Year.MonthDay) and backs up the project to `Backup`.

## Project structure

| Folder / file | Content |
|---|---|
| `Quellcode` | C# source code (interface texts in German in the code, translations in `L.<language>.cs`, e.g. `L.en.cs`) |
| `Resources` | icons and logo, embedded into the EXE |
| `Screenshots` | images for this page (demo connection) |
| `Erstellen.bat` | build script |
| `Liesmich.txt` | manual (German) |
| `Readme.txt` | manual (English) |

## License

GNU General Public License v3.0 or later – [LICENSE](LICENSE).

© 2026 Günther Schoder

Remote Desktop and Windows are trademarks of Microsoft Corporation. This project is not affiliated with or endorsed by Microsoft.
