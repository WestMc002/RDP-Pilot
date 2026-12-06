// RDP Pilot – RDP-Sitzungen auf den richtigen Monitor lenken
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later
//
// Texte der Oberfläche in Deutsch und Englisch (Vorgabe „Sprachen (Deutsch und Englisch)“ vom 01.12.2026,
// Referenz WindowGrid 1.82 / Dock Pilot 1.92 Ui.cs). Der Name Ui ist in RDP Pilot schon belegt (Farben und
// Steuerelemente in Ui.cs), deshalb wie beim IT-Themensammler Texte.cs mit Texte.Get/German.
// Fehlerprotokoll, technische Details („Details“), Skripte und INI-Schlüssel bleiben deutsch.
// Ausnahmen tragen den deutschen Text als Message (Fehlerprotokoll); angezeigt wird Texte.Message(ex) in der
// eingestellten Sprache.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace RDPilot {

enum UiLanguage {DE,EN,Auto}

enum TextId {
 // Allgemein und Meldungsfenster
 Ok,Cancel,Yes,No,Retry,Ignore,Details,Less,PrimaryMark,VersionX,AppDescription,
 // Info-Fenster
 AboutTitle,RowDeveloper,RowBuilt,RowTheme,ThemeDark,ThemeLight,ThemeFollowsWindows,LanguageAuto,RowProgram,
 Manual,Connections,Close,NoManual,FullVersionTip,AutoCheckOff,
 Updates,CheckNow,Update,ReleasePage,TipInstallAbout,TipReleasePage,AutoCheck,AutoInstall,AutoInstallHint,CheckingGitHub,
 LastChecked,Current,NotYetChecked,VersionAvailable,UpdateFailedShort,PreReleaseOnly,NoFinalVersion,CheckNotPossible,
 // Einstellungen
 Settings,TipSettings,CardGeneral,CardWindow,LanguageTitle,LanguageHint,RememberPosition,RememberPositionHint,DefaultSize,
 DefaultSizeHint,RestoreButton,AutoCheckHint,SettingsSaved,DiscardChanges,
 // Hinweisleiste
 UpdateNow,Later,NewVersion,InstalledIs,BarText,BarPending,BarElevatedRestart,NotInstalledProblem,TipInstallBar,TipLater,
 NotesOnPage,ChangesHeader,LoadingVersion,LoadingVersionPercent,
 // Hauptfenster
 ResolutionCheck,BackupCheck,SaveConnect,Save,ConnectOnly,RestoreOriginal,OpenFolder,OtherFile,Identify,
 HeadConnection,HeadMonitors,SelectPlaceholder,ShowIds,
 TipIds,TipOpenFolder,TipIdentify,TipBrowse,TipSelect,TipResolution,TipBackup,TipConnect,TipSave,TipStart,TipRestore,
 TipFooter,TipHeader,TipSelection,
 StatusFolderNetwork,StatusNoRdp,IdsLine,IdsMessage,DisplaysChanged,FolderChanged,ConnOne,ConnMany,ScreenOne,ScreenMany,
 Reloaded,NotAdjacentConnect,ConnectedOnly,MissingConnect,ChangedSinceShown,AllChanges,NotConnectedChanged,ConnectFailed,
 StartFailed,UpdateInstalled,PreviousRestored,UpdateNotInstalledLog,OldInstanceRunning,AskRestartUnelevated,AskUpdateNow,
 UpdateNotInstalledRunsOn,UpdateFailedMessage,NoRdpFile,NetworkLazy,FolderReadFailed,CountInFolderOne,CountInFolder,
 FileFilter,StartsOn,MainSuffix,FileReadFailed,MissingStatus,SelectedCount,SelectedMain,NotAdjacentStatus,SelectAtLeastOne,
 SelectionStatus,SelectionMain,NotAdjacentSave,ChangedSinceLoad,NotSavedChanged,SaveFailed,Saved,BackupCreated,AskRestore,
 NotRestoredChanged,RestoreFailed,OriginalRestored,
 Step1Title,Step1Text,Step2Title,Step2Text,Step3Text,
 // Monitorkarte
 MonitorTip,TagMain,TagPrimary,TagSelected,
 // Befehlszeile
 RdpFileNotFound,MonitorNotExisting,ChangedWhileSaving,
 // RDP-Dateien
 DuplicateKey,MonitorDesc,ChangedOnDisk,TooLarge,SavingElsewhere,NoAtomicReplace,MissingOne,MissingMany,MoreChangesOne,
 MoreChanges,ValueMissing,TypePrefix,ValueEmpty,LabelServer,LabelAltAddress,LabelPort,LabelUser,LabelGateway,NoServer,ViaGateway,
 // Update
 NetTooMany,NetNoAnswer,NetNoConnection,NetUnreachable,NetUnreadable,NotSigned,SignatureUnreadable,SignatureInvalid,
 ProjectFolderText,OtherUserText,UnclearText,ElevatedText,Running,UpdateTooLarge,UpdateLargerThanExpected,DownloadIncomplete,
 DownloadCorrupt,NotStartedRestart,CancelledNoAdmin,WordUpdate,WordRestore,PendingText,ReinstallText,AskOpenDownload,
 AskRepair,ProjectNoRestore,CannotRestoreAuto,RunningElevatedShort,PowerShellMissing,ScriptTooLong,InvalidPath,NoZip
}

static class Texte {
 struct Translation {
  public readonly string De,En;
  public Translation(string de,string en){De=de;En=en;}
  public string For(UiLanguage language){return language==UiLanguage.EN?En:De;}
 }

 static volatile UiLanguage language; // Vorgabe DE, bis Program die Einstellung setzt
 static readonly CultureInfo GermanCulture=CultureInfo.GetCultureInfo("de-DE");
 static readonly CultureInfo EnglishCulture=CultureInfo.GetCultureInfo("en-GB");

 // Aufgelöste Sprache der Oberfläche (nie Auto)
 public static UiLanguage Language {
  get {return language;}
  set {language=value==UiLanguage.Auto?ResolveLanguage(UiLanguage.Auto):value;}
 }

 // Wert aus der INI ("DE", "EN", sonst automatisch)
 public static UiLanguage ParseLanguage(string value) {
  switch((value??"").Trim().ToUpperInvariant()) {
   case "DE":return UiLanguage.DE;
   case "EN":return UiLanguage.EN;
   default:return UiLanguage.Auto;
  }
 }

 // Wert für die INI
 public static string LanguageKey(UiLanguage value) {
  switch(value) {
   case UiLanguage.DE:return "DE";
   case UiLanguage.EN:return "EN";
   default:return "Auto";
  }
 }

 // Automatisch: Deutsch, wenn Windows auf Deutsch eingestellt ist, sonst Englisch
 public static UiLanguage ResolveLanguage(UiLanguage selection) {
  if(selection!=UiLanguage.Auto)return selection;
  string name="";
  try {name=Thread.CurrentThread.CurrentUICulture.TwoLetterISOLanguageName;} catch {}
  return name=="de"?UiLanguage.DE:UiLanguage.EN;
 }

 // Name der Sprache in ihr selbst (für die Auswahl)
 public static string LanguageName(UiLanguage value){return value==UiLanguage.EN?"English":"Deutsch";}

 // Eintrag der Auswahl: "Automatisch (Deutsch)", "Deutsch", "English"
 public static string LanguageChoice(UiLanguage value) {
  return value==UiLanguage.Auto?Get(TextId.LanguageAuto,LanguageName(ResolveLanguage(UiLanguage.Auto))):LanguageName(value);
 }

 public static string Date(DateTime value) {
  return Language==UiLanguage.EN?value.ToString("d MMM yyyy",EnglishCulture):value.ToString("dd.MM.yyyy",GermanCulture);
 }

 // Text in Anführungszeichen der Sprache: „x“ bzw. “x”
 public static string Quote(string text) {
  return Language==UiLanguage.EN?"“"+text+"”":"„"+text+"“";
 }

 public static string German(TextId id){return Catalog[id].De;}
 public static string Get(TextId id){return Catalog[id].For(Language);}
 public static string Get(TextId id,params object[] args){return Format(Language,id,args);}
 public static string German(TextId id,params object[] args){return Format(UiLanguage.DE,id,args);}

 // Platzhalter, die selbst TextId sind, werden in derselben Sprache eingesetzt
 static string Format(UiLanguage lang,TextId id,object[] args) {
  var list=new object[args!=null?args.Length:0];
  for(int i=0;i<list.Length;i++)list[i]=args[i] is TextId?(object)Catalog[(TextId)args[i]].For(lang):args[i];
  return String.Format(CultureInfo.InvariantCulture,Catalog[id].For(lang),list);
 }

 // Fester deutscher Text (z. B. Kurzmeldung einer Ausnahme oder Grund, warum nicht installiert wird) in der
 // eingestellten Sprache; unbekannte Texte (z. B. Meldungen von Windows) bleiben unverändert
 static Dictionary<string,TextId> byGerman;
 public static string Local(string german) {
  if(String.IsNullOrEmpty(german))return german??"";
  var map=byGerman;
  if(map==null) {
   map=new Dictionary<string,TextId>(StringComparer.Ordinal);
   foreach(var pair in Catalog)
    if(pair.Value.De.IndexOf('{')<0&&!map.ContainsKey(pair.Value.De))map[pair.Value.De]=pair.Key;
   byGerman=map;
  }
  TextId id;
  return map.TryGetValue(german,out id)?Get(id):german;
 }

 // Ausnahme mit deutschem Text (Message, für das Fehlerprotokoll); Texte.Message zeigt sie in der eingestellten Sprache
 public static Exception Error(TextId id,params object[] args){return Error(m=>new Exception(m),id,args);}
 public static T Error<T>(Func<string,T> make,TextId id,params object[] args) where T:Exception {
  T ex=make(German(id,args));
  ex.Data["TextId"]=id;
  if(args!=null&&args.Length>0)ex.Data["TextArgs"]=args;
  return ex;
 }
 public static System.IO.InvalidDataException DataError(TextId id,params object[] args) {
  return Error(text=>new System.IO.InvalidDataException(text),id,args);
 }

 // Meldung einer Ausnahme für die Oberfläche
 public static string Message(Exception ex) {
  if(ex==null)return "";
  try {
   if(ex.Data.Contains("TextId"))return Get((TextId)ex.Data["TextId"],(ex.Data["TextArgs"] as object[])??new object[0]);
  } catch {}
  return Local(ex.Message);
 }

 static readonly Dictionary<TextId,Translation> Catalog=new Dictionary<TextId,Translation> {
  // Allgemein und Meldungsfenster
  {TextId.Ok,new Translation("OK","OK")},
  {TextId.Cancel,new Translation("Abbrechen","Cancel")},
  {TextId.Yes,new Translation("Ja","Yes")},
  {TextId.No,new Translation("Nein","No")},
  {TextId.Retry,new Translation("Wiederholen","Retry")},
  {TextId.Ignore,new Translation("Ignorieren","Ignore")},
  {TextId.Details,new Translation("Details","Details")},
  {TextId.Less,new Translation("Weniger","Less")},
  {TextId.PrimaryMark,new Translation(" (primär)"," (primary)")},
  {TextId.VersionX,new Translation("Version {0}","Version {0}")},
  {TextId.AppDescription,new Translation("RDP-Sitzungen auf den richtigen Monitor lenken","Steer RDP sessions to the right monitor")},

  // Info-Fenster
  {TextId.AboutTitle,new Translation("Info über {0}","About {0}")},
  {TextId.RowDeveloper,new Translation("Entwickler","Developer")},
  {TextId.RowBuilt,new Translation("Erstellt","Built")},
  {TextId.RowTheme,new Translation("Farbschema","Colour scheme")},
  {TextId.ThemeDark,new Translation("dunkel","dark")},
  {TextId.ThemeLight,new Translation("hell","light")},
  {TextId.ThemeFollowsWindows,new Translation("{0} (folgt Windows)","{0} (follows Windows)")},
  {TextId.LanguageAuto,new Translation("Automatisch ({0})","Automatic ({0})")},
  {TextId.RowProgram,new Translation("Programm","Program")},
  {TextId.Manual,new Translation("Anleitung","Manual")},
  {TextId.Connections,new Translation("Verbindungen","Connections")},
  {TextId.Close,new Translation("Schließen","Close")},
  {TextId.NoManual,new Translation("Keine Anleitung im Programmordner gefunden.","No manual found in the program folder.")},
  {TextId.FullVersionTip,new Translation("Vollständige Versionsnummer: {0}","Full version number: {0}")},
  {TextId.AutoCheckOff,new Translation("Automatische Prüfung aus","Automatic check off")},
  {TextId.Updates,new Translation("Updates","Updates")},
  {TextId.CheckNow,new Translation("Jetzt prüfen","Check now")},
  {TextId.Update,new Translation("Aktualisieren","Update")},
  {TextId.ReleasePage,new Translation("Release-Seite","Release page")},
  {TextId.TipInstallAbout,new Translation(
   "Programm beenden, auf die neue Version aktualisieren und neu starten",
   "Close the program, update to the new version and restart")},
  {TextId.TipReleasePage,new Translation("Öffnet die Release-Seite auf GitHub.","Opens the release page on GitHub.")},
  {TextId.AutoCheck,new Translation("Automatisch prüfen","Check automatically")},
  {TextId.AutoInstall,new Translation("Automatisch aktualisieren","Update automatically")},
  {TextId.AutoInstallHint,new Translation(
   "Eine neue Version ohne Rückfrage installieren, sobald {0} nicht beschäftigt ist. {0} startet danach von selbst neu.",
   "Install a new version without asking as soon as {0} is not busy. {0} then restarts by itself.")},
  {TextId.CheckingGitHub,new Translation("Prüfe auf GitHub …","Checking GitHub …")},
  {TextId.LastChecked,new Translation("Zuletzt geprüft {0}","Last checked {0}")},
  {TextId.Current,new Translation("Aktuell","Up to date")},
  {TextId.NotYetChecked,new Translation("Noch nicht geprüft","Not checked yet")},
  {TextId.VersionAvailable,new Translation("Version {0} verfügbar","Version {0} available")},
  {TextId.UpdateFailedShort,new Translation("Update fehlgeschlagen.","Update failed.")},
  {TextId.PreReleaseOnly,new Translation("Nur Vorabversionen","Pre-releases only")},
  {TextId.NoFinalVersion,new Translation("Noch keine fertige Version.","No final version yet.")},
  {TextId.CheckNotPossible,new Translation("Prüfung nicht möglich","Check not possible")},

  // Einstellungen
  {TextId.Settings,new Translation("Einstellungen","Settings")},
  {TextId.TipSettings,new Translation("Sprache, Fenster und Updates einstellen.","Set the language, window and updates.")},
  {TextId.CardGeneral,new Translation("Allgemein","General")},
  {TextId.CardWindow,new Translation("Fenster","Window")},
  {TextId.LanguageTitle,new Translation("Sprache","Language")},
  {TextId.LanguageHint,new Translation(
   "Automatisch richtet sich nach der Anzeigesprache von Windows. Nach dem Speichern öffnet sich das Fenster in der neuen Sprache.",
   "Automatic follows the Windows display language. After saving, the window reopens in the new language.")},
  {TextId.RememberPosition,new Translation("Fensterposition merken","Remember window position")},
  {TextId.RememberPositionHint,new Translation(
   "Aus: Das Fenster öffnet mittig auf dem Bildschirm, auf dem es zuletzt war. Ein: Es öffnet genau dort, wo es zuletzt war.",
   "Off: the window opens centred on the screen it was last on. On: it opens exactly where it was last.")},
  {TextId.DefaultSize,new Translation("Standardgröße","Default size")},
  {TextId.DefaultSizeHint,new Translation(
   "Setzt das Fenster auf die Standardgröße zurück, mittig auf dem aktuellen Bildschirm.",
   "Resets the window to its default size, centred on the current screen.")},
  {TextId.RestoreButton,new Translation("Wiederherstellen","Restore")},
  {TextId.AutoCheckHint,new Translation(
   "Kurz nach jedem Start still auf GitHub nach einer neuen Version suchen.",
   "Quietly check GitHub for a new version shortly after every start.")},
  {TextId.SettingsSaved,new Translation("Gespeichert.","Saved.")},
  {TextId.DiscardChanges,new Translation(
   "Die Änderungen sind noch nicht gespeichert.\r\n\r\nÄnderungen verwerfen?",
   "The changes have not been saved yet.\r\n\r\nDiscard changes?")},

  // Hinweisleiste
  {TextId.UpdateNow,new Translation("Jetzt aktualisieren","Update now")},
  {TextId.Later,new Translation("Später","Later")},
  {TextId.NewVersion,new Translation("Neue Version {0}","New version {0}")},
  {TextId.InstalledIs,new Translation("Installiert ist {0}","Installed: {0}")},
  {TextId.BarText,new Translation("Neue Version {0} verfügbar – installiert ist {1}.","New version {0} available – installed is {1}.")},
  {TextId.BarPending,new Translation(
   "Das letzte Update wurde nicht abgeschlossen. „Jetzt aktualisieren“ stellt zuerst die vorherige Version wieder her.",
   "The last update was not completed. “Update now” first restores the previous version.")},
  {TextId.BarElevatedRestart,new Translation(
   "{0} läuft gerade mit Administratorrechten. „Jetzt aktualisieren“ startet es mit normalen Rechten neu und installiert dann.",
   "{0} is currently running with administrator rights. “Update now” restarts it with normal rights and then installs.")},
  {TextId.NotInstalledProblem,new Translation("Wird nicht installiert: {0}","Will not be installed: {0}")},
  {TextId.TipInstallBar,new Translation(
   "ZIP herunterladen, Programm beenden, EXE und Liesmich ersetzen und neu starten.\nDie Verbindungen (.rdp-Dateien) bleiben unverändert.",
   "Download the ZIP, close the program, replace the EXE and readme and restart.\nThe connections (.rdp files) stay unchanged.")},
  {TextId.TipLater,new Translation("Blendet den Hinweis bis zum nächsten Start aus.","Hides the notice until the next start.")},
  {TextId.NotesOnPage,new Translation("Die Änderungen stehen auf der Release-Seite.","The changes are listed on the release page.")},
  {TextId.ChangesHeader,new Translation("Änderungen:","Changes:")},
  {TextId.LoadingVersion,new Translation("Lade Version {0} …","Downloading version {0} …")},
  {TextId.LoadingVersionPercent,new Translation("Lade Version {0} … {1} %","Downloading version {0} … {1} %")},

  // Hauptfenster
  {TextId.ResolutionCheck,new Translation("Auflösung an den Monitor anpassen (nur bei einem Monitor)","Match the resolution to the monitor (single monitor only)")},
  {TextId.BackupCheck,new Translation("Sicherung erstellen (.rdp.bak)","Create backup (.rdp.bak)")},
  {TextId.SaveConnect,new Translation("Speichern & verbinden","Save & connect")},
  {TextId.Save,new Translation("Speichern","Save")},
  {TextId.ConnectOnly,new Translation("Nur verbinden","Connect only")},
  {TextId.RestoreOriginal,new Translation("Original wiederherstellen","Restore original")},
  {TextId.OpenFolder,new Translation("Ordner öffnen","Open folder")},
  {TextId.OtherFile,new Translation("Andere Datei …","Other file …")},
  {TextId.Identify,new Translation("Identifizieren","Identify")},
  {TextId.HeadConnection,new Translation("Verbindung","Connection")},
  {TextId.HeadMonitors,new Translation("Monitore","Monitors")},
  {TextId.SelectPlaceholder,new Translation(
   "Keine .rdp-Datei gefunden – über „Andere Datei …“ auswählen",
   "No .rdp file found – choose one via “Other file …”")},
  {TextId.ShowIds,new Translation("IDs anzeigen","Show IDs")},
  {TextId.TipIds,new Translation("Monitor-IDs der Remotedesktopverbindung (für den Support)","Monitor IDs of Remote Desktop Connection (for support)")},
  {TextId.TipOpenFolder,new Translation(
   "Öffnet den Ordner mit den Verbindungen im Explorer,\nz.B. um neue .rdp-Dateien hineinzukopieren.\nNeue Dateien erscheinen von selbst in der Liste.",
   "Opens the folder with the connections in Explorer,\ne.g. to copy new .rdp files into it.\nNew files appear in the list by themselves.")},
  {TextId.TipIdentify,new Translation(
   "Blendet auf jedem Bildschirm kurz groß seine Nummer ein.\nSo siehst du, welcher Bildschirm hier Monitor 1, 2, 3 … ist.",
   "Briefly shows a large number on each display.\nThis shows you which display is monitor 1, 2, 3 … here.")},
  {TextId.TipBrowse,new Translation(
   "Wählt eine .rdp-Datei aus einem anderen Ordner.\nAlternativ die Datei per Drag & Drop auf das Fenster ziehen.",
   "Chooses an .rdp file from another folder.\nAlternatively, drag and drop the file onto the window.")},
  {TextId.TipSelect,new Translation(
   "Verbindung auswählen. Angezeigt werden alle .rdp-Dateien\naus dem Ordner von RDP Pilot, jeweils mit Server und Benutzer.\nNeue oder gelöschte Dateien werden von selbst erkannt (F5 liest neu ein).",
   "Choose a connection. All .rdp files from the RDP Pilot folder\nare shown, each with server and user.\nNew or deleted files are detected by themselves (F5 reloads).")},
  {TextId.TipResolution,new Translation(
   "Nur bei einem Monitor: Die Sitzung übernimmt\ndie Auflösung des gewählten Bildschirms.",
   "Single monitor only: the session uses\nthe resolution of the chosen display.")},
  {TextId.TipBackup,new Translation(
   "Sichert vor dem Speichern die unveränderte Verbindung als .rdp.bak.\nEine vorhandene Sicherung bleibt unverändert, damit das Original erhalten bleibt.\nStandardmäßig ausgeschaltet.",
   "Before saving, backs up the unchanged connection as .rdp.bak.\nAn existing backup stays unchanged so that the original is kept.\nOff by default.")},
  {TextId.TipConnect,new Translation(
   "Speichert die Auswahl, startet die Verbindung\nund schließt RDP Pilot.",
   "Saves the selection, starts the connection\nand closes RDP Pilot.")},
  {TextId.TipSave,new Translation("Speichert die Auswahl in der Verbindung, ohne zu verbinden.","Saves the selection in the connection without connecting.")},
  {TextId.TipStart,new Translation(
   "Startet die Verbindung auf den Monitoren, die gerade ausgewählt sind,\nohne die Verbindung zu ändern. Zum Merken „Speichern“.",
   "Starts the connection on the monitors that are currently selected,\nwithout changing the connection. To keep it, “Save”.")},
  {TextId.TipRestore,new Translation(
   "Stellt die Verbindung so wieder her, wie sie vor dem ersten Speichern war.\nNur verfügbar, wenn eine Sicherung (.rdp.bak) existiert.",
   "Restores the connection as it was before it was first saved.\nOnly available if a backup (.rdp.bak) exists.")},
  {TextId.TipFooter,new Translation("Verbindungen aus: {0}","Connections from: {0}")},
  {TextId.TipHeader,new Translation("Klick auf die Versionsnummer: Info über {0}","Click the version number: about {0}")},
  {TextId.TipSelection,new Translation(
   "Linksklick auf einen Monitor wählt ihn aus oder ab,\nRechtsklick legt den Hauptmonitor fest.",
   "Left-click a monitor to select or deselect it,\nright-click to set the main monitor.")},
  {TextId.StatusFolderNetwork,new Translation(
   "Der Programmordner liegt im Netzwerk oder hinter einer Umleitung und wird nicht von selbst gelesen. F5 liest ihn ein.",
   "The program folder is on the network or behind a redirection and is not read by itself. F5 reads it.")},
  {TextId.StatusNoRdp,new Translation(
   "Keine .rdp-Dateien im Ordner gefunden. Lege deine Verbindungen neben die EXE oder wähle über „Andere Datei …“ eine aus.",
   "No .rdp files found in the folder. Put your connections next to the EXE or choose one via “Other file …”.")},
  {TextId.IdsLine,new Translation("ID {0} = Monitor {1}{2}:  {3} × {4}  ({5}, {6} bis {7}, {8})","ID {0} = monitor {1}{2}:  {3} × {4}  ({5}, {6} to {7}, {8})")},
  {TextId.IdsMessage,new Translation(
   "Monitor-IDs der Remotedesktopverbindung (selectedmonitors):\n\n{0}\n\nZum Vergleich die Anzeige der Remotedesktopverbindung (mstsc /l) öffnen?",
   "Monitor IDs of Remote Desktop Connection (selectedmonitors):\n\n{0}\n\nOpen the Remote Desktop Connection display (mstsc /l) for comparison?")},
  {TextId.DisplaysChanged,new Translation(
   "Die Bildschirme haben sich geändert ({0} erkannt). Die Anzeige wurde neu eingelesen.",
   "The displays have changed ({0} detected). The view has been reloaded.")},
  {TextId.FolderChanged,new Translation("Der Ordner hat sich geändert: {0} in der Liste.","The folder has changed: {0} in the list.")},
  {TextId.ConnOne,new Translation("1 Verbindung","1 connection")},
  {TextId.ConnMany,new Translation("{0} Verbindungen","{0} connections")},
  {TextId.ScreenOne,new Translation("1 Bildschirm","1 display")},
  {TextId.ScreenMany,new Translation("{0} Bildschirme","{0} displays")},
  {TextId.Reloaded,new Translation("Neu eingelesen: {0}, {1}.","Reloaded: {0}, {1}.")},
  {TextId.NotAdjacentConnect,new Translation(
   "Die gewählten Monitore liegen nicht direkt aneinander.\nDie Remotedesktopverbindung kann das ablehnen.\n\nTrotzdem verbinden?",
   "The selected monitors are not directly next to each other.\nRemote Desktop Connection may refuse this.\n\nConnect anyway?")},
  {TextId.ConnectedOnly,new Translation(
   "Verbunden auf Monitor {0} – nur für diese Sitzung, die Verbindung selbst ist unverändert. Zum Merken „Speichern“.",
   "Connected on monitor {0} – for this session only, the connection itself is unchanged. To keep it, “Save”.")},
  {TextId.MissingConnect,new Translation(
   "„{0}“ ist auf {1}.\nDie Sitzung startet dann auf einem anderen Bildschirm oder nicht auf allen gewünschten.\n\nTrotzdem verbinden?",
   "“{0}” is {1}.\nThe session then starts on another display or not on all the desired ones.\n\nConnect anyway?")},
  {TextId.ChangedSinceShown,new Translation(
   "„{0}“ wurde geändert, seit RDP Pilot die Verbindung angezeigt hat:\n\n{1}\n\nMit den geänderten Einstellungen verbinden?",
   "“{0}” has been changed since RDP Pilot displayed the connection:\n\n{1}\n\nConnect with the changed settings?")},
  {TextId.AllChanges,new Translation("Alle Änderungen","All changes")},
  {TextId.NotConnectedChanged,new Translation(
   "Nicht verbunden – die Verbindung wurde von einem anderen Programm geändert.",
   "Not connected – the connection was changed by another program.")},
  {TextId.ConnectFailed,new Translation("Verbinden nicht möglich: {0}","Cannot connect: {0}")},
  {TextId.StartFailed,new Translation("{0} konnte nicht gestartet werden: {1}","{0} could not be started: {1}")},
  {TextId.UpdateInstalled,new Translation("Update auf Version {0} installiert.","Update to version {0} installed.")},
  {TextId.PreviousRestored,new Translation("Vorherige Version wiederhergestellt.","Previous version restored.")},
  {TextId.UpdateNotInstalledLog,new Translation(
   "Update nicht installiert – die bisherige Version läuft weiter. Einzelheiten stehen im Fehlerprotokoll.",
   "Update not installed – the previous version keeps running. Details are in the error log.")},
  {TextId.OldInstanceRunning,new Translation(
   "Update nicht installiert – die bisherige Instanz von {0} läuft noch oder ließ sich nicht prüfen. Bitte {0} schließen und dann erneut aktualisieren.",
   "Update not installed – the previous instance of {0} is still running or could not be checked. Please close {0} and then update again.")},
  {TextId.AskRestartUnelevated,new Translation(
   "{0} läuft gerade mit Administratorrechten. Für das Update startet {0} mit normalen Rechten neu und installiert dann Version {1}.\r\nEinstellungen und Verbindungen bleiben erhalten.\r\n\r\nJetzt aktualisieren?",
   "{0} is currently running with administrator rights. For the update, {0} restarts with normal rights and then installs version {1}.\r\nSettings and connections are kept.\r\n\r\nUpdate now?")},
  {TextId.AskUpdateNow,new Translation(
   "{0} wird beendet, auf Version {1} aktualisiert und neu gestartet.\r\nEinstellungen und Verbindungen bleiben erhalten.\r\n\r\nJetzt aktualisieren?",
   "{0} will be closed, updated to version {1} and restarted.\r\nSettings and connections are kept.\r\n\r\nUpdate now?")},
  {TextId.UpdateNotInstalledRunsOn,new Translation(
   "Update nicht installiert – {0} läuft in der bisherigen Version weiter.\n\n{1}",
   "Update not installed – {0} keeps running in the previous version.\n\n{1}")},
  {TextId.UpdateFailedMessage,new Translation("Das Update ist fehlgeschlagen: {0}","The update failed: {0}")},
  {TextId.NoRdpFile,new Translation("Keine RDP-Datei (.rdp): {0}","Not an RDP file (.rdp): {0}")},
  {TextId.NetworkLazy,new Translation("Netzwerk oder umgeleiteter Pfad – wird beim Auswählen gelesen","Network or redirected path – read when selected")},
  {TextId.FolderReadFailed,new Translation("Ordner konnte nicht gelesen werden: {0}","Folder could not be read: {0}")},
  {TextId.CountInFolderOne,new Translation("1 Verbindung im Ordner","1 connection in the folder")},
  {TextId.CountInFolder,new Translation("{0} Verbindungen im Ordner","{0} connections in the folder")},
  {TextId.FileFilter,new Translation("Remotedesktop-Verbindungen (*.rdp)|*.rdp","Remote Desktop connections (*.rdp)|*.rdp")},
  {TextId.StartsOn,new Translation("„{0}“ startet derzeit auf Monitor {1}{2}.","“{0}” currently starts on monitor {1}{2}.")},
  {TextId.MainSuffix,new Translation(" (Hauptmonitor {0})"," (main monitor {0})")},
  {TextId.FileReadFailed,new Translation("Datei konnte nicht gelesen werden: {0}","File could not be read: {0}")},
  {TextId.MissingStatus,new Translation(
   "„{0}“ ist auf {1}. Bildschirme neu auswählen und speichern – oder so lassen, bis sie wieder angeschlossen sind.",
   "“{0}” is {1}. Select the displays again and save – or leave it until they are connected again.")},
  {TextId.SelectedCount,new Translation("{0} von {1} ausgewählt","{0} of {1} selected")},
  {TextId.SelectedMain,new Translation("  ·  Hauptmonitor {0}","  ·  main monitor {0}")},
  {TextId.NotAdjacentStatus,new Translation(
   "Die gewählten Monitore liegen nicht direkt aneinander. Die Remotedesktopverbindung kann das ablehnen.",
   "The selected monitors are not directly next to each other. Remote Desktop Connection may refuse this.")},
  {TextId.SelectAtLeastOne,new Translation("Bitte mindestens einen Monitor auswählen.","Please select at least one monitor.")},
  {TextId.SelectionStatus,new Translation("Auswahl: Monitor {0}{1}","Selection: monitor {0}{1}")},
  {TextId.SelectionMain,new Translation(" – Hauptmonitor der Sitzung: {0}"," – main monitor of the session: {0}")},
  {TextId.NotAdjacentSave,new Translation(
   "Die gewählten Monitore liegen nicht direkt aneinander.\nDie Remotedesktopverbindung kann das ablehnen.\n\nTrotzdem speichern?",
   "The selected monitors are not directly next to each other.\nRemote Desktop Connection may refuse this.\n\nSave anyway?")},
  {TextId.ChangedSinceLoad,new Translation(
   "„{0}“ wurde seit dem Laden von einem anderen Programm geändert.\n\nDie aktuelle Fassung neu laden und nur die Monitorauswahl übernehmen?",
   "“{0}” has been changed by another program since it was loaded.\n\nReload the current version and apply only the monitor selection?")},
  {TextId.NotSavedChanged,new Translation(
   "Nicht gespeichert – die Datei wurde von einem anderen Programm geändert.",
   "Not saved – the file was changed by another program.")},
  {TextId.SaveFailed,new Translation("Fehler beim Speichern: {0}","Error while saving: {0}")},
  {TextId.Saved,new Translation("Gespeichert: Monitor {0}","Saved: monitor {0}")},
  {TextId.BackupCreated,new Translation(". Sicherung angelegt: {0}",". Backup created: {0}")},
  {TextId.AskRestore,new Translation(
   "Die aktuelle Datei wird durch die Sicherung ersetzt:\n{0}\n\nUrsprüngliche Datei wiederherstellen?",
   "The current file will be replaced by the backup:\n{0}\n\nRestore the original file?")},
  {TextId.NotRestoredChanged,new Translation(
   "Nicht wiederhergestellt – „{0}“ wurde inzwischen von einem anderen Programm geändert. Bitte neu laden (F5).",
   "Not restored – “{0}” has meanwhile been changed by another program. Please reload (F5).")},
  {TextId.RestoreFailed,new Translation("Wiederherstellen fehlgeschlagen: {0}","Restore failed: {0}")},
  {TextId.OriginalRestored,new Translation("Originaldatei wiederhergestellt.","Original file restored.")},
  {TextId.Step1Title,new Translation("Monitore auswählen","Select monitors")},
  {TextId.Step1Text,new Translation(
   "Bildschirme anklicken, auf denen die Sitzung erscheinen soll. Ausgewählte sind farbig markiert.",
   "Click the displays the session should appear on. Selected ones are highlighted in colour.")},
  {TextId.Step2Title,new Translation("Hauptmonitor festlegen","Set the main monitor")},
  {TextId.Step2Text,new Translation(
   "Bei mehreren Bildschirmen per Rechtsklick. Dort erscheinen Taskleiste und Startmenü.",
   "With several displays, right-click. The taskbar and Start menu appear there.")},
  {TextId.Step3Text,new Translation(
   "Die Verbindung startet ab dann immer auf diesen Bildschirmen.",
   "From then on, the connection always starts on these displays.")},

  // Monitorkarte
  {TextId.MonitorTip,new Translation(
   "Monitor {0}: {1} x {2}{3}\nLinksklick: auswählen oder abwählen\nRechtsklick: als Hauptmonitor festlegen (Taskleiste der Sitzung)\n\nTechnik: {4}, Position {5}, {6}, mstsc-ID {7}",
   "Monitor {0}: {1} x {2}{3}\nLeft-click: select or deselect\nRight-click: set as main monitor (taskbar of the session)\n\nTechnical: {4}, position {5}, {6}, mstsc ID {7}")},
  {TextId.TagMain,new Translation("Hauptmonitor","Main monitor")},
  {TextId.TagPrimary,new Translation("Primär","Primary")},
  {TextId.TagSelected,new Translation("  ·  ausgewählt","  ·  selected")},

  // Befehlszeile
  {TextId.RdpFileNotFound,new Translation("RDP-Datei nicht gefunden: {0}","RDP file not found: {0}")},
  {TextId.MonitorNotExisting,new Translation("Monitor {0} existiert nicht (vorhanden: 1-{1}).","Monitor {0} does not exist (available: 1-{1}).")},
  {TextId.ChangedWhileSaving,new Translation(
   "„{0}“ wurde während des Speicherns von einem anderen Programm geändert. Nicht verbunden.",
   "“{0}” was changed by another program while saving. Not connected.")},

  // RDP-Dateien
  {TextId.DuplicateKey,new Translation(
   "„{0}“ enthält den Eintrag „{1}“ mehrfach – unklar, wohin verbunden würde. Bitte die Datei bereinigen.",
   "“{0}” contains the entry “{1}” more than once – it is unclear where it would connect to. Please clean up the file.")},
  {TextId.MonitorDesc,new Translation("Monitor {0}: {1} x {2}{3}","Monitor {0}: {1} x {2}{3}")},
  {TextId.ChangedOnDisk,new Translation(
   "Die Datei wurde seit dem Laden von einem anderen Programm geändert.",
   "The file has been changed by another program since it was loaded.")},
  {TextId.TooLarge,new Translation("Die Datei ist zu groß für eine RDP-Datei (über {0} KB).","The file is too large for an RDP file (over {0} KB).")},
  {TextId.SavingElsewhere,new Translation(
   "Die Datei wird gerade von einem anderen RDP-Pilot-Fenster gespeichert.",
   "The file is currently being saved by another RDP Pilot window.")},
  {TextId.NoAtomicReplace,new Translation(
   "Dieses Laufwerk kann die Datei nicht sicher in einem Schritt ersetzen. Es wurde nichts geändert.",
   "This drive cannot safely replace the file in one step. Nothing was changed.")},
  {TextId.MissingOne,new Translation(
   "einen Bildschirm eingestellt, der gerade nicht angeschlossen ist",
   "set to a display that is not connected right now")},
  {TextId.MissingMany,new Translation(
   "{0} Bildschirme eingestellt, die gerade nicht angeschlossen sind",
   "set to {0} displays that are not connected right now")},
  {TextId.MoreChangesOne,new Translation("\n… und 1 weitere Änderung (siehe „Alle Änderungen“)","\n… and 1 more change (see “All changes”)")},
  {TextId.MoreChanges,new Translation("\n… und {0} weitere Änderungen (siehe „Alle Änderungen“)","\n… and {0} more changes (see “All changes”)")},
  {TextId.ValueMissing,new Translation("(fehlt)","(missing)")},
  {TextId.TypePrefix,new Translation("Typ {0} ","Type {0} ")},
  {TextId.ValueEmpty,new Translation("(leer)","(empty)")},
  {TextId.LabelServer,new Translation("Server","Server")},
  {TextId.LabelAltAddress,new Translation("Alternative Adresse","Alternative address")},
  {TextId.LabelPort,new Translation("Port","Port")},
  {TextId.LabelUser,new Translation("Benutzer","User")},
  {TextId.LabelGateway,new Translation("Gateway","Gateway")},
  {TextId.NoServer,new Translation("(kein Server)","(no server)")},
  {TextId.ViaGateway,new Translation(" (über Gateway {0})"," (via gateway {0})")},

  // Update (deutscher Text = Kurzmeldung im Fehlerprotokoll)
  {TextId.NetTooMany,new Translation("Zu viele Anfragen.","Too many requests.")},
  {TextId.NetNoAnswer,new Translation("Keine Antwort.","No response.")},
  {TextId.NetNoConnection,new Translation("Keine Verbindung.","No connection.")},
  {TextId.NetUnreachable,new Translation("Nicht erreichbar.","Not reachable.")},
  {TextId.NetUnreadable,new Translation("Antwort unlesbar.","Response unreadable.")},
  {TextId.NotSigned,new Translation("Nicht signiert.","Not signed.")},
  {TextId.SignatureUnreadable,new Translation("Signatur nicht lesbar.","Signature not readable.")},
  {TextId.SignatureInvalid,new Translation("Signatur ungültig.","Signature invalid.")},
  {TextId.ProjectFolderText,new Translation(
   "Im Projektordner (mit Erstellen.bat) wird nicht automatisch aktualisiert – dort entsteht die EXE beim Erstellen.",
   "No automatic update in the project folder (with Erstellen.bat) – the EXE is created there when building.")},
  {TextId.OtherUserText,new Translation(
   "RDP Pilot läuft gerade mit Administratorrechten eines anderen Benutzerkontos. Bitte RDP Pilot in diesem Benutzerkonto normal starten und dann aktualisieren.",
   "RDP Pilot is currently running with administrator rights of another user account. Please start RDP Pilot normally in this user account and then update.")},
  {TextId.UnclearText,new Translation(
   "RDP Pilot läuft gerade mit Administratorrechten, und es lässt sich nicht sicher feststellen, ob dieses Konto auch normale Rechte hat. Bitte RDP Pilot normal starten und dann aktualisieren.",
   "RDP Pilot is currently running with administrator rights, and it cannot be determined reliably whether this account also has normal rights. Please start RDP Pilot normally and then update.")},
  {TextId.ElevatedText,new Translation(
   "RDP Pilot läuft gerade mit Administratorrechten. Bitte RDP Pilot normal starten und dann aktualisieren.",
   "RDP Pilot is currently running with administrator rights. Please start RDP Pilot normally and then update.")},
  {TextId.Running,new Translation("Ein Update läuft bereits.","An update is already running.")},
  {TextId.UpdateTooLarge,new Translation("Das Update ist ungewöhnlich groß und wird nicht geladen.","The update is unusually large and will not be downloaded.")},
  {TextId.UpdateLargerThanExpected,new Translation("Das Update ist größer als erwartet.","The update is larger than expected.")},
  {TextId.DownloadIncomplete,new Translation("Download unvollständig.","Download incomplete.")},
  {TextId.DownloadCorrupt,new Translation("Download beschädigt.","Download corrupted.")},
  {TextId.NotStartedRestart,new Translation(
   "{0} nicht gestartet: Der Neustart konnte nicht vorbereitet werden. Es wurde nichts verändert.",
   "{0} not started: the restart could not be prepared. Nothing was changed.")},
  {TextId.CancelledNoAdmin,new Translation("{0} abgebrochen (Administratorrechte nicht erteilt).","{0} cancelled (administrator rights not granted).")},
  {TextId.WordUpdate,new Translation("Update","Update")},
  {TextId.WordRestore,new Translation("Wiederherstellung","Restore")},
  {TextId.PendingText,new Translation("Das letzte Update wurde nicht abgeschlossen.","The last update was not completed.")},
  {TextId.ReinstallText,new Translation(
   "Das letzte Update wurde nicht abgeschlossen. Es stammt von einer älteren Version, deren Sicherungen keine Prüfsumme haben. Mit Administratorrechten setzt RDP Pilot sie deshalb nicht automatisch zurück.\n\nBitte die aktuelle Version von der Download-Seite laden und neu installieren.",
   "The last update was not completed. It comes from an older version whose backups have no checksum. With administrator rights, RDP Pilot therefore does not reset them automatically.\n\nPlease download the current version from the download page and reinstall it.")},
  {TextId.AskOpenDownload,new Translation("{0}\n\nDownload-Seite jetzt öffnen?","{0}\n\nOpen the download page now?")},
  {TextId.AskRepair,new Translation(
   "{0}\n\nRDP Pilot stellt jetzt die vorherige Version wieder her und startet danach neu.\n\nJetzt wiederherstellen?",
   "{0}\n\nRDP Pilot will now restore the previous version and then restart.\n\nRestore now?")},
  {TextId.ProjectNoRestore,new Translation("Im Projektordner wird nichts zurückgesetzt.","Nothing is reset in the project folder.")},
  {TextId.CannotRestoreAuto,new Translation(
   "Die vorherige Version lässt sich nicht automatisch wiederherstellen. Bitte RDP Pilot neu herunterladen.",
   "The previous version cannot be restored automatically. Please download RDP Pilot again.")},
  {TextId.RunningElevatedShort,new Translation("RDP Pilot läuft gerade mit Administratorrechten.","RDP Pilot is currently running with administrator rights.")},
  {TextId.PowerShellMissing,new Translation("Windows PowerShell wurde nicht gefunden.","Windows PowerShell was not found.")},
  {TextId.ScriptTooLong,new Translation("Das Update-Skript ist zu lang.","The update script is too long.")},
  {TextId.InvalidPath,new Translation("Ungültiger Pfad für das Update.","Invalid path for the update.")},
  {TextId.NoZip,new Translation("Im Release ist keine passende ZIP-Datei.","The release contains no matching ZIP file.")},
 };
}

}
