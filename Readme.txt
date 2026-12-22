RDP Pilot
=================
Sets in .rdp files on which monitor or monitors a Remote Desktop session
starts.
Deutsch: siehe Liesmich.txt

Building
Double-click Erstellen.bat. Requires .NET Framework 4.x (csc.exe).
Version number: Major.Minor.Year.MonthDay (e.g. 1.68.2026.1206). Only
Major.Minor is displayed (e.g. 1.68); the full number is in the tooltip and in
the file properties of the EXE. Release, ZIP and tag carry the short version.
The major version is set in Erstellen.bat (MAJOR); the minor version is raised
by one on every build automatically (highest existing version + 1).
If an error occurs, the old EXE stays unchanged; details are in Erstellen.log.
After building, preview images are created in the folder Design\Vorschau.
On request (Y, no answer within 10 seconds means No) it also creates the
screenshots for GitHub in the folder Screenshots – from sample data only
(invented connections and three fixed sample monitors), light and dark.
Directly: "RDP Pilot.exe" --screenshots [target folder]

Backup
After every successful build, the whole project (EXE, source code, resources,
design, manuals etc.) is copied into a folder of its own for that version:
Backup\RDP Pilot v<version>
Folder names in the project are capitalised (Backup, Design, Quellcode, Resources).
Erstellen.bat follows the standard template (global guidelines).

Usage
The EXE reads all .rdp files from its own folder.
Choose a connection at the top, click the monitors in the map (several are
possible), then "Save & connect" or "Save".
Add more files via "Other file …" or by drag and drop onto the window. They are
remembered and appear in the list again on the next start; the connection chosen
last is then selected right away. Right-click the selection field > "Remove from
list" takes such a connection out again; the file itself is kept. If it cannot be
read, the button is also shown in the message.
New or deleted .rdp files in the folder appear in the list by themselves;
F5 reloads the folder and the displays manually.
"Identify" briefly shows a large number on each display.
If the displays change while the program is running (e.g. a notebook is docked
or undocked), it reads them again. If a connection is set to displays that are
not connected right now, the info line shows a warning.
"Connect only" connects on the monitors that are currently selected without
changing the connection (a copy in the temp folder is started for this). If
nothing was changed, the connection is started directly; if saved displays are
missing then, the program asks first.
Option "Create backup" (off by default): when saving, the original is backed up
as <file>.rdp.bak unless a backup already exists. "Restore original" puts it
back.

Design: Windows 11 standard (Fluent) – colours, corners and font as in
Windows 11; light/dark mode and accent colour are taken from Windows.

One monitor:      use multimon:i:0, winposstr on the monitor, resolution optional
Several monitors: use multimon:i:1, selectedmonitors (first ID = main monitor)

Main monitor
The main monitor is the monitor on which the taskbar and Start menu appear in
the remote session. Right-click a monitor (or press H) to set it.
Without a choice: the local primary monitor if selected, otherwise the left one.
"Primary" marks the primary display of your local Windows.

Command line
"RDP Pilot.exe" Test.rdp 2,1            set monitors (first = main monitor)
"RDP Pilot.exe" Test.rdp 2,1 /connect   set and connect
Additionally /backup: create a backup .rdp.bak first

Source code: Quellcode\*.cs   Graphics: Resources (icon, app icon, GS logo)
Drafts: Design (preview images)

About window
Clicking the version number at the top opens the about window with version,
key data, manual, the folder of the connections and the update status.

Settings
The "Settings" button at the top right shows the settings in the main window
in place of the connection. "Save" (Enter) applies the changes, "Cancel" (Esc)
discards them; both return to the connection. When closing with X while
changes are open, the program asks first.
- General / Language: The user interface is available in German and English.
  "Automatic" follows the Windows display language (English if that language
  is not available), otherwise fixed Deutsch or English. More languages are
  added when someone contributes a translation; texts still missing there
  appear in English. After saving, the
  main window reopens in the new language right away. "Manual" opens
  Readme.txt (English) or Liesmich.txt (German). The error log and technical
  details stay in German.
- Window / Remember window position (off by default): the window opens at the
  last used place instead of centered.
- Window / Default size: "Restore" resets size and position to the initial
  state right away.
- Updates / Check automatically and Update automatically (see below).

Window size and position
RDP Pilot remembers the window size and maximization (also with a different
display scaling) and opens centered on the last used screen; if that screen is
not attached, on the screen with the mouse pointer. A window that is too large
is fitted to the screen. It is saved when closing, before the restart after an
update and shortly after resizing, only on this PC.

Update check
Shortly after every start, the program silently checks GitHub for a newer
version (github.com/WestMc002/RDP-Pilot, read-only, without signing in). If
there is one, a notice with "Update now", "Release page" and "Later" appears at
the top of the window. "Update now" downloads the ZIP, closes the program,
replaces the EXE, Liesmich and Readme (with backup) and restarts; the
connections stay unchanged.
Only a version signed by the publisher is installed: next to the ZIP, the
release contains a signed checksum (RDP-Pilot-<version>.manifest). If it is
missing or does not match, the about window shows "Not signed." or
"Signature invalid." and only the release page is offered.
Only "RDP Pilot.exe", "Liesmich.txt" and "Readme.txt" are taken over (Readme.txt
from 1.67 on; when updating from an older version, Readme.txt only reaches the
program folder with the next update), only after the program has closed and
each in one step. If RDP Pilot itself is running with administrator rights, it
restarts with normal rights for the update and installs there. If there are no
normal rights on the system (User Account Control off or the built-in
"Administrator" account, e.g. on Windows Server), it updates with administrator
rights, but only via a protected work folder under ProgramData. If an update
fails, the previous version keeps running; details are in the error log
(%LOCALAPPDATA%\RDP Pilot\Fehler.log). If an update was interrupted (e.g. by a
crash), RDP Pilot restores the previous version after asking on the next
"Update now"; if nothing had been changed yet, RDP Pilot cleans up silently.
In the about window, the row "Updates" shows the status and the last check,
"Check now" checks manually. If an error occurs, a short message is shown there,
the exact cause under "Details". If the automatic check is off, it shows
"Automatic check off" (the last check in the tooltip).
In the settings (card "Updates"), "Check automatically" turns the check at
start off.
Update automatically (off by default, only together with "Check automatically"):
a new version is installed without asking as soon as the program is not busy
(no unsaved monitor selection, no dialog open; otherwise it tries again every
5 minutes). The program then restarts by itself.
If the program is located under "Program Files", Windows asks for administrator
rights on every update.
This (like language and window) is stored in %LOCALAPPDATA%\RDP Pilot\Einstellungen.ini.
Without internet everything stays as usual, no error message appears.

Versions
The version history is in Liesmich.txt (German) and in the release notes on
GitHub (German and English): github.com/WestMc002/RDP-Pilot/releases

Licence
GNU General Public License v3.0 or later (see LICENSE).
© 2026 Günther Schoder