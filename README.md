# RDP Pilot

**Deutsch** · [English version](README.en.md)

<table>
  <tr>
    <td><img src="Screenshots/hell.png" alt="Hauptfenster, hell"></td>
    <td><img src="Screenshots/dunkel.png" alt="Hauptfenster, dunkel"></td>
  </tr>
  <tr>
    <td align="center">Hell</td>
    <td align="center">Dunkel</td>
  </tr>
</table>

<table>
  <tr>
    <td><img src="Screenshots/liste-hell.png" alt="Verbindungsliste, hell"></td>
    <td><img src="Screenshots/liste-dunkel.png" alt="Verbindungsliste, dunkel"></td>
  </tr>
  <tr>
    <td align="center">Verbindungsliste</td>
    <td align="center">Verbindungsliste</td>
  </tr>
</table>

<table>
  <tr>
    <td><img src="Screenshots/info-hell.png" alt="Info-Fenster, hell"></td>
    <td><img src="Screenshots/info-dunkel.png" alt="Info-Fenster, dunkel"></td>
  </tr>
  <tr>
    <td align="center">Info-Fenster</td>
    <td align="center">Info-Fenster</td>
  </tr>
</table>

<table>
  <tr>
    <td><img src="Screenshots/einstellungen-hell.png" alt="Einstellungen, hell"></td>
    <td><img src="Screenshots/einstellungen-dunkel.png" alt="Einstellungen, dunkel"></td>
  </tr>
  <tr>
    <td align="center">Einstellungen</td>
    <td align="center">Einstellungen</td>
  </tr>
</table>

Autor: Günther Schoder · [www.westmc002.de](https://www.westmc002.de)

---

Einmal festlegen, auf welchem Bildschirm – oder auf welchen Bildschirmen – eine Remotedesktop-Verbindung startet. RDP Pilot speichert die Einstellung direkt in der Verbindungsdatei (`.rdp`). Die Verbindung startet danach immer dort, auch per Doppelklick auf die Datei; RDP Pilot wird dafür nicht mehr gebraucht.

## Funktionen

- **Monitor-Karte** mit deinen Bildschirmen in ihrer echten Anordnung – anklicken wählt aus, erneuter Klick hebt die Auswahl auf
- **Ein oder mehrere Monitore:** Vollbild auf einem Monitor oder über mehrere Monitore (`use multimon`, `selectedmonitors`)
- **Hauptmonitor** (Taskleiste und Startmenü der Sitzung) per Rechtsklick festlegen
- **Identifizieren:** blendet auf jedem Bildschirm kurz seine Nummer ein
- **Bleibt aktuell:** erkennt geänderte Bildschirme (an- oder abgedockt) sowie neue oder gelöschte Verbindungen im Ordner und warnt, wenn eine Verbindung auf Bildschirme eingestellt ist, die gerade nicht angeschlossen sind
- **Verbindungsliste** mit allen `.rdp`-Dateien aus dem Programmordner, jeweils mit Server und Benutzer; weitere Dateien per Dateiauswahl oder Drag & Drop (werden für den nächsten Start gemerkt, die letzte Auswahl ist wieder gewählt; per Rechtsklick wieder aus der Liste entfernen)
- **Optionale Sicherung** der Originalverbindung als `.rdp.bak`, mit einem Klick wiederherstellbar
- **Kommandozeile** für Verknüpfungen und Skripte
- **Windows-11-Design:** heller/dunkler Modus und Windows-Akzentfarbe, Hilfetexte bei Mouseover
- **Nur verbinden:** startet die Verbindung auf den gerade ausgewählten Monitoren, ohne die Datei zu ändern
- **Deutsch und Englisch:** Sprache nach Windows oder fest in den Einstellungen (Automatisch / Deutsch / English)
- **Einstellungen:** Sprache, Fenster (Position merken, Standardgröße) und Updates als Seite im Hauptfenster; Größe und Bildschirm werden gemerkt
- **Update-Prüfung:** bei jedem Start; auf Wunsch werden neue Versionen automatisch installiert („Automatisch aktualisieren“, Standard aus); installiert werden nur vom Herausgeber signierte Versionen

## Installation

1. `RDP-Pilot-<Version>.zip` aus den [Releases](https://github.com/WestMc002/RDP-Pilot/releases) herunterladen.
2. In einen eigenen Ordner mit Schreibrechten entpacken, am besten in den Ordner, in dem deine Verbindungen (`.rdp`-Dateien) liegen.
3. `RDP Pilot.exe` per Doppelklick starten. Eine Installation ist nicht nötig.

Voraussetzungen: Windows 10 oder 11 mit .NET Framework 4.x.

## Kommandozeile

```
"RDP Pilot.exe" Test.rdp 2              nur Monitor 2
"RDP Pilot.exe" Test.rdp 2,1            Monitor 1 + 2, Hauptmonitor 2
"RDP Pilot.exe" Test.rdp 2,1 /connect   setzen und verbinden
zusätzlich /backup: vorher Sicherung .rdp.bak anlegen
```

## Selbst kompilieren

`Erstellen.bat` im Projektordner starten. Sie kompiliert mit dem C#-Compiler des .NET Framework 4 (keine weitere Software nötig), vergibt die Versionsnummer automatisch (Haupt.Neben.Jahr.MonatTag) und sichert das Projekt unter `Backup`.

## Projektaufbau

| Ordner / Datei | Inhalt |
|---|---|
| `Quellcode` | C#-Quellcode (Texte der Oberfläche deutsch im Code, Übersetzungen in `L.<Sprache>.cs`, z. B. `L.en.cs`) |
| `Resources` | Icons und Logo, in die EXE eingebettet |
| `Screenshots` | Bilder für diese Seite (Demo-Verbindung) |
| `Erstellen.bat` | Build-Skript |
| `Liesmich.txt` | Anleitung (Deutsch) |
| `Readme.txt` | Anleitung (Englisch) |

## Lizenz

GNU General Public License v3.0 oder später – [LICENSE](LICENSE).

© 2026 Günther Schoder

Remotedesktop und Windows sind Marken der Microsoft Corporation. Dieses Projekt ist nicht mit Microsoft verbunden und wird nicht von Microsoft unterstützt.
