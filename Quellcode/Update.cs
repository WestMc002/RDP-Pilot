// RDP Pilot – Update-Prüfung über die GitHub-Releases und Selbst-Update
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RDPilot {

// Neueste Veröffentlichung auf GitHub
sealed class UpdateInfo {
 public string Version; // z. B. 1.16.2026.1110 (ohne "v")
 public string Url;     // Release-Seite auf GitHub
 public string ZipUrl;  // angehängtes ZIP (EXE und Liesmich)
 public string Notes;   // Abschnitt "Änderungen" als Klartext (Tooltip der Hinweisleiste)
 public string NotesEn; // Abschnitt "Changes" (englische Oberfläche; fehlt er, gilt Notes)
 public string Sha256;    // SHA-256 des ZIP aus dem signierten Manifest (Großbuchstaben); ohne gültige Signatur leer
 public string Problem;   // Kurzmeldung, warum nicht installiert wird ("Nicht signiert." usw.), sonst null
 public string ProblemDetail; // ausführlicher Text dazu (für "Details")
 public byte[] Manifest;  // geprüftes Manifest (Bytes wie auf GitHub); das Update-Skript prüft es selbst noch einmal
 public long ZipSize;      // Größe des ZIP laut GitHub (Bytes, 0 = unbekannt); der Download wird darauf begrenzt
}

// Einstellungen: %LOCALAPPDATA%\RDP Pilot\Einstellungen.ini
// - Update-Prüfung: automatisch prüfen (Standard an), automatisch aktualisieren (Standard aus),
//   Zeitpunkt der letzten Prüfung in UTC nach ISO 8601
// - Verbindungen außerhalb des Programmordners ("Andere Datei …", Drag & Drop) und die zuletzt gewählte Verbindung
static class UpdateSettings {
 public static bool Auto=true;
 public static bool AutoInstall=false; // neue Version ohne Rückfrage installieren
 public static DateTime Last=DateTime.MinValue; // UTC
 public static readonly List<string> Files=new List<string>(); // gemerkte .rdp-Dateien aus anderen Ordnern
 public static string LastFile;                                // zuletzt gewählte Verbindung
 public static string Language=L.AutoSetting;                 // Sprache der Oberfläche (INI "Sprache": Auto oder Code, z. B. de, en)
 // Fenstergröße und -position des Hauptfensters (Globale Richtlinien › Fenstergröße und -position): normale Größe
 // in Pixeln bei der gespeicherten Skalierung (Prozent), maximiert, Bildschirm (Gerätename), optional die Position
 // relativ zum Arbeitsbereich; Layout-Version 0 = noch nichts gespeichert. Nur lokal.
 public static int WindowWidth,WindowHeight,WindowScale,WindowX,WindowY,WindowLayout;
 public static bool WindowMaximized,WindowRememberPosition;
 public static string WindowScreen="";
 public const int MaxFiles=30;
 static bool loaded;

 static string FilePath {
  get {return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),AppInfo.FullName),"Einstellungen.ini");}
 }

 // Bis 1.44 stand vor dem Programmnamen noch ein Zusatz ("<Zusatz> RDP Pilot"):
 // Einstellungen einmalig aus dem alten Ordner übernehmen
 static void MoveOldSettings() {
  try {
   if(File.Exists(FilePath))return;
   string root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
   foreach(string dir in Directory.GetDirectories(root,"* "+AppInfo.Product)) {
    string old=Path.Combine(dir,"Einstellungen.ini");
    if(!File.Exists(old))continue;
    WriteAtomic(FilePath,String.Join("\r\n",UpdateCheck.ReadLinesLimited(old,MaxBytes))+"\r\n");
    return;
   }
  } catch {}
 }

 // Einlesen beim ersten Zugriff; der eingelesene Stand ist zugleich die Grundlage für den Abgleich beim Speichern
 public static void Load() {
  if(loaded)return;
  loaded=true;
  try {
   MoveOldSettings();
   if(File.Exists(FilePath))Parse(UpdateCheck.ReadLinesLimited(FilePath,MaxBytes));
  } catch {}
  baseline=Capture();
  baselineFiles=new List<string>(Files);
 }

 // Speichern (ab 1.69, Befund P3 vom 07.12.2026): Mehrere Instanzen (z. B. eine mit Administratorrechten und eine
 // normale) teilen sich die Datei. Deshalb unter einer gemeinsamen Sperre den aktuellen Stand der Datei neu einlesen
 // und nur die Gruppen übernehmen, die diese Instanz seit dem Einlesen bzw. letzten Speichern selbst geändert hat;
 // alle anderen Werte kommen aus der Datei (auch in diese Instanz). Die neue Datei wird erst vollständig in eine
 // Hilfsdatei im selben Ordner geschrieben und ersetzt die alte dann in einem Schritt (SafeFile).
 // Bis 1.68 schrieb jede Instanz ihren ganzen Stand direkt mit File.WriteAllText.
 // Rückgabe: null = gespeichert, sonst der Grund (steht auch im Fehlerprotokoll)
 public static string Save() {
  Mutex mutex=null;
  bool owned=false;
  try {
   mutex=SettingsMutex();
   try {owned=mutex.WaitOne(5000);}
   catch(AbandonedMutexException) {owned=true;}
   if(!owned) {
    Log.Write("Einstellungen","Nicht gespeichert – die Einstellungsdatei war 5 Sekunden lang von einer anderen Instanz belegt.");
    return "Die Einstellungsdatei ist von einem anderen RDP-Pilot-Fenster belegt.";
   }
   var mine=Capture();
   var mineFiles=new List<string>(Files);
   var disk=mine;
   var diskFiles=mineFiles;
   // Vorhandene Datei unter der Sperre neu einlesen. Ab 1.74 (Befund P3 vom 11.12.2026): Scheitert das Lesen auch
   // nach drei Versuchen, wird nicht gespeichert und die Datei bleibt unverändert; diese Instanz behält ihren Stand
   // (bis 1.73 ersetzte sie die Datei dann mit ihrem ganzen Stand und konnte neuere Werte anderer Instanzen
   // überschreiben). Fehlt die Datei, gilt der Stand dieser Instanz.
   if(File.Exists(FilePath)) {
    Exception readError=null;
    for(int attempt=1;attempt<=3;attempt++) {
     try {
      Reset();
      Parse(UpdateCheck.ReadLinesLimited(FilePath,MaxBytes));
      disk=Capture();
      diskFiles=new List<string>(Files);
      readError=null;
      break;
     } catch(Exception ex) {
      readError=ex;
      if(attempt<3)Thread.Sleep(200);
     }
    }
    if(readError!=null) {
     Reset();
     Parse(JoinGroups(mine).Split(new[]{"\r\n"},StringSplitOptions.RemoveEmptyEntries));
     Log.Write("Einstellungen","Nicht gespeichert – die Einstellungsdatei ließ sich vor dem Speichern nicht lesen, sie bleibt unverändert: "+readError.Message);
     return readError.Message;
    }
   }
   var text=new StringBuilder();
   foreach(string g in Groups) {
    bool changed=baseline==null||mine[g]!=baseline[g];
    // gemerkte Verbindungen: nur die eigenen Hinzufügungen und Entfernungen auf die aktuelle Liste anwenden, damit
    // eine andere Instanz, die inzwischen eine andere Verbindung gemerkt hat, sie nicht wieder verliert
    if(g=="Datei"&&changed&&baselineFiles!=null)
     text.Append(FilesFragment(MergeFiles(baselineFiles,mineFiles,diskFiles)));
    else text.Append(changed?mine[g]:disk[g]);
   }
   // gemeinsamen Stand übernehmen (auch die Werte anderer Instanzen)
   Reset();
   Parse(text.ToString().Split(new[]{"\r\n"},StringSplitOptions.RemoveEmptyEntries));
   WriteAtomic(FilePath,text.ToString());
   baseline=Capture();
   baselineFiles=new List<string>(Files);
   return null;
  } catch(Exception ex) {
   try {Log.Write("Einstellungen","Einstellungen nicht gespeichert: "+ex.Message);} catch {}
   return ex.Message;
  } finally {
   if(mutex!=null) {
    if(owned)try {mutex.ReleaseMutex();} catch {}
    mutex.Dispose();
   }
  }
 }

 const int MaxBytes=1024*1024;
 static Dictionary<string,string> baseline; // Stand beim Einlesen bzw. letzten Speichern (je Gruppe)
 static List<string> baselineFiles;          // gemerkte Verbindungen zu diesem Stand

 // Steht die Verbindung in der Einstellungsdatei (Stand beim Einlesen bzw. letzten erfolgreichen Speichern)?
 public static bool IsRemembered(string file){return baselineFiles!=null&&baselineFiles.Contains(file,StringComparer.OrdinalIgnoreCase);}

 // Aktuelle Liste aus der Datei (disk) ohne die seit dem Ausgangsstand selbst entfernten und mit den selbst
 // hinzugefügten Verbindungen (mine); Groß-/Kleinschreibung zählt nicht. Bei mehr als MaxFiles fallen die ältesten
 // (vorne) weg, wie beim Merken im Hauptfenster.
 static List<string> MergeFiles(List<string> baseFiles,List<string> mine,List<string> disk) {
  var cmp=StringComparer.OrdinalIgnoreCase;
  var result=disk.Where(x=>!(baseFiles.Contains(x,cmp)&&!mine.Contains(x,cmp))).ToList();
  foreach(string f in mine)
   if(!baseFiles.Contains(f,cmp)&&!result.Contains(f,cmp))result.Add(f);
  while(result.Count>MaxFiles)result.RemoveAt(0);
  return result;
 }

 // Alle Gruppen in der Reihenfolge der Datei als INI-Text
 static string JoinGroups(Dictionary<string,string> groups) {
  var text=new StringBuilder();
  foreach(string g in Groups)text.Append(groups[g]);
  return text.ToString();
 }

 static string FilesFragment(List<string> files) {
  var f=new StringBuilder();
  foreach(string file in files)f.Append("Datei=").Append(Clean(file)).Append("\r\n");
  return f.ToString();
 }
 // Gruppen in der Reihenfolge der Datei; eine Gruppe wird als Ganzes übernommen, außer den gemerkten Verbindungen
 // ("Datei", MergeFiles)
 static readonly string[] Groups={"UpdateAuto","UpdateLast","UpdateAutoInstall","Sprache","Fenster","FensterPositionMerken","Datei","Zuletzt"};

 // Aktueller Stand als INI-Text je Gruppe
 static Dictionary<string,string> Capture() {
  var d=new Dictionary<string,string>(StringComparer.Ordinal);
  d["UpdateAuto"]="UpdateAuto="+(Auto?"1":"0")+"\r\n";
  d["UpdateLast"]=Last!=DateTime.MinValue?"UpdateLast="+Last.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture)+"\r\n":"";
  d["UpdateAutoInstall"]="UpdateAutoInstall="+(AutoInstall?"1":"0")+"\r\n";
  d["Sprache"]="Sprache="+L.ParseSetting(Language)+"\r\n";
  var w=new StringBuilder();
  if(WindowLayout>0) {
   w.Append("FensterLayout=").Append(WindowLayout.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
   w.Append("FensterBreite=").Append(WindowWidth.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
   w.Append("FensterHoehe=").Append(WindowHeight.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
   w.Append("FensterSkalierung=").Append(WindowScale.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
   w.Append("FensterMaximiert=").Append(WindowMaximized?"1":"0").Append("\r\n");
   w.Append("FensterBildschirm=").Append(Clean(WindowScreen)).Append("\r\n");
   w.Append("FensterX=").Append(WindowX.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
   w.Append("FensterY=").Append(WindowY.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
  }
  d["Fenster"]=w.ToString();
  d["FensterPositionMerken"]="FensterPositionMerken="+(WindowRememberPosition?"1":"0")+"\r\n";
  d["Datei"]=FilesFragment(Files);
  d["Zuletzt"]=String.IsNullOrEmpty(LastFile)?"":"Zuletzt="+Clean(LastFile)+"\r\n";
  return d;
 }

 // Standardwerte (vor dem Einlesen einer Datei)
 static void Reset() {
  Auto=true;AutoInstall=false;Last=DateTime.MinValue;Files.Clear();LastFile=null;Language=L.AutoSetting;
  WindowWidth=WindowHeight=WindowScale=WindowX=WindowY=WindowLayout=0;
  WindowMaximized=WindowRememberPosition=false;WindowScreen="";
 }

 static void Parse(IEnumerable<string> lines) {
  foreach(string line in lines) {
   int i=line.IndexOf('=');
   if(i<1)continue;
   string key=line.Substring(0,i).Trim(),value=line.Substring(i+1).Trim();
   if(key.Equals("UpdateAuto",StringComparison.OrdinalIgnoreCase))Auto=value!="0";
   else if(key.Equals("Datei",StringComparison.OrdinalIgnoreCase)) {
    if(value.Length>0&&Files.Count<MaxFiles&&!Files.Contains(value,StringComparer.OrdinalIgnoreCase))Files.Add(value);
   }
   else if(key.Equals("Zuletzt",StringComparison.OrdinalIgnoreCase))LastFile=value.Length>0?value:null;
   else if(key.Equals("UpdateAutoInstall",StringComparison.OrdinalIgnoreCase))AutoInstall=value=="1";
   else if(key.Equals("Sprache",StringComparison.OrdinalIgnoreCase))Language=L.ParseSetting(value);
   else if(key.Equals("FensterBreite",StringComparison.OrdinalIgnoreCase))WindowWidth=Int(value);
   else if(key.Equals("FensterHoehe",StringComparison.OrdinalIgnoreCase))WindowHeight=Int(value);
   else if(key.Equals("FensterSkalierung",StringComparison.OrdinalIgnoreCase))WindowScale=Int(value);
   else if(key.Equals("FensterX",StringComparison.OrdinalIgnoreCase))WindowX=Int(value);
   else if(key.Equals("FensterY",StringComparison.OrdinalIgnoreCase))WindowY=Int(value);
   else if(key.Equals("FensterLayout",StringComparison.OrdinalIgnoreCase))WindowLayout=Int(value);
   else if(key.Equals("FensterMaximiert",StringComparison.OrdinalIgnoreCase))WindowMaximized=value=="1";
   else if(key.Equals("FensterPositionMerken",StringComparison.OrdinalIgnoreCase))WindowRememberPosition=value=="1";
   else if(key.Equals("FensterBildschirm",StringComparison.OrdinalIgnoreCase))WindowScreen=value;
   else if(key.Equals("UpdateLast",StringComparison.OrdinalIgnoreCase)) {
    DateTime d;
    if(DateTime.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out d))Last=d;
   }
  }
 }

 // Gemeinsame Sperre aller Instanzen dieses Benutzers für die Einstellungsdatei. Mit Zugriff für das eigene Konto,
 // damit auch eine normale Instanz die Sperre öffnen kann, die eine Instanz mit Administratorrechten angelegt hat.
 static Mutex SettingsMutex() {
  string name="Local\\RDP-Pilot-Einstellungen";
  var user=System.Security.Principal.WindowsIdentity.GetCurrent().User;
  var sec=new System.Security.AccessControl.MutexSecurity();
  sec.AddAccessRule(new System.Security.AccessControl.MutexAccessRule(user,
   System.Security.AccessControl.MutexRights.Synchronize|System.Security.AccessControl.MutexRights.Modify,
   System.Security.AccessControl.AccessControlType.Allow));
  bool created;
  try {return new Mutex(false,name,out created,sec);}
  catch(UnauthorizedAccessException) {
   return Mutex.OpenExisting(name,System.Security.AccessControl.MutexRights.Synchronize|System.Security.AccessControl.MutexRights.Modify);
  }
 }

 // Über SafeFile: Hilfsdatei mit Zufallsnamen, exklusiv offen bis zum Umbenennen über denselben Handle.
 // Beim Schreiben gilt dieselbe Größengrenze wie beim Lesen.
 static void WriteAtomic(string path,string text) {
  byte[] data=new UTF8Encoding(false).GetBytes(text);
  if(data.Length>MaxBytes)throw new IOException("Einstellungen größer als "+(MaxBytes/1024)+" KB.");
  SafeFile.WriteBytes(path,data,check:true);
 }

 static int Int(string value) {
  int v;
  return Int32.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out v)?v:0;
 }
 // Gerätename ohne Zeilenumbrüche (eine Zeile je Eintrag)
 static string Clean(string value){return (value??"").Replace("\r","").Replace("\n","");}
}

// Fragt nur die öffentliche GitHub-Schnittstelle ab (ohne Anmeldung, es werden keine Daten übertragen).
// Selbst-Update nach den Globalen Richtlinien (Updates › Prüfung, Selbst-Update, Signierte Updates),
// Referenz Dock Pilot (UpdateCheck.cs): Installiert wird nur ein Release, dessen Manifest mit dem Schlüssel des
// Herausgebers signiert ist. Das Skript liegt als Datei im Arbeitsordner und wird über einen Lader mit SHA-256-Prüfung
// gestartet (-EncodedCommand); es prüft Signatur und Prüfsumme selbst noch einmal (erhöht in einem geschützten
// Arbeitsordner unter ProgramData), ersetzt nur EXE und Liesmich atomar mit Journal und Rücksicherung.
static class UpdateCheck {
 public const string Repo="WestMc002/RDP-Pilot";
 public const string ReleasesPage="https://github.com/"+Repo+"/releases";
 const string Api="https://api.github.com/repos/"+Repo+"/releases/latest";

 // Keine Prüfung bei Vorschaubildern und Screenshots
 public static bool Disabled;

 // Arbeitsordner für Download und Hilfsskript
 public static string Folder {get {return Path.Combine(Path.GetTempPath(),"RDP-Pilot-Update");}}
 // Ergebnis bis 1.55: eine gemeinsame Datei für alle Installationen (nur noch für den Neustart nach einem Update,
 // das ein 1.55-Skript ausgeführt hat)
 public static string LogFile {get {return Path.Combine(Folder,"Update.log");}}
 // Ergebnis ab 1.56: je Installationsziel und Versuch eine eigene Datei; die Versuchskennung (32 Hex-Zeichen) gibt
 // der Neustart mit --nach-update an RDP Pilot weiter
 static string LogFor(string attemptId){return Path.Combine(BaseFor(attemptId),"Update-"+TargetId+"-"+attemptId+".log");}
 // Startbestätigung für den Neustarthelfer: Prozess-ID des erhöhten Skripts oder "ABBRUCH"
 static string StartFileFor(string attemptId){return Path.Combine(BaseFor(attemptId),TargetId+"-"+attemptId+".start");}
 // Bereitschaft des Neustarthelfers und Freigabe für das erhöhte Skript (je Versuch)
 static string ReadyFileFor(string attemptId){return Path.Combine(BaseFor(attemptId),TargetId+"-"+attemptId+".bereit");}
 static string ReleaseFileFor(string attemptId){return Path.Combine(BaseFor(attemptId),TargetId+"-"+attemptId+".freigabe");}
 static string AckFileFor(string attemptId){return Path.Combine(BaseFor(attemptId),TargetId+"-"+attemptId+".empfangen");}

 // --- Vorbereitung mit Administratorrechten (ab 1.83, globale Vorgabe vom 22.12.2026, Vorlage WindowGrid) ---
 // Läuft RDP Pilot selbst mit Administratorrechten (nur AlwaysElevated), schreibt es für ein Update nichts in den
 // Temp-Ordner: Er kann umgeleitet sein. Paket, Manifest, Skript, Steuerdateien und Ergebnis liegen dann in einem eigenen
 // Ordner je Versuch direkt unter %ProgramData%, den nur Administratoren und SYSTEM öffnen können. Niemand mit weniger
 // Rechten kann ihn austauschen, deshalb genügen darin gewöhnliche Pfade.
 // Der Name darf nicht mit "RDP-Pilot-Update-" beginnen: Solche Ordner räumt das Update-Skript auf.
 static string PrepPrefix {get {return "RDP-Pilot-Vorbereitung-"+TargetId+"-";}}
 static string PrepFolder(string attemptId) {
  return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),PrepPrefix+attemptId);
 }

 // Ordner für Steuerdateien und Ergebnis eines Versuchs: normal der Temp-Ordner, erhöht der geschützte
 static string BaseFor(string attemptId){return IsElevated?PrepFolder(attemptId):Folder;}

 // Geschützten Ordner dieses Versuchs anlegen, gleich mit den Rechten; ältere als ein Tag vorher entfernen
 static string CreatePrepFolder(string attemptId) {
  string root=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
  try {
   foreach(string old in Directory.GetDirectories(root,PrepPrefix+"*"))
    if(Directory.GetLastWriteTimeUtc(old)<DateTime.UtcNow.AddDays(-1))DeletePrepFolder(old);
  } catch {}
  var admins=new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid,null);
  var system=new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid,null);
  var security=new System.Security.AccessControl.DirectorySecurity();
  security.SetAccessRuleProtection(true,false);
  security.SetOwner(admins);
  foreach(var sid in new[]{admins,system})
   security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(sid,System.Security.AccessControl.FileSystemRights.FullControl,
    System.Security.AccessControl.InheritanceFlags.ContainerInherit|System.Security.AccessControl.InheritanceFlags.ObjectInherit,
    System.Security.AccessControl.PropagationFlags.None,System.Security.AccessControl.AccessControlType.Allow));
  string dir=PrepFolder(attemptId);
  if(Directory.Exists(dir)||File.Exists(dir))throw new IOException(dir);
  Directory.CreateDirectory(dir,security);
  if(!IsProtectedFolder(dir))throw new IOException(dir);
  return dir;
 }

 // Geschützt heißt: keine Verknüpfung, Besitzer Administratoren oder SYSTEM, keine geerbten Rechte und Zugriff nur für
 // diese beiden. (Unter %ProgramData% darf jeder Ordner anlegen, und geerbte Rechte erlauben dort Benutzern das Schreiben.)
 static bool IsProtectedFolder(string dir){return WithProtectedFolder(dir,null);}

 // Besitzer und Rechte am geöffneten Ordner prüfen, nicht über den Pfad. Solange er offen ist (Löschen nicht
 // freigegeben), kann ihn niemand umbenennen oder austauschen; work läuft in dieser Zeit. Im Zweifel false (ab 1.86).
 static bool WithProtectedFolder(string dir,Action work) {
  // LIST_DIRECTORY | READ_ATTRIBUTES | READ_CONTROL; Lesen und Schreiben freigegeben; OPEN_EXISTING;
  // BACKUP_SEMANTICS | OPEN_REPARSE_POINT (eine Verknüpfung selbst öffnen)
  using(var h=CreateFile(dir,0x20081,3,IntPtr.Zero,3,0x02200000,IntPtr.Zero)) {
   if(h.IsInvalid)return false;
   const int OwnerAndDacl=5;
   int size;
   GetKernelObjectSecurity(h,OwnerAndDacl,null,0,out size);
   if(size<=0||size>65536)return false;
   var data=new byte[size];
   if(!GetKernelObjectSecurity(h,OwnerAndDacl,data,size,out size))return false;
   if(!OnlyAdmins(new System.Security.AccessControl.RawSecurityDescriptor(data,0)))return false;
   // ab hier kann nur noch ein Administrator den Ordner ändern, der Pfad ist also verlässlich
   if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return false;
   if(work!=null)work();
   return true;
  }
 }
 static bool OnlyAdmins(System.Security.AccessControl.RawSecurityDescriptor sd) {
  if(!IsAdminSid(sd.Owner)||sd.DiscretionaryAcl==null)return false; // ohne Liste darf jeder alles
  if((sd.ControlFlags&System.Security.AccessControl.ControlFlags.DiscretionaryAclProtected)==0)return false;
  foreach(System.Security.AccessControl.GenericAce ace in sd.DiscretionaryAcl) {
   var common=ace as System.Security.AccessControl.CommonAce;
   if(common==null)return false;
   if(common.AceQualifier!=System.Security.AccessControl.AceQualifier.AccessDenied&&!IsAdminSid(common.SecurityIdentifier))return false;
  }
  return true;
 }
 static bool IsAdminSid(System.Security.Principal.SecurityIdentifier sid) {
  return sid!=null&&(sid.IsWellKnown(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid)||sid.IsWellKnown(System.Security.Principal.WellKnownSidType.LocalSystemSid));
 }
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="CreateFileW")]
 static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
 [DllImport("advapi32.dll",SetLastError=true)]
 static extern bool GetKernelObjectSecurity(Microsoft.Win32.SafeHandles.SafeFileHandle handle,int information,byte[] descriptor,int length,out int needed);

 // Inhalt löschen, während der geprüfte Ordner offen ist, danach den leeren Ordner. Ist er nicht eindeutig geschützt,
 // bleibt er liegen.
 static void DeletePrepFolder(string dir) {
  try {
   if(!Directory.Exists(dir))return;
   bool own=WithProtectedFolder(dir,()=>{
    foreach(string d in Directory.GetDirectories(dir))Directory.Delete(d,true);
    foreach(string f in Directory.GetFiles(dir))File.Delete(f);
   });
   if(own)Directory.Delete(dir,false);
  } catch {}
 }

 // Startzeit dieser Instanz (UTC-Ticks): Skripte erkennen die alte Instanz an Prozess-ID und Startzeit
 // Startzeit der eigenen Instanz in UTC-Ticks, ab 1.71 über GetProcessTimes wie in den Skripten (Get-PidStartTicks),
 // damit beide Seiten denselben Wert bilden (globale Vorgabe vom 08.12.2026); 0 = nicht lesbar
 static long ProcessStartTicks {
  get {
   try {
    long c,e,k,u;
    using(var self=Process.GetCurrentProcess())
     if(GetProcessTimes(self.Handle,out c,out e,out k,out u)&&c>0)return DateTime.FromFileTimeUtc(c).Ticks;
   } catch {}
   return 0;
  }
 }
 // Regex-Prüfungen fremder Daten (Journal, Manifest, Befehlszeile) mit Zeitlimit: Eine Zeitüberschreitung gilt als
 // "nicht eindeutig prüfbar" und führt zur Ablehnung (kein Treffer). Muster ohne überlappende Alternativen.
 internal static readonly TimeSpan RxTimeout=TimeSpan.FromMilliseconds(250);
 internal static Match Rx(string input,string pattern) {
  try {return Regex.Match(input??"",pattern,RegexOptions.None,RxTimeout);}
  catch(RegexMatchTimeoutException) {return Match.Empty;}
 }
 static bool IsAttemptId(string id){return id!=null&&Rx(id,"^[0-9a-f]{32}$").Success;}

 static string UserAgent {get {return "RDP-Pilot/"+AppInfo.Version;}} // GitHub verlangt einen User-Agent

 static void PrepareTls() {
  try {ServicePointManager.SecurityProtocol|=(SecurityProtocolType)3072;} catch {} // TLS 1.2
 }

 // Fehler mit fester Kurzmeldung (Message) und technischem Originaltext für "Details" (Data["Detail"])
 internal static Exception Fail(string shortText,string detail) {
  var ex=new Exception(shortText??"");
  if(!String.IsNullOrEmpty(detail))ex.Data["Detail"]=detail;
  return ex;
 }

 // Auf GitHub gibt es (noch) keine fertige Version – kein Fehler
 internal sealed class PreReleaseOnlyException:Exception {
  public PreReleaseOnlyException():base("Nur Vorabversionen"){}
 }

 // Neueste Veröffentlichung holen. Wirft bei Netz- oder Formatfehlern mit fester Kurzmeldung
 // ("Nicht erreichbar.", "Keine Verbindung.", "Keine Antwort.", "Zu viele Anfragen.", "Antwort unlesbar.").
 public static UpdateInfo Latest() {
  PrepareTls();
  var req=(HttpWebRequest)WebRequest.Create(Api);
  req.Method="GET";
  req.Timeout=15000;
  req.ReadWriteTimeout=15000;
  req.Accept="application/vnd.github+json";
  req.UserAgent=UserAgent;
  req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
  if(req.Proxy!=null)req.Proxy.Credentials=CredentialCache.DefaultCredentials;
  string text;
  try {
   using(var resp=(HttpWebResponse)req.GetResponse())
   using(var stream=resp.GetResponseStream())text=Encoding.UTF8.GetString(ReadLimited(stream,MaxResponse));
  } catch(WebException ex) {
   var http=ex.Response as HttpWebResponse;
   // 404 bei /releases/latest: es gibt nur Vorabversionen oder noch nichts – kein Fehler
   if(http!=null&&http.StatusCode==HttpStatusCode.NotFound)throw new PreReleaseOnlyException();
   if(http!=null&&(int)http.StatusCode==403)throw Fail("Zu viele Anfragen.",ex.Message);
   switch(ex.Status) {
    case WebExceptionStatus.Timeout:
     throw Fail("Keine Antwort.",ex.Message);
    case WebExceptionStatus.NameResolutionFailure:
    case WebExceptionStatus.ProxyNameResolutionFailure:
    case WebExceptionStatus.ConnectFailure:
     throw Fail("Keine Verbindung.",ex.Message);
   }
   throw Fail("Nicht erreichbar.",ex.Message);
  } catch(InvalidDataException ex) {
   throw Fail("Antwort unlesbar.",ex.Message);
  } catch(IOException ex) {
   throw Fail("Nicht erreichbar.",ex.Message);
  }

  Dictionary<string,object> obj;
  try {obj=MiniJson.Parse(text) as Dictionary<string,object>;}
  catch {obj=null;}
  string tag=obj!=null&&obj.ContainsKey("tag_name")?obj["tag_name"] as string:null;
  string version=(tag??"").TrimStart('v','V').Trim();
  if(Parse(version)==null)throw Fail("Antwort unlesbar.",null);

  var info=new UpdateInfo{Version=version,Url=ReleasesPage};
  string url=obj.ContainsKey("html_url")?obj["html_url"] as string:null;
  // nur Seiten und Downloads des eigenen Repositorys verwenden
  if(url!=null&&url.StartsWith("https://github.com/"+Repo+"/",StringComparison.OrdinalIgnoreCase))info.Url=url;
  // ZIP und signiertes Manifest nur mit den erwarteten Namen und von der Download-Adresse dieses Repositorys
  string wanted=AssetName(version),wantedManifest=ManifestName(version);
  string prefix="https://github.com/"+Repo+"/releases/download/";
  string zipUrl=null,manifestUrl=null;
  long zipSize=0;
  var assets=obj.ContainsKey("assets")?obj["assets"] as List<object>:null;
  if(assets!=null)
   foreach(object o in assets) {
    var a=o as Dictionary<string,object>;
    if(a==null||!a.ContainsKey("name")||!a.ContainsKey("browser_download_url"))continue;
    string name=a["name"] as string,dl=a["browser_download_url"] as string;
    if(dl==null||!dl.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))continue;
    if(String.Equals(name,wanted,StringComparison.Ordinal)) {
     zipUrl=dl;
     object size;
     if(a.TryGetValue("size",out size)&&size is double)zipSize=(long)(double)size;
    }
    else if(String.Equals(name,wantedManifest,StringComparison.Ordinal))manifestUrl=dl;
   }
  string body=obj.ContainsKey("body")?obj["body"] as string:null;
  info.Notes=ExtractNotes(body,"Änderungen");
  info.NotesEn=ExtractNotes(body,"Changes");
  if(zipUrl==null)return info; // kein ZIP: nur die Release-Seite
  // Die Prüfsumme kommt nur aus dem signierten Manifest, nicht von GitHub: Wer das Release austauscht,
  // kann ohne den privaten Schlüssel keine passende Signatur erzeugen.
  if(manifestUrl==null) {
   info.Problem="Nicht signiert.";
   info.ProblemDetail="Im Release fehlt die Signatur ("+wantedManifest+"). RDP Pilot installiert nur signierte Updates.";
   return info;
  }
  byte[] manifest;
  try {manifest=DownloadSmall(manifestUrl,8192);}
  catch(Exception ex) {
   info.Problem="Signatur nicht lesbar.";
   info.ProblemDetail="Die Signatur konnte nicht geladen werden: "+ex.Message;
   return info;
  }
  string sha,detail;
  string problem=CheckManifest(manifest,version,out sha,out detail);
  if(problem!=null){info.Problem=problem;info.ProblemDetail=detail;return info;}
  info.ZipUrl=zipUrl;
  info.ZipSize=zipSize;
  info.Sha256=sha;
  info.Manifest=manifest;
  return info;
 }

 public static string AssetName(string version){return "RDP-Pilot-"+version+".zip";}
 public static string ManifestName(string version){return "RDP-Pilot-"+version+".manifest";}

 // Öffentliche Schlüssel (RSA 3072) des Herausgebers: Haupt- und Reserveschlüssel. Signiert wird mit dem
 // Hauptschlüssel; der Reserveschlüssel ersetzt ihn, falls er verloren geht.
 const string MainKey="<RSAKeyValue><Modulus>tLtylaHt5SgGCrTrEaM0H3Z/UqIQWSL2c3rCpuhZEYnCyJVDIYFCNuLbZ2OeapsJgCttOnwv5djvmpHTcGV6DeFM059O699xepTE0QWKYYM69sCFG4gunH2xh39bM20q9qWbui1Fyy+nN4cqzy26eR7tzXyClAJSS1zCKBuoF1uAtt2c1f1fcCHXdHsjWXZA6Z8OZeiIOizYSfiVHNIJFr8kSFQfnGRaygwp2ta27Hv0z0oKM6Zrvld/vXkgL2um7X1+GV24IzIVT7J8nxmar//yPoc6ugYhgcLjUMBgjwe/5m4REJQFWwntMF1uj5Jf+ehBFZS87kGtSvTykh7mea71JMdLpvAuhicMaP4T8Fr1uTYCPKR4cuiRI+6uogKVOZN23BuZS5iBj1zZkcmopNOXbQupsOkYp2QwejMHoEV7cEc71ZlRqqJed0vBqO8B5H21mrBGJm3kKHxa2QFzY5BZY7ZcC4EG2TZIkC8eZRNUXXmZOdAWGR+aPKeJg7DZ</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
 const string ReserveKey="<RSAKeyValue><Modulus>zY/NkGbkd4IZHMMuGty2WLmQ0hm6lEZBql2v84BPf3NT+rpenfLK0kk7aKfRXgFS1G8tz+tHHd58GhioFFhnXN2syFTUus7u5csblitORGoNjTf9Rlicxw6Ut3hX7tkn2u+2PRKE5xOOL+epZV1YvBgr/W67WTt5RZEyfA0Vgn8llhrXaSD32iVNEzkeY5yy1bvQAmoxAk3KjNcD8Uuia9XP9qs/orDO0giIj/xsfY2D7qp/rkhSaIOnt/+gRWHbjhC/PGPga3dmcIMC1C3X0Z/meg6XgI+zWeXOOxFe8jCVRlaeGDoRJlJJGvg6uzIJlLCQeNxnSEufZCD10e+ex2xx75Gp3bqCvBvr49VXEC+pLxQteQMj2V5tuhq23MtIeSV0huaKZ1SPm1kxFjG5vj/11bo2VCkcx9dhfEBDdsucJqdUecbLJp58Y6smM2Ah4Qh7nILSNHHcpWey100qMN3WdwXsfzPVuRtD1c16KgC3TQIov2/2fGQGUxn1Awox</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

 static readonly string[] ManifestKeys={"Programm","Version","Datei","SHA256","Schluessel","Erstellt"};

 // Manifest prüfen (UTF-8, LF, feste Reihenfolge, letzte Zeile "Signatur=" mit RSA-SHA256/PKCS#1 v1.5 über alle
 // Bytes davor). Rückgabe: null = gültig (dann sha gesetzt), sonst Kurzmeldung; detail erklärt sie.
 public static string CheckManifest(byte[] data,string version,out string sha,out string detail) {
  sha=null;detail=null;
  string Invalid="Signatur ungültig.";
  byte[] marker=Encoding.ASCII.GetBytes("\nSignatur=");
  int at=IndexOf(data,marker);
  if(at<0){detail="Im Manifest fehlt die Zeile „Signatur=“.";return Invalid;}
  byte[] signed=new byte[at+1];
  Array.Copy(data,signed,signed.Length);
  byte[] signature;
  try {signature=Convert.FromBase64String(Encoding.ASCII.GetString(data,at+marker.Length,data.Length-at-marker.Length).Trim());}
  catch {detail="Die Signatur im Manifest ist nicht lesbar.";return Invalid;}
  string[] lines;
  try {lines=new UTF8Encoding(false,true).GetString(signed).Split('\n');}
  catch {detail="Das Manifest ist kein gültiger UTF-8-Text.";return Invalid;}
  if(lines.Length!=ManifestKeys.Length+1||lines[ManifestKeys.Length].Length!=0){detail="Das Manifest hat nicht den erwarteten Aufbau.";return Invalid;}
  var values=new Dictionary<string,string>(StringComparer.Ordinal);
  for(int i=0;i<ManifestKeys.Length;i++) {
   if(!lines[i].StartsWith(ManifestKeys[i]+"=",StringComparison.Ordinal)){detail="Im Manifest fehlt oder steht falsch: "+ManifestKeys[i]+".";return Invalid;}
   values[ManifestKeys[i]]=lines[i].Substring(ManifestKeys[i].Length+1);
  }
  string keyName=values["Schluessel"];
  string keyXml=keyName=="Haupt"?MainKey:keyName=="Reserve"?ReserveKey:null;
  if(keyXml==null){detail="Unbekannter Schlüssel im Manifest: "+keyName;return Invalid;}
  bool ok;
  try {
   // PROV_RSA_AES (24): RSA mit SHA-256 auch unter .NET 4
   using(var rsa=new RSACryptoServiceProvider(new CspParameters(24))) {
    rsa.PersistKeyInCsp=false;
    rsa.FromXmlString(keyXml);
    ok=rsa.VerifyData(signed,"SHA256",signature);
   }
  } catch(Exception ex){detail="Die Signatur konnte nicht geprüft werden: "+ex.Message;return Invalid;}
  if(!ok){detail="Die Signatur passt nicht zum "+keyName+"schlüssel von RDP Pilot. Das Release wurde nicht vom Herausgeber signiert oder nachträglich verändert.";return Invalid;}
  // gültig signiert: Inhalt muss genau zu diesem Programm und dieser Version passen
  if(values["Programm"]!="RDP Pilot"){detail="Das Manifest gehört zu „"+values["Programm"]+"“, nicht zu RDP Pilot.";return Invalid;}
  if(values["Version"]!=version){detail="Das Manifest nennt Version "+values["Version"]+", das Release "+version+".";return Invalid;}
  if(values["Datei"]!=AssetName(version)){detail="Das Manifest nennt die Datei „"+values["Datei"]+"“.";return Invalid;}
  if(!Rx(values["SHA256"],"^[0-9a-f]{64}$").Success){detail="Die Prüfsumme im Manifest ist ungültig.";return Invalid;}
  sha=values["SHA256"].ToUpperInvariant();
  return null;
 }

 static int IndexOf(byte[] data,byte[] pattern) {
  for(int i=0;i+pattern.Length<=data.Length;i++) {
   int j=0;
   while(j<pattern.Length&&data[i+j]==pattern[j])j++;
   if(j==pattern.Length)return i;
  }
  return -1;
 }

 // Kleine Datei laden (höchstens max Bytes)
 static byte[] DownloadSmall(string url,int max) {
  var req=(HttpWebRequest)WebRequest.Create(url);
  req.UserAgent=UserAgent;
  req.Timeout=15000;
  req.ReadWriteTimeout=15000;
  if(req.Proxy!=null)req.Proxy.Credentials=CredentialCache.DefaultCredentials;
  using(var resp=(HttpWebResponse)req.GetResponse())
  using(var stream=resp.GetResponseStream())return ReadLimited(stream,max);
 }

 // Antwort der Schnittstelle höchstens 1 MB (eine Release-Antwort hat wenige Kilobyte)
 const int MaxResponse=1024*1024;
 // Obergrenze für das Update-ZIP (RDP Pilot selbst ist unter 1 MB)
 const long MaxZip=64L*1024*1024;

 // Textdatei mit Größengrenze lesen: einmal öffnen (FileShare.Read) und die Grenze beim Lesen durchsetzen, nicht
 // erst die Größe prüfen und danach erneut öffnen. Zu groß: InvalidDataException. Zeilen wie File.ReadAllLines.
 internal static string[] ReadLinesLimited(string path,int max) {
  string text;
  using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
   text=new UTF8Encoding(false).GetString(ReadLimited(fs,max));
  if(text.Length>0&&text[0]=='\uFEFF')text=text.Substring(1);
  var lines=new List<string>();
  using(var reader=new StringReader(text)) {
   string line;
   while((line=reader.ReadLine())!=null)lines.Add(line);
  }
  return lines.ToArray();
 }

 // Stream lesen, höchstens max Bytes – sonst Abbruch
 static byte[] ReadLimited(Stream stream,int max) {
  using(var ms=new MemoryStream()) {
   var buf=new byte[8192];
   int n;
   while((n=stream.Read(buf,0,buf.Length))>0) {
    ms.Write(buf,0,n);
    if(ms.Length>max)throw new InvalidDataException("Antwort größer als "+(max/1024)+" KB.");
   }
   return ms.ToArray();
  }
 }

 // Datei laden und beim Lesen auf max Bytes begrenzen (danach Abbruch, Datei weg)
 static void DownloadLimited(string url,string file,long max,Action<int> progress) {
  var req=(HttpWebRequest)WebRequest.Create(url);
  req.UserAgent=UserAgent;
  req.Timeout=30000;
  req.ReadWriteTimeout=30000;
  if(req.Proxy!=null)req.Proxy.Credentials=CredentialCache.DefaultCredentials;
  bool ok=false;
  try {
   using(var resp=(HttpWebResponse)req.GetResponse()) {
    if(resp.ContentLength>max)throw new Exception("Das Update ist größer als erwartet.");
    long expected=resp.ContentLength>0?resp.ContentLength:max;
    using(var stream=resp.GetResponseStream())
    using(var fs=new FileStream(file,FileMode.CreateNew,FileAccess.Write)) {
     var buf=new byte[81920];
     long total=0;
     int n,last=-1;
     while((n=stream.Read(buf,0,buf.Length))>0) {
      total+=n;
      if(total>max)throw new Exception("Das Update ist größer als erwartet.");
      fs.Write(buf,0,n);
      int percent=(int)Math.Min(100,total*100/Math.Max(1,expected));
      if(progress!=null&&percent!=last){last=percent;progress(percent);}
     }
    }
   }
   ok=true;
  } finally {
   if(!ok)try {File.Delete(file);} catch {}
  }
 }

 static string Sha256(string file) {
  using(var s=File.OpenRead(file))
  using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(s)).Replace("-","");
 }

 // true, wenn die Version neuer als die laufende ist
 public static bool IsNewer(string version) {
  Version a=Parse(version),b=Parse(AppInfo.Version);
  return a!=null&&b!=null&&a>b;
 }

 static Version Parse(string v) {
  Version r;
  return System.Version.TryParse(v??"",out r)?r:null;
 }

 // Warum nicht installiert wird (null = kann installiert werden):
 // - im Projektordner (mit Erstellen.bat): dort entsteht die EXE beim Bauen
 // - RDP Pilot läuft selbst mit Administratorrechten, obwohl es auf diesem System normale Rechte gibt: dann startet es
 //   sich mit normalen Rechten neu ("--aktualisieren", RestartUnelevated) und installiert dort (ElevatedText). Ohne
 //   normale Rechte (AlwaysElevated) wird mit Administratorrechten aktualisiert, aber immer über den geschützten
 //   Arbeitsordner unter ProgramData.
 // - ein früheres Update wurde nicht abgeschlossen (PendingText): erst wiederherstellen (OfferRepair)
 public static string InstallBlocker() {
  if(InProjectFolder)
   return "Im Projektordner (mit Erstellen.bat) wird nicht automatisch aktualisiert – dort entsteht die EXE beim Erstellen.";
  if(IsElevated) {
   ShellRights rights=ShellRightsNow();
   if(rights==ShellRights.Normal)return ElevatedText;      // mit normalen Rechten neu starten
   if(rights==ShellRights.Unknown)return UnclearText;     // ungeklärt: nicht erhöht installieren
   if(rights==ShellRights.OtherUser)return OtherUserText; // anderes Konto: in diesem Konto normal starten
  }
  if(PendingRestore()!=null)return PendingText;
  return null;
 }

 // Gründe als deutscher Text (Vergleich und Fehlerprotokoll); angezeigt über L.T in der eingestellten Sprache
 public static string OtherUserText {get {return "RDP Pilot läuft gerade mit Administratorrechten eines anderen Benutzerkontos. Bitte RDP Pilot in diesem Benutzerkonto normal starten und dann aktualisieren.";}}
 public static string UnclearText {get {return "RDP Pilot läuft gerade mit Administratorrechten, und es lässt sich nicht sicher feststellen, ob dieses Konto auch normale Rechte hat. Bitte RDP Pilot normal starten und dann aktualisieren.";}}
 public static string ElevatedText {get {return "RDP Pilot läuft gerade mit Administratorrechten. Bitte RDP Pilot normal starten und dann aktualisieren.";}}

 // Steht dem Update nur im Weg, dass RDP Pilot mit Administratorrechten läuft (und es normale Rechte gibt)? Dann
 // startet es sich mit normalen Rechten neu und installiert dort.
 public static bool OnlyElevationBlocks(UpdateInfo r) {
  if(r==null||r.Problem!=null||String.IsNullOrEmpty(r.ZipUrl)||String.IsNullOrEmpty(r.Sha256))return false;
  return InstallBlocker()==ElevatedText;
 }

 // RDP Pilot mit normalen Rechten neu starten ("--aktualisieren <Prozess-ID> <Kennung>"): Der Explorer der
 // Windows-Oberfläche startet das Programm wie bei einem Doppelklick (IShellDispatch2.ShellExecute über das
 // Desktop-Fenster), also mit dessen normalen Rechten. Kein Kopieren oder Verwenden fremder Token (bis 1.63
 // DuplicateTokenEx/CreateProcessWithTokenW; dieses Muster lösten Virenscanner bei einem anderen Programm als Fehlalarm
 // aus, Vorgabe vom 29.11.2026). Gestartet wird nur, wenn die Oberfläche nachweislich mit normalen Rechten im eigenen
 // Benutzerkonto läuft.
 // Updateauftrag ab 1.69 (Befund P3 vom 07.12.2026, Globale Richtlinien › Selbst-Update, Schritt 1; Referenz
 // Fensterpositionen wiederherstellen 2.79): Diese Instanz legt vor dem Start einen Kanal (Named Pipe, nur eine
 // Verbindung, nur das eigene Benutzerkonto) mit einer einmaligen Kennung an. Die neue Instanz verbindet sich, prüft,
 // dass der Kanal von dieser Instanz (Prozess-ID und dieselbe EXE) stammt, übernimmt den Auftrag und bestätigt ihn
 // (AcceptRestart). Diese Instanz prüft ihrerseits, dass die Gegenseite dieselbe EXE ist, und beendet sich nur nach
 // der Bestätigung (zusammen mit dem Start höchstens 10 s). Bis 1.68 genügte irgendeine neu gestartete Instanz
 // derselben EXE (NewInstanceRunning), und "--aktualisieren" installierte ohne Auftrag einer alten Instanz.
 // Die neue Instanz installiert erst nach dem bestätigten Ende genau dieser Instanz (WaitForOldInstance) ohne weitere
 // Rückfrage und startet sich nie erneut um.
 // Ab 1.70 (globale Vorgabe vom 07.12.2026, Vorlage Dock Pilot 1.97): Der Auftrag nennt Version und SHA-256 aus dem
 // signierten Manifest des Release, dem der Benutzer zugestimmt hat (bzw. das das automatische Update gewählt hat);
 // die neue Instanz installiert ohne Rückfrage nur genau dieses Release (MainForm.ApprovedVersion/ApprovedSha256),
 // bei einem anderen fragt sie erneut.
 public static bool RestartUnelevated(UpdateInfo release) {
  if(release==null||!IsOrderVersion(release.Version)||!IsOrderSha(release.Sha256)) {
   Log.Write("Update","Kein Neustart mit normalen Rechten – Version oder Prüfsumme des Updates fehlen.");
   return false;
  }
  try {
   ShellRights rights=ShellRightsNow();
   if(rights!=ShellRights.Normal) {
    Log.Write("Update",rights==ShellRights.OtherUser
     ?"Kein Neustart mit normalen Rechten – die Windows-Oberfläche gehört einem anderen Benutzerkonto."
     :"Kein Neustart mit normalen Rechten – die Windows-Oberfläche läuft nicht nachweislich mit normalen Rechten.");
    return false;
   }
   string exe=Application.ExecutablePath;
   int self=Process.GetCurrentProcess().Id;
   string token=Guid.NewGuid().ToString("N");
   string args="--aktualisieren "+self.ToString(CultureInfo.InvariantCulture)+" "+token;
   System.IO.Pipes.NamedPipeServerStream pipe;
   try {pipe=CreateRestartPipe(token);}
   catch(Exception ex) {
    Log.Write("Update","Kein Neustart mit normalen Rechten – Kanal für den Updateauftrag nicht angelegt: "+ex.Message);
    return false;
   }
   using(pipe) {
    var timer=Stopwatch.StartNew();
    ShellExecuteAsDesktop(exe,args,Path.GetDirectoryName(exe),10000);
    // Auftrag übergeben und Bestätigung abwarten (zusammen mit dem Start höchstens 10 s, mindestens 5 s)
    string problem=HandOverRestart(pipe,token,self,release.Version,release.Sha256.ToLowerInvariant(),
     Math.Max(5000,10000-(int)timer.ElapsedMilliseconds));
    if(problem==null) {
     Log.Write("Update","Mit normalen Rechten neu gestartet, die neue Instanz hat den Updateauftrag übernommen.");
     return true;
    }
    Log.Write("Update","Neustart mit normalen Rechten nicht bestätigt – "+problem+".");
    return false;
   }
  } catch(Exception ex) {Log.Write("Update",ex);return false;}
 }

 // Neustart mit normalen Rechten ohne Updateauftrag, z. B. zum Speichern im Netzwerk: nur möglich, wenn die
 // Windows-Oberfläche nachweislich mit normalen Rechten unter demselben Benutzerkonto läuft
 public static bool CanStartNormally {get {return ShellRightsNow()==ShellRights.Normal;}}
 public static bool StartNormally(string rdpFile) {
  try {
   if(!CanStartNormally)return false;
   string exe=Application.ExecutablePath;
   string args=String.IsNullOrEmpty(rdpFile)?"":"\""+rdpFile+"\"";
   ShellExecuteAsDesktop(exe,args,Path.GetDirectoryName(exe),10000);
   return true;
  } catch(Exception ex) {Log.Write("Neustart",ex);return false;}
 }

 // Datei, Ordner oder Internetseite aus einer Instanz mit Administratorrechten über die Windows-Oberfläche öffnen (ab
 // 1.87). Nur, wenn sie nachweislich unter demselben Konto läuft: normal oder, auf Systemen ohne normale Rechte, selbst
 // erhöht. Sonst nichts öffnen. Rückgabe: null = übergeben, sonst der Grund in der Sprache der Oberfläche.
 internal static string OpenByShell(string target) {
  try {
   ShellRights rights=ShellRightsNow();
   if(rights==ShellRights.OtherUser)return L.T("RDP Pilot läuft unter einem anderen Benutzerkonto als die Windows-Oberfläche.");
   if(rights!=ShellRights.Normal&&rights!=ShellRights.Elevated)return L.T("Die Rechte der Windows-Oberfläche ließen sich nicht feststellen.");
   // Ordner mit \ am Ende: sonst könnte Windows eine gleichnamige EXE daneben starten
   if(Directory.Exists(target)&&!target.EndsWith("\\",StringComparison.Ordinal))target+="\\";
   AllowSetForegroundWindow(-1); // das neue Fenster darf nach vorne
   ShellExecuteAsDesktop(target,"","",10000);
   return null;
  } catch(Exception ex) {return L.Message(ex.GetBaseException());}
 }
 [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

 // Updateauftrag über eine Named Pipe (ab 1.69, Version und Prüfsumme ab 1.70)
 // Zeile 1 (alte → neue Instanz): "<RestartOrder> <Kennung> <Prozess-ID der alten Instanz> <Version> <SHA-256>"
 //   (Version und SHA-256 aus dem signierten Manifest des zugestimmten Release)
 // Zeile 2 (neue → alte Instanz): "OK <Kennung>"
 const string RestartOrder="RDP-PILOT-UPDATEAUFTRAG-2";

 // Version im Auftrag: 2 bis 4 Zahlen mit Punkten, höchstens 32 Zeichen
 static bool IsOrderVersion(string v) {
  return v!=null&&v.Length<=32&&Rx(v,"^[0-9]{1,9}(\\.[0-9]{1,9}){1,3}$").Success;
 }
 // Prüfsumme im Auftrag: SHA-256 als 64 Hex-Zeichen (Groß- oder Kleinschreibung)
 static bool IsOrderSha(string sha) {
  return sha!=null&&sha.Length==64&&Rx(sha,"^[0-9a-fA-F]{64}$").Success;
 }
 static string RestartPipeName(string token){return "RDP-Pilot-Updateauftrag-"+token;}

 // Kanal der alten Instanz: nur eine Instanz (gibt es den Namen schon, schlägt das Anlegen fehl), Zugriff nur für das
 // eigene Benutzerkonto. Ohne diese Freigabe dürfte die neue Instanz mit normalen Rechten den Kanal der erhöhten nicht
 // öffnen.
 static System.IO.Pipes.NamedPipeServerStream CreateRestartPipe(string token) {
  var user=System.Security.Principal.WindowsIdentity.GetCurrent().User;
  if(user==null)throw new InvalidOperationException("Benutzerkonto nicht lesbar.");
  var sec=new System.IO.Pipes.PipeSecurity();
  sec.AddAccessRule(new System.IO.Pipes.PipeAccessRule(user,
   System.IO.Pipes.PipeAccessRights.ReadWrite|System.IO.Pipes.PipeAccessRights.Synchronize,
   System.Security.AccessControl.AccessControlType.Allow));
  return new System.IO.Pipes.NamedPipeServerStream(RestartPipeName(token),System.IO.Pipes.PipeDirection.InOut,1,
   System.IO.Pipes.PipeTransmissionMode.Byte,System.IO.Pipes.PipeOptions.Asynchronous,256,256,sec);
 }

 // Alte Instanz: auf die neue warten, prüfen, dass sie dieselbe EXE ist, Auftrag senden, Bestätigung lesen.
 // null = übernommen, sonst der Grund (für das Fehlerprotokoll).
 static string HandOverRestart(System.IO.Pipes.NamedPipeServerStream pipe,string token,int self,string version,string sha256,int timeout) {
  var timer=Stopwatch.StartNew();
  IAsyncResult wait=pipe.BeginWaitForConnection(null,null);
  if(!wait.AsyncWaitHandle.WaitOne(timeout))
   return "keine Verbindung der neuen Instanz innerhalb von "+(timeout/1000).ToString(CultureInfo.InvariantCulture)+" Sekunden";
  pipe.EndWaitForConnection(wait);
  uint client;
  if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out client))
   return "Prozess-ID der Gegenseite nicht lesbar (Fehler "+Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture)+")";
  if(!IsThisExe((int)client))
   return "Verbindung von einem anderen Programm (Prozess-ID "+client.ToString(CultureInfo.InvariantCulture)+")";
  string order=RestartOrder+" "+token+" "+self.ToString(CultureInfo.InvariantCulture)+" "+version+" "+sha256;
  string answer=PipeExchange(pipe,order,true,Math.Max(1000,timeout-(int)timer.ElapsedMilliseconds),null);
  if(answer==null)return "keine Bestätigung des Updateauftrags";
  if(answer!="OK "+token)return "unerwartete Antwort der neuen Instanz";
  return null;
 }

 // Neue Instanz nach "--aktualisieren <Prozess-ID> <Kennung>": den Auftrag über den Kanal der alten Instanz übernehmen
 // und bestätigen. Nur wenn das gelingt, wird ohne Rückfrage installiert. Geprüft wird, dass der Kanal von genau der
 // übergebenen Prozess-ID stammt, dass dieser Prozess dieselbe EXE ist und dass der Auftrag Kennung und Prozess-ID
 // enthält. version/sha256: das zugestimmte Release; installiert wird später nur, wenn das dann gefundene Release
 // genau diese Version und Prüfsumme hat. Solange die Verbindung besteht, läuft die alte Instanz noch; ihre Startzeit
 // (startTime) bindet das spätere Warten auf ihr Ende (WaitForOldInstance) an genau diesen Prozess.
 // null = übernommen, sonst der Grund.
 public static string AcceptRestart(int oldPid,string token,out long startTime,out string version,out string sha256) {
  startTime=0;
  version=null;
  sha256=null;
  if(!IsAttemptId(token))return "ohne gültige Kennung";
  if(oldPid<=0||oldPid==Process.GetCurrentProcess().Id)return "ohne gültige Prozess-ID der alten Instanz";
  try {
   using(var pipe=new System.IO.Pipes.NamedPipeClientStream(".",RestartPipeName(token),System.IO.Pipes.PipeDirection.InOut,System.IO.Pipes.PipeOptions.None)) {
    try {pipe.Connect(5000);}
    catch(TimeoutException) {return "kein Updateauftrag der alten Instanz vorhanden";}
    uint server;
    if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out server))
     return "Herkunft des Updateauftrags nicht lesbar (Fehler "+Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture)+")";
    if((int)server!=oldPid)
     return "Updateauftrag nicht von der alten Instanz (Prozess-ID "+server.ToString(CultureInfo.InvariantCulture)+")";
    if(!IsThisExe(oldPid))return "die alte Instanz ist nicht dieses Programm";
    long start=StartFileTime(oldPid);
    if(start<=0)return "Startzeit der alten Instanz nicht lesbar";
    string head=RestartOrder+" "+token+" "+oldPid.ToString(CultureInfo.InvariantCulture)+" ";
    Predicate<string> valid=line=>{
     if(line==null||!line.StartsWith(head,StringComparison.Ordinal))return false;
     string[] rest=line.Substring(head.Length).Split(' ');
     return rest.Length==2&&IsOrderVersion(rest[0])&&IsOrderSha(rest[1]);
    };
    string reply=PipeExchange(pipe,"OK "+token,false,5000,valid);
    if(!valid(reply))return "Updateauftrag nicht übernommen";
    string[] parts=reply.Substring(head.Length).Split(' ');
    startTime=start;
    version=parts[0];
    sha256=parts[1].ToLowerInvariant();
    return null;
   }
  } catch(Exception ex) {return "Updateauftrag nicht übernommen: "+ex.Message;}
 }

 // Eine Zeile austauschen, mit Zeitlimit (danach schließt der Aufrufer den Kanal, das bricht das Lesen ab).
 // sendFirst = true: send schicken, dann eine Zeile lesen und liefern. sendFirst = false: eine Zeile lesen; nur wenn
 // accept sie annimmt, send schicken und warten, bis die Gegenseite sie gelesen hat. Liefert die gelesene Zeile
 // oder null.
 static string PipeExchange(System.IO.Pipes.PipeStream pipe,string send,bool sendFirst,int timeout,Predicate<string> accept) {
  Task<string> t=Task.Run(()=>{
   try {
    byte[] data=Encoding.ASCII.GetBytes(send+"\n");
    if(sendFirst) {
     pipe.Write(data,0,data.Length);
     pipe.Flush();
     return ReadPipeLine(pipe);
    }
    string line=ReadPipeLine(pipe);
    if(line==null||accept==null||!accept(line))return line;
    pipe.Write(data,0,data.Length);
    pipe.Flush();
    pipe.WaitForPipeDrain();
    return line;
   } catch {return null;}
  });
  try {return t.Wait(timeout)?t.Result:null;}
  catch {return null;}
 }

 // Eine Zeile (ASCII, ohne Zeilenende, höchstens 200 Zeichen) lesen; null bei Ende oder zu lang
 static string ReadPipeLine(Stream s) {
  var line=new StringBuilder();
  while(line.Length<200) {
   int b=s.ReadByte();
   if(b<0)return null;
   if(b=='\n')return line.ToString();
   line.Append((char)b);
  }
  return null;
 }

 // Läuft im Prozess mit dieser ID dieselbe EXE (vollständiger Pfad, auch bei Prozessen mit Adminrechten lesbar)?
 static bool IsThisExe(int pid) {
  IntPtr h=OpenProcess(0x1000,false,(uint)pid); // PROCESS_QUERY_LIMITED_INFORMATION
  if(h==IntPtr.Zero)return false;
  try {
   var path=new StringBuilder(1024);
   int size=path.Capacity;
   return QueryFullProcessImageName(h,0,path,ref size)&&
    String.Equals(path.ToString(0,size),Application.ExecutablePath,StringComparison.OrdinalIgnoreCase);
  } finally {CloseHandle(h);}
 }

 // Startzeit eines Prozesses als FILETIME (UTC), wie GetProcessTimes sie liefert; 0 = nicht lesbar
 static long StartFileTime(int pid) {
  IntPtr h=OpenProcess(0x1000,false,(uint)pid);
  if(h==IntPtr.Zero)return 0;
  try {
   long c,e,k,u;
   return GetProcessTimes(h,out c,out e,out k,out u)?c:0;
  } finally {CloseHandle(h);}
 }

 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint clientProcessId);
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint serverProcessId);
 [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
 static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder name,ref int size);

 // Programm über den Explorer der Windows-Oberfläche starten (läuft dann mit dessen Rechten, also normal):
 // ShellWindows → Desktop-Fenster → IShellBrowser → aktive Ansicht → Hintergrund-Objekt → Application (IShellDispatch2)
 // → ShellExecute. Auf einem eigenen STA-Thread, spätes Binden über IDispatch (ohne "dynamic", kein Zusatzverweis).
 static void ShellExecuteAsDesktop(string file,string args,string dir,int timeoutMs) {
  Exception error=null;
  var t=new Thread(()=>{
   try {ShellExecuteAsDesktopSta(file,args,dir);}
   catch(Exception ex) {error=ex;}
  });
  t.SetApartmentState(ApartmentState.STA);
  t.IsBackground=true;
  t.Start();
  if(!t.Join(timeoutMs))throw new TimeoutException("Der Explorer hat den Start nicht rechtzeitig angenommen.");
  if(error!=null)throw error;
 }

 static void ShellExecuteAsDesktopSta(string file,string args,string dir) {
  object windows=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))); // ShellWindows
  try {
   object loc=0x0000; // CSIDL_DESKTOP
   object root=null;  // VT_EMPTY
   int hwnd;
   object desktop=((IShellWindows)windows).FindWindowSW(ref loc,ref root,8 /* SWC_DESKTOP */,out hwnd,1 /* SWFO_NEEDDISPATCH */);
   if(desktop==null)throw new InvalidOperationException("Desktop der Windows-Oberfläche nicht gefunden.");
   var sidBrowser=new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"); // SID_STopLevelBrowser
   var iidBrowser=typeof(IShellBrowser).GUID;
   object browserObj=((IComServiceProvider)desktop).QueryService(ref sidBrowser,ref iidBrowser);
   IShellView view;
   ((IShellBrowser)browserObj).QueryActiveShellView(out view);
   var iidDispatch=new Guid("00020400-0000-0000-C000-000000000046"); // IDispatch
   object background;
   view.GetItemObject(0 /* SVGIO_BACKGROUND */,ref iidDispatch,out background);
   // IShellFolderViewDual.Application → IShellDispatch2.ShellExecute
   object shell=background.GetType().InvokeMember("Application",System.Reflection.BindingFlags.GetProperty,null,background,null);
   shell.GetType().InvokeMember("ShellExecute",System.Reflection.BindingFlags.InvokeMethod,null,shell,
    new object[]{file,args,dir,"open",1 /* SW_SHOWNORMAL */});
  } finally {Marshal.FinalReleaseComObject(windows);}
 }

 [ComImport,Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"),InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
 interface IShellWindows {
  [DispId(0x60020008)]
  [return: MarshalAs(UnmanagedType.IDispatch)]
  object FindWindowSW(ref object pvarLoc,ref object pvarLocRoot,int swClass,out int phwnd,int swfwOptions);
 }

 [ComImport,Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IComServiceProvider {
  [return: MarshalAs(UnmanagedType.IUnknown)]
  object QueryService(ref Guid guidService,ref Guid riid);
 }

 [ComImport,Guid("000214E2-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IShellBrowser {
  void GetWindow(out IntPtr hwnd);                          // IOleWindow
  void ContextSensitiveHelp(bool enter);
  void InsertMenusSB(IntPtr a,IntPtr b);
  void SetMenuSB(IntPtr a,IntPtr b,IntPtr c);
  void RemoveMenusSB(IntPtr a);
  void SetStatusTextSB(IntPtr a);
  void EnableModelessSB(bool a);
  void TranslateAcceleratorSB(IntPtr a,short b);
  void BrowseObject(IntPtr a,uint b);
  void GetViewStateStream(uint a,out IntPtr b);
  void GetControlWindow(uint a,out IntPtr b);
  void SendControlMsg(uint a,uint b,IntPtr c,IntPtr d,out IntPtr e);
  void QueryActiveShellView(out IShellView view);
 }

 [ComImport,Guid("000214E3-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IShellView {
  void GetWindow(out IntPtr hwnd);                          // IOleWindow
  void ContextSensitiveHelp(bool enter);
  void TranslateAccelerator(IntPtr a);
  void EnableModeless(bool a);
  void UIActivate(uint a);
  void Refresh();
  void CreateViewWindow(IntPtr a,IntPtr b,IntPtr c,IntPtr d,out IntPtr e);
  void DestroyViewWindow();
  void GetCurrentInfo(IntPtr a);
  void AddPropertySheetPages(uint a,IntPtr b,IntPtr c);
  void SaveViewState();
  void SelectItem(IntPtr a,uint b);
  void GetItemObject(uint uItem,ref Guid riid,[MarshalAs(UnmanagedType.IDispatch)] out object ppv);
 }

 // Rechte der Windows-Oberfläche (Explorer): Normal = sie läuft mit normalen Rechten im eigenen Konto, Elevated = sie
 // läuft eindeutig selbst erhöht (Benutzerkontensteuerung aus oder eingebautes Konto "Administrator"), Unknown = nicht
 // feststellbar (keine Oberfläche, kein Zugriff, Abfragefehler), OtherUser = sie gehört einem anderen Benutzerkonto
 // (RDP Pilot wurde per UAC mit anderem Konto gestartet). Nur Elevated gibt das Update mit Administratorrechten frei;
 // Unknown und OtherUser sperren es (fail-closed).
 enum ShellRights {Normal,Elevated,Unknown,OtherUser}

 // Das Token der Oberfläche wird nur gelesen (TOKEN_QUERY: Benutzer-SID und Erhöhung), nie kopiert oder verwendet.
 static ShellRights ShellRightsNow() {
  IntPtr proc=IntPtr.Zero,token=IntPtr.Zero,buffer=IntPtr.Zero;
  try {
   IntPtr shell=GetShellWindow();
   if(shell==IntPtr.Zero)return ShellRights.Unknown;
   uint shellPid;
   GetWindowThreadProcessId(shell,out shellPid);
   if(shellPid==0)return ShellRights.Unknown;
   proc=OpenProcess(0x1000,false,shellPid); // PROCESS_QUERY_LIMITED_INFORMATION
   if(proc==IntPtr.Zero)return ShellRights.Unknown;
   if(!OpenProcessToken(proc,0x0008,out token)){token=IntPtr.Zero;return ShellRights.Unknown;} // TOKEN_QUERY
   // Benutzer-SID der Oberfläche (TokenUser) mit dem eigenen Konto vergleichen
   int len;
   GetTokenInformation(token,1,IntPtr.Zero,0,out len);
   if(len<=0||len>=4096)return ShellRights.Unknown;
   buffer=Marshal.AllocHGlobal(len);
   if(!GetTokenInformation(token,1,buffer,len,out len))return ShellRights.Unknown;
   var shellSid=new System.Security.Principal.SecurityIdentifier(Marshal.ReadIntPtr(buffer));
   using(var own=System.Security.Principal.WindowsIdentity.GetCurrent()) {
    if(own.User==null)return ShellRights.Unknown;
    if(!shellSid.Equals(own.User))return ShellRights.OtherUser;
   }
   int elevation;
   if(!GetTokenInformation(token,20,out elevation,4,out len))return ShellRights.Unknown; // TokenElevation
   return elevation!=0?ShellRights.Elevated:ShellRights.Normal;
  } catch {return ShellRights.Unknown;}
  finally {
   if(buffer!=IntPtr.Zero)Marshal.FreeHGlobal(buffer);
   if(token!=IntPtr.Zero)CloseHandle(token);
   if(proc!=IntPtr.Zero)CloseHandle(proc);
  }
 }

 // "--aktualisieren": auf das bestätigte Ende der alten Instanz (Prozess-ID plus Startzeit) warten, höchstens
 // timeoutMs. true = beendet (oder es läuft kein Prozess mehr mit dieser ID bzw. ein anderer mit anderer Startzeit);
 // false = läuft noch oder nicht prüfbar – dann nicht installieren. RDP Pilot hat keine Einzelinstanz-Sperre.
 public static bool WaitForOldInstance(int pid,long startTime,int timeoutMs) {
  if(pid<=0||startTime<=0)return false;
  var until=DateTime.UtcNow.AddMilliseconds(timeoutMs);
  while(true) {
   IntPtr h=OpenProcess(0x00101000,false,(uint)pid); // SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION
   if(h==IntPtr.Zero) {
    int err=Marshal.GetLastWin32Error();
    if(err==87)return true;                    // ERROR_INVALID_PARAMETER: kein Prozess mit dieser ID mehr
    // anderer Fehler (z. B. kein Zugriff): Fehlen des Prozesses ist trotzdem ein sicherer Beweis
    try {if(!Process.GetProcesses().Any(x=>x.Id==pid))return true;} catch {}
    if(DateTime.UtcNow>=until)return false;    // nicht prüfbar
    System.Threading.Thread.Sleep(250);
    continue;
   }
   try {
    long c,e,k,u;
    if(!GetProcessTimes(h,out c,out e,out k,out u))return false;
    if(c!=startTime)return true;               // ID neu vergeben: die alte Instanz ist beendet
    int left=(int)Math.Max(0,(until-DateTime.UtcNow).TotalMilliseconds);
    uint r=WaitForSingleObject(h,(uint)left);
    if(r==0)return true;                       // WAIT_OBJECT_0: beendet
    return false;                              // Zeitüberschreitung oder Fehler
   } finally {CloseHandle(h);}
  }
 }

 // Läuft RDP Pilot mit Administratorrechten auf einem System ohne normale Rechte? Nur wenn die Windows-Oberfläche
 // eindeutig selbst erhöht läuft; ein Abfragefehler zählt nicht (dann bleibt das Update gesperrt, UnclearText).
 // Dann Update und Wiederherstellung mit Administratorrechten, aber nur über den geschützten Arbeitsordner unter
 // ProgramData.
 public static bool AlwaysElevated {
  get {return IsElevated&&ShellRightsNow()==ShellRights.Elevated;}
 }

 [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
 [DllImport("kernel32.dll",SetLastError=true)]
 static extern bool GetProcessTimes(IntPtr process,out long creation,out long exit,out long kernel,out long user);
 [DllImport("kernel32.dll",SetLastError=true)] static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd,out uint pid);
 [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
 [DllImport("advapi32.dll",SetLastError=true)] static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
 [DllImport("advapi32.dll",SetLastError=true)]
 static extern bool GetTokenInformation(IntPtr token,int infoClass,out int info,int length,out int returned);
 [DllImport("advapi32.dll",SetLastError=true)]
 static extern bool GetTokenInformation(IntPtr token,int infoClass,IntPtr info,int length,out int returned);

 // Läuft die EXE im Projektordner (Erstellen.bat daneben)?
 static bool InProjectFolder {get {return File.Exists(Path.Combine(Application.StartupPath,"Erstellen.bat"));}}

 // Läuft RDP Pilot mit Administratorrechten (erhöht gestartet)?
 static bool IsElevated {
  get {
   try {
    using(var id=System.Security.Principal.WindowsIdentity.GetCurrent())
     return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
   } catch {return false;}
  }
 }

 // Schreibprobe mit Zufallsnamen, CreateNew und DeleteOnClose: berührt nie eine vorhandene Datei
 static bool CanWrite(string dir) {
  try {
   string probe=Path.Combine(dir,".schreibprobe-"+Guid.NewGuid().ToString("N")+".tmp");
   using(new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) {}
   return true;
  } catch {return false;}
 }

 // Nur ein Update zur Zeit: von Hand und automatisch teilen sich diese Sperre; sie bleibt nach dem Start des
 // Skripts gesetzt, weil sich das Programm danach beendet. Das Skript hält zusätzlich eine Mutex je Zielordner.
 static int busy;
 public static string Running {get {return "Ein Update läuft bereits.";}}
 public static bool Busy {get {return busy!=0||ScriptRunning();}}

 // Sperre des Update-Skripts: sitzungsübergreifend (Global\) und je Installationsziel, gehalten bis nach dem
 // Dateiaustausch bzw. der Rücksicherung
 static string LockName {get {return @"Global\RDP-Pilot-Update-"+TargetId;}}

 // Kennung des Installationsziels (24 Zeichen der SHA-256 des Programmordners) für Sperre und Arbeitsordner
 static string TargetId {
  get {
   string dir=Path.GetFullPath(Application.StartupPath).TrimEnd('\\').ToUpperInvariant();
   using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(dir))).Replace("-","").Substring(0,24);
  }
 }

 static bool ScriptRunning() {
  try {
   Mutex m;
   if(!Mutex.TryOpenExisting(LockName,out m))return false;
   m.Dispose();
   return true;
  } catch(UnauthorizedAccessException){return true;} // vom Skript mit Administratorrechten oder aus einem anderen Konto
  catch {return false;}
 }

 // Diese Dateien übernimmt das Update aus dem ZIP – sonst nichts
 // Readme.txt (englische Anleitung, ab 1.67) als zusätzliches bekanntes Ziel, wie Liesmich.txt höchstens 1 MB und im Journal
 const string ExeName="RDP Pilot.exe",ManualName="Liesmich.txt",ManualEnName="Readme.txt";

 // ZIP herunterladen, gegen das signierte Manifest prüfen und das Update-Skript starten. Das Skript wartet auf das
 // Programmende, prüft Signatur und Prüfsumme erneut, ersetzt EXE und Liesmich atomar (mit Journal und Rücksicherung)
 // und startet neu. Danach muss der Aufrufer das Programm beenden. Ohne Schreibrechte im Programmordner läuft das
 // Skript mit Administratorrechten in einem geschützten Arbeitsordner; den Neustart übernimmt dann ein zweiter
 // Prozess mit normalen Rechten. Referenz: Dock Pilot ab 1.70 (Update-Logik aus WindowGrid 1.65).
 public static async Task Install(UpdateInfo release,Action<int> progress) {
  if(Interlocked.CompareExchange(ref busy,1,0)!=0)throw new Exception(Running);
  bool started=false;
  try {
   await Task.Run(()=>InstallLocked(release,progress));
   started=true;
  } finally {
   if(!started)Interlocked.Exchange(ref busy,0);
  }
 }

 static void InstallLocked(UpdateInfo release,Action<int> progress) {
  if(release.Problem!=null)throw Fail(release.Problem,release.ProblemDetail);
  if(String.IsNullOrEmpty(release.ZipUrl)||String.IsNullOrEmpty(release.Sha256)||release.Manifest==null)
   throw new Exception(NoZip);
  string blocker=InstallBlocker();
  if(blocker!=null)throw new Exception(blocker);
  if(ScriptRunning())throw new Exception(Running);
  PrepareTls();
  if(!IsElevated)Directory.CreateDirectory(Folder); // erhöht nie in den Temp-Ordner schreiben
  // Aufräumen nur unter der Sperre des Installationsziels; ist sie belegt, läuft gerade ein Update
  if(!WithTargetLock(CleanupLocked))throw new Exception(Running);
  if(PendingRestore()!=null)throw new Exception(PendingText);
  // eigener Arbeitsordner je Versuch; der Name beginnt mit der Zielkennung, damit die Sperrprüfung nur Ordner
  // dieses Installationsziels betrachtet
  string attemptId=Guid.NewGuid().ToString("N");
  // (erhöht: Unterordner des geschützten Ordners, weil der Neustarthelfer ihn am Ende löscht, das Ergebnis aber bleibt)
  string attempt=IsElevated?Path.Combine(CreatePrepFolder(attemptId),"Paket"):Path.Combine(Folder,TargetId+"-"+attemptId);
  Directory.CreateDirectory(attempt);
  string zip=Path.Combine(attempt,AssetName(release.Version));
  // Download begrenzen: höchstens die von GitHub genannte Größe, in jedem Fall höchstens 64 MB
  long limit=MaxZip;
  if(release.ZipSize>0) {
   if(release.ZipSize>MaxZip)throw new Exception("Das Update ist ungewöhnlich groß und wird nicht geladen.");
   limit=release.ZipSize;
  }
  DownloadLimited(release.ZipUrl,zip,limit,progress);
  if(release.ZipSize>0&&new FileInfo(zip).Length!=release.ZipSize) {
   try {File.Delete(zip);} catch {}
   throw new Exception("Download unvollständig.");
  }
  string hash=Sha256(zip);
  if(!String.Equals(hash,release.Sha256,StringComparison.OrdinalIgnoreCase)) {
   try {File.Delete(zip);} catch {}
   throw Fail("Download beschädigt.","Die Prüfsumme (SHA-256) der heruntergeladenen Datei stimmt nicht mit dem signierten Manifest überein.\r\n"+
    "Erwartet: "+release.Sha256+"\r\nErhalten: "+hash);
  }
  string logFile=LogFor(attemptId);
  string exe=Application.ExecutablePath;
  // Ohne normale Rechte (AlwaysElevated) läuft RDP Pilot schon erhöht: dann immer der geschützte Weg, auch wenn die
  // Schreibprobe gelingt (sonst liefe das Skript erhöht mit Arbeitsordner im Temp-Ordner)
  bool elevated=IsElevated||!CanWrite(Path.GetDirectoryName(exe));
  // Erhöht: eigener, nicht vorhersagbarer Arbeitsordner direkt unter ProgramData, den das Skript nur für
  // Administratoren beschreibbar anlegt. Sonst reicht der Arbeitsordner im Temp-Ordner des Benutzers.
  string work=elevated
   ?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"RDP-Pilot-Update-"+TargetId+"-"+Guid.NewGuid().ToString("N"))
   :attempt;
  int pid=Process.GetCurrentProcess().Id;
  // Manifest neben das ZIP legen: Das Skript prüft die Signatur selbst und nimmt die Prüfsumme nur daraus
  string manifestFile=Path.Combine(attempt,ManifestName(release.Version));
  WriteNew(manifestFile,release.Manifest);
  var vars=new StringBuilder();
  vars.Append("$ProcessId = ").Append(pid).Append("\n");
  Var(vars,"Zip",zip);
  vars.Append("$ZipSize = ").Append(new FileInfo(zip).Length).Append("\n");
  Var(vars,"Manifest",manifestFile);
  Var(vars,"Exe",exe);
  Var(vars,"Version",release.Version);
  Var(vars,"Sha256",release.Sha256.ToUpperInvariant());
  Var(vars,"AssetName",AssetName(release.Version));
  Var(vars,"MainKey",MainKey);
  Var(vars,"ReserveKey",ReserveKey);
  Var(vars,"LockName",LockName);
  Var(vars,"TargetId",TargetId);
  Var(vars,"TempRoot",Folder);
  Var(vars,"Log",logFile);
  vars.Append("$LegacyFallback = $false\n");
  Var(vars,"AttemptId",attemptId);
  StartTexts(vars);
  Var(vars,"ReleaseId",attemptId);
  Var(vars,"ReleaseFile",elevated?ReleaseFileFor(attemptId):"");
  vars.Append("$ProcessStart = ").Append(ProcessStartTicks).Append("\n");
  Var(vars,"Work",work);
  Var(vars,"ExeName",ExeName);
  Var(vars,"ManualName",ManualName);
  Var(vars,"ManualEnName",ManualEnName);
  vars.Append("$Elevated = $").Append(elevated?"true":"false").Append("\n");
  vars.Append("$Tray = $false\n"); // RDP Pilot hat keinen Infobereich: immer mit Fenster neu starten
  // Skript als Datei im Arbeitsordner, auf der Befehlszeile nur Lader, Werte und SHA-256 des Skripts: Der Lader
  // liest die Datei einmal in den Speicher, prüft die Prüfsumme und führt genau diese Bytes aus. So bleibt die
  // Befehlszeile weit unter 32767 Zeichen, auch bei langen Pfaden.
  byte[] body=new UTF8Encoding(false).GetBytes(Compact(InstallScript));
  string scriptFile=Path.Combine(attempt,"Update-Skript.txt");
  WriteNew(scriptFile,body);
  string scriptHash;
  using(var h=SHA256.Create())scriptHash=BitConverter.ToString(h.ComputeHash(body)).Replace("-","");
  Var(vars,"ScriptFile",scriptFile);
  Var(vars,"ScriptHash",scriptHash);
  var start=PowerShell(vars+InstallLoader);
  if(!elevated) {
   Process.Start(start);
   return;
  }
  // Programmordner ohne Schreibrechte (z. B. unter Programme): Skript mit Administratorrechten starten.
  // Zuerst den Neustarthelfer (normale Rechte) – scheitert sein Start, wird nichts Erhöhtes gestartet.
  StartElevated(start,pid,attempt,exe,work,attemptId,L.Of("Update"),logFile);
 }

 // Ablauf mit Administratorrechten: 1. Neustarthelfer (normale Rechte) starten und auf seine Bereitschaft warten,
 // 2. erhöhtes Skript starten, 3. dessen Prozess-ID als Startbestätigung für den Helfer schreiben, 4. Freigabe für
 // genau diesen Versuch schreiben. Das erhöhte Skript ändert erst nach dem Programmende und nur mit Freigabe etwas;
 // scheitert ein Schritt, fehlt die Freigabe und es bricht ohne Änderung ab.
 static void StartElevated(ProcessStartInfo start,int pid,string attempt,string exe,string work,string attemptId,L.Text what,string helperLog) {
  string startFile=StartFileFor(attemptId),readyFile=ReadyFileFor(attemptId),releaseFile=ReleaseFileFor(attemptId),ackFile=AckFileFor(attemptId);
  foreach(string f in new[]{startFile,readyFile,releaseFile,ackFile})try {File.Delete(f);} catch {}
  // Meldung als Ausnahme mit deutschem Text; L.Message zeigt sie in der eingestellten Sprache
  Func<Exception> failed=()=>L.Error("{0} nicht gestartet: Der Neustart konnte nicht vorbereitet werden. Es wurde nichts verändert.",what);
  Process helper=StartRestartHelper(pid,attempt,exe,work,attemptId,startFile,readyFile,ackFile,helperLog);
  var until=DateTime.UtcNow.AddSeconds(20);
  while(!File.Exists(readyFile)) {
   bool exited=true;
   try {exited=helper==null||helper.HasExited;} catch {}
   if(exited||DateTime.UtcNow>until) {
    try {if(!exited)helper.Kill();} catch {}
    throw failed();
   }
   Thread.Sleep(100);
  }
  // schon erhöht: nur ohne normale Rechte (AlwaysElevated, eindeutig festgestellt) ohne erneute Abfrage starten
  if(IsElevated&&!AlwaysElevated) {
   WriteStartFile(startFile,"ABBRUCH");
   throw new Exception(UnclearText);
  }
  if(!IsElevated)start.Verb="runas";
  Process elevatedProcess;
  try {elevatedProcess=Process.Start(start);}
  catch(System.ComponentModel.Win32Exception ex) {
   WriteStartFile(startFile,"ABBRUCH");
   if(ex.NativeErrorCode==1223)throw L.Error("{0} abgebrochen (Administratorrechte nicht erteilt).",what);
   throw;
  }
  catch {WriteStartFile(startFile,"ABBRUCH");throw;}
  int id=0;
  try {if(elevatedProcess!=null)id=elevatedProcess.Id;} catch {}
  if(id<=0||!WriteStartFile(startFile,id.ToString())) {
   WriteStartFile(startFile,"ABBRUCH");
   throw failed();
  }
  // Zweite Bestätigung: Der Helfer hat die Prozess-ID empfangen und hält einen Handle darauf. Bis dahin bleibt der
  // Handle in elevatedProcess offen, die Prozess-ID kann also nicht neu vergeben werden.
  until=DateTime.UtcNow.AddSeconds(30);
  while(true) {
   string ack=ReadSmall(ackFile);
   if(ack==id.ToString())break;
   bool exited=true;
   try {exited=helper.HasExited;} catch {}
   if(exited||DateTime.UtcNow>until)throw failed(); // ohne Freigabe: das Skript bricht ohne Änderung ab
   Thread.Sleep(100);
  }
  bool helperGone=true;
  try {helperGone=helper.HasExited;} catch {}
  if(helperGone)throw failed();
  // Freigabe zuletzt: fehlt sie, bricht das erhöhte Skript nach dem Programmende ohne Änderung ab
  if(!WriteStartFile(releaseFile,attemptId))throw failed();
  GC.KeepAlive(elevatedProcess);
 }

 // Steuerdatei aus dem Temp-Ordner einmal öffnen und aus demselben Stream höchstens 257 Bytes lesen;
 // mehr als 256 Bytes oder nicht lesbar = ungültig (null)
 static string ReadSmall(string file) {
  try {
   using(var fs=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
    var buf=new byte[257];
    int n=0,k;
    while(n<257&&(k=fs.Read(buf,n,257-n))>0)n+=k;
    if(n>256)return null;
    return Encoding.ASCII.GetString(buf,0,n).Trim();
   }
  } catch {return null;}
 }

 // Neue Datei anlegen und schreiben; gibt es sie (oder eine Verknüpfung) schon, ist das ein Fehler
 static void WriteNew(string path,byte[] data) {
  using(var fs=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))fs.Write(data,0,data.Length);
 }

 // Steuerdatei für den Neustarthelfer. Nicht über SafeFile.WriteBytes: Dort ist die Datei unter ihrem endgültigen
 // Namen noch einen Moment gesperrt, der Helfer liest sie aber nur einmal, sobald sie erscheint. Deshalb Hilfsdatei
 // mit Zufallsnamen neu anlegen, schließen und dann umbenennen.
 static bool WriteStartFile(string file,string text) {
  string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
  try {
   WriteNew(tmp,new UTF8Encoding(false).GetBytes(text));
   if(File.Exists(file))File.Replace(tmp,file,null);
   else File.Move(tmp,file);
   return true;
  } catch {
   try {File.Delete(tmp);} catch {}
   return false;
  }
 }

 static Process StartRestartHelper(int pid,string attempt,string exe,string work,string attemptId,string startFile,string readyFile,string ackFile,string log) {
  var r=new StringBuilder();
  r.Append("$ProcessId = ").Append(pid).Append("\n");
  r.Append("$ProcessStart = ").Append(ProcessStartTicks).Append("\n");
  Var(r,"Attempt",attempt);
  Var(r,"Exe",exe);
  Var(r,"Log",log);
  Var(r,"Work",work);
  // Wiederherstellung (attempt leer): die wiederhergestellte EXE kann älter sein; Start-Program prüft ihre Version
  Var(r,"AttemptId",attemptId);
  StartTexts(r);
  r.Append("$LegacyFallback = $").Append(String.IsNullOrEmpty(attempt)?"true":"false").Append("\n");
  // Die drei Steuerdateien unterscheiden sich nur in der Endung: Pfad nur einmal übergeben, die Befehlszeile ist begrenzt
  Var(r,"Control",startFile.Substring(0,startFile.Length-".start".Length));
  r.Append("$StartFile = $Control + '.start'\n$ReadyFile = $Control + '.bereit'\n$AckFile = $Control + '.empfangen'\n");
  r.Append("$Tray = $false\n");
  // erhöht: Add-Type übersetzt über Dateien im Temp-Ordner, dafür den geschützten Ordner nehmen
  Var(r,"SafeTemp",IsElevated?BaseFor(attemptId):"");
  return Process.Start(PowerShell(r+RestartScript));
 }

 // --- Nicht abgeschlossenes Update (Globale Richtlinien, Selbst-Update › Offene Wiederherstellung) ---------------

 // Merker im Arbeitsordner: Rücksicherung unvollständig, Inhalt = Ordner mit den alten Dateien
 const string PendingMarker="Wiederherstellung-offen";

 // Kurzmeldung für Anwender: Ein Update wurde nicht abgeschlossen (Technisches steht im Fehlerprotokoll)
 public static string PendingText {get {return "Das letzte Update wurde nicht abgeschlossen.";}}

 // Arbeitsordner eines nicht abgeschlossenen Updates für dieses Installationsziel (null = keiner). Nur lesend:
 // Aufgeräumt wird ausschließlich in CleanupLocked unter der Sperre des Installationsziels.
 static string PendingRestore() {
  try {
   foreach(string dir in PendingDirs())return dir;
  } catch {}
  return null;
 }

 // Arbeitsordner mit Merker "Wiederherstellung-offen" für dieses Ziel (Temp-Ordner und ProgramData)
 static List<string> PendingDirs() {
  var dirs=new List<string>();
  if(Directory.Exists(Folder))dirs.AddRange(Directory.GetDirectories(Folder,TargetId+"-*"));
  string data=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
  dirs.AddRange(Directory.GetDirectories(data,"RDP-Pilot-Update-"+TargetId+"-*"));
  return dirs.Where(d=>File.Exists(Path.Combine(d,PendingMarker))).ToList();
 }

 // Sperre des Installationsziels kurz selbst halten (dieselbe Mutex wie Update- und Reparatur-Skript), damit
 // Aufräumen und Prüfen nie gleichzeitig mit einem laufenden Update oder einer Wiederherstellung geschehen.
 // false = gerade gesperrt (ein Skript läuft) – dann nichts tun.
 static bool WithTargetLock(Action action) {
  Mutex m;
  try {m=new Mutex(false,LockName);}
  catch(UnauthorizedAccessException){return false;} // von einem Skript mit Administratorrechten gehalten
  using(m) {
   bool have;
   try {have=m.WaitOne(0);}
   catch(AbandonedMutexException){have=true;}
   if(!have)return false;
   try {action();}
   finally {m.ReleaseMutex();}
   return true;
  }
 }

 // Unter der Sperre: Temp-Arbeitsordner, bei denen laut Journal nichts zurückzusetzen ist, still entfernen, und
 // abgebrochene Versuche (älter als ein Tag) aufräumen. Unter ProgramData wird nie still aufgeräumt: RDP Pilot
 // aktualisiert nie mit Adminrechten (InstallBlocker greift vorher), offene Ordner dort werden per Rückfrage
 // wiederhergestellt.
 public static void Cleanup() {
  try {WithTargetLock(CleanupLocked);} catch {}
 }

 // Aufräumen im Temp-Ordner des Benutzers nur mit normalen Rechten: Mit Administratorrechten könnte eine umgeleitete
 // Pfadkomponente das rekursive Löschen auf fremde Ordner lenken. Ordner mit Umleitung (Reparse Point irgendwo im
 // Pfad) oder im Netzwerk werden auch so nicht angefasst.
 static void CleanupLocked() {
  if(IsElevated)return;
  bool missing;
  if(Directory.Exists(Folder)&&RdpFile.SafeToTouch(Folder,out missing)&&!missing) {
   foreach(string dir in PendingDirs()) {
    if(!dir.StartsWith(Folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))continue;
    if(!RdpFile.SafeToTouch(dir,out missing)||missing)continue;
    if(!NothingToRestore(dir))continue;
    try {
     Directory.Delete(dir,true);
     Log.Write("Update","Nicht abgeschlossenes Update aufgeräumt, es war nichts zurückzusetzen: "+dir);
    } catch {}
   }
   CleanOldAttempts();
  }
 }

 // Eintrag "Vorher" im Wiederherstellungsjournal
 class JournalEntry {public string N,Kind,Dst,Hash,Tmp;}

 // Formate des Wiederherstellungsjournals – alle drei werden ausdrücklich unterschieden, alles andere gilt als
 // unbekannt (Ordner und Sicherungen bleiben erhalten):
 // - Format 2 (ab 1.56): Merker "Journalformat 2" + Alt-Ordner; Journal mit Formatzeile, "Geplant 1..n", "Bereit",
 //   Sicherungen mit SHA-256, "Ersetzt k" direkt nach "Vorher k" (Pflicht). Journal entsteht vor dem Merker.
 // - Format 1.55: Merker nur Alt-Ordner; Journal mit "Bereit" (ohne Formatzeile und Plan), Sicherungen mit SHA-256,
 //   "Ersetzt" kann fehlen. Journal entsteht vor dem Merker.
 // - Format 1.54: Merker nur Alt-Ordner; Journal ohne "Bereit", Sicherungen ohne Prüfsumme, "Ersetzt" kann fehlen.
 //   Der Merker entstand vor dem Journal.
 // Fehlt bei einem Merker im alten Aufbau das Journal, lässt sich 1.54 (nichts verändert) nicht von einem
 // beschädigten 1.55-Stand unterscheiden: Stand ungeklärt.
 const string JournalFormat="Journalformat 2";
 enum MarkerKind {Unknown,Legacy,Format2}

 // Merker lesen: Format 2 = erste Zeile "Journalformat 2", zweite der Alt-Ordner; alter Aufbau = genau eine Zeile mit
 // dem Alt-Ordner. Lesefehler, zu groß oder anderer Inhalt: Unknown.
 static MarkerKind ReadMarker(string dir) {
  try {
   string marker=Path.Combine(dir,PendingMarker);
   var lines=ReadLinesLimited(marker,4096).Select(l=>l.Trim().TrimStart('\uFEFF')).Where(l=>l.Length>0).ToList();
   string alt=Path.Combine(dir,"Alt");
   if(lines.Count==2&&lines[0]==JournalFormat&&String.Equals(lines[1],alt,StringComparison.OrdinalIgnoreCase))return MarkerKind.Format2;
   if(lines.Count==1&&String.Equals(lines[0],alt,StringComparison.OrdinalIgnoreCase))return MarkerKind.Legacy;
  } catch {}
  return MarkerKind.Unknown;
 }

 // Journal streng prüfen – dieselben Regeln wie im Reparatur-Skript. false = Stand ungeklärt (nichts aufräumen,
 // Wiederherstellung endet mit OFFEN). Bei true enthält entries alle "Vorher"-Einträge in Reihenfolge.
 static bool ReadJournal(string dir,out List<JournalEntry> entries) {
  entries=null;
  string exe=Application.ExecutablePath;
  string manual=Path.Combine(Path.GetDirectoryName(exe),ManualName);
  string manualEn=Path.Combine(Path.GetDirectoryName(exe),ManualEnName);
  Func<string,bool> allowed=d=>String.Equals(d,exe,StringComparison.OrdinalIgnoreCase)||String.Equals(d,manual,StringComparison.OrdinalIgnoreCase)||
   String.Equals(d,manualEn,StringComparison.OrdinalIgnoreCase);
  var kind=ReadMarker(dir);
  if(kind==MarkerKind.Unknown)return false;
  string journal=Path.Combine(dir,"Wiederherstellung.txt");
  if(!File.Exists(journal))return false;
  string[] lines;
  try {lines=ReadLinesLimited(journal,64*1024);} catch {return false;}
  if(lines.Length<2||!lines[0].StartsWith("RDP Pilot ",StringComparison.Ordinal)||!lines[0].EndsWith(" - Wiederherstellungsjournal",StringComparison.Ordinal))return false;
  bool format2=kind==MarkerKind.Format2;
  bool format155=!format2&&lines.Contains("Bereit");
  bool withHash=format2||format155;
  var planned=new List<string>();
  var list=new List<JournalEntry>();
  int i=1;
  if(format2) {
   if(lines[1]!=JournalFormat)return false;
   i=2;
  }
  // Erklärtext bis zur ersten Zeile mit Schlüsselwort
  string first=format2?"Geplant ":format155?"Bereit":"Vorher ";
  while(i<lines.Length&&!lines[i].StartsWith(first,StringComparison.Ordinal)) {
   if(IsJournalKeyword(lines[i]))return false;
   i++;
  }
  if(format2) {
   for(;i<lines.Length&&lines[i].StartsWith("Geplant ",StringComparison.Ordinal);i++) {
    var g=Rx(lines[i],@"^Geplant (\d+): Ziel: ([^|]+)$");
    if(!g.Success||g.Groups[1].Value!=(planned.Count+1).ToString()||!allowed(g.Groups[2].Value))return false;
    if(planned.Any(x=>String.Equals(x,g.Groups[2].Value,StringComparison.OrdinalIgnoreCase)))return false;
    planned.Add(g.Groups[2].Value);
   }
   if(planned.Count==0)return false;
  }
  if(withHash) {
   if(i>=lines.Length||lines[i]!="Bereit")return false;
   i++;
  }
  bool replacedLast=true;
  for(;i<lines.Length;i++) {
   string line=lines[i];
   var e=Rx(line,@"^Ersetzt (\d+)$");
   if(e.Success) {
    if(list.Count==0||replacedLast||e.Groups[1].Value!=list[list.Count-1].N)return false;
    replacedLast=true;
    continue;
   }
   var m=withHash
    ?Rx(line,@"^Vorher (\d+): (Sicherung|Neu) \| Ziel: ([^|]+?)(?: \| Sicherungsdatei: [^|]+? \| SHA256: ([0-9A-F]{64}))? \| Hilfsdatei: ([^|]+)$")
    :Rx(line,@"^Vorher (\d+): (Sicherung|Neu) \| Ziel: ([^|]+?)()(?: \| Sicherungsdatei: [^|]+?)? \| Hilfsdatei: ([^|]+)$");
   if(!m.Success)return false;
   var entry=new JournalEntry{N=m.Groups[1].Value,Kind=m.Groups[2].Value,Dst=m.Groups[3].Value,Hash=m.Groups[4].Value,Tmp=m.Groups[5].Value};
   // fortlaufend ab 1; nur im Format 2 muss die vorige Datei bestätigt sein ("Ersetzt" wird dort mit Abbruch bei
   // Fehler geschrieben, eine fehlende Zeile bedeutet also ein beschädigtes Journal)
   if(entry.N!=(list.Count+1).ToString()||(format2&&list.Count>0&&!replacedLast)||!allowed(entry.Dst))return false;
   if(withHash) {
    if(entry.Kind=="Sicherung"&&entry.Hash.Length==0)return false;
    if(entry.Kind=="Neu"&&line.Contains(" | Sicherungsdatei: "))return false;
   }
   if(format2&&(list.Count>=planned.Count||!String.Equals(planned[list.Count],entry.Dst,StringComparison.OrdinalIgnoreCase)))return false;
   // je Ziel höchstens eine "Vorher"-Zeile; ein doppeltes Ziel macht das Journal widersprüchlich
   if(list.Any(x=>String.Equals(x.Dst,entry.Dst,StringComparison.OrdinalIgnoreCase)))return false;
   list.Add(entry);
   replacedLast=false;
  }
  entries=list;
  return true;
 }

 static bool IsJournalKeyword(string line) {
  return line=="Bereit"||line==JournalFormat||line.StartsWith("Geplant ",StringComparison.Ordinal)||
   line.StartsWith("Vorher ",StringComparison.Ordinal)||line.StartsWith("Ersetzt ",StringComparison.Ordinal);
 }

 // Wiederherstellungsjournal prüfen: true, wenn das Journal die strenge Prüfung besteht und jede eingetragene Datei
 // noch der Sicherung entspricht bzw. bei "Neu" nicht vorhanden ist (das Update hat dann nichts verändert).
 // Übrig gebliebene Hilfsdateien werden erst danach entfernt. Im Zweifel bleibt der Arbeitsordner erhalten.
 static bool NothingToRestore(string dir) {
  try {
   string target=Path.GetDirectoryName(Application.ExecutablePath);
   List<JournalEntry> entries;
   if(!ReadJournal(dir,out entries))return false;
   foreach(var e in entries) {
    if(e.Kind=="Sicherung") {
     string bak=Path.Combine(Path.Combine(dir,"Alt"),e.N);
     // Stromausfall zwischen Kopie und Umbenennen: .teil nur mit Prüfsumme aus dem Journal (unten verglichen)
     if(!File.Exists(bak)&&e.Hash.Length>0&&File.Exists(bak+".teil"))bak+=".teil";
     if(!File.Exists(bak)||!File.Exists(e.Dst))return false;
     string hash=Sha256(bak);
     if((e.Hash.Length>0&&hash!=e.Hash)||hash!=Sha256(e.Dst))return false;
    }
    else if(File.Exists(e.Dst))return false;
   }
   foreach(var e in entries)
    // Hilfsdatei nur im Programmordner und mit dem erwarteten Namen entfernen
    if(String.Equals(Path.GetDirectoryName(e.Tmp),target,StringComparison.OrdinalIgnoreCase)&&
       Path.GetFileName(e.Tmp).StartsWith("."+Path.GetFileName(e.Dst)+".update-",StringComparison.OrdinalIgnoreCase))
     try {if(File.Exists(e.Tmp))File.Delete(e.Tmp);} catch {}
   return true;
  } catch {return false;}
 }

 // Altformat 1.54 (Merker nur Alt-Ordner, Journal ohne "Bereit", Sicherungen ohne Prüfsumme) in einem geschützten
 // Arbeitsordner unter ProgramData: Die Sicherungen lassen sich nicht gegen eine Prüfsumme prüfen, deshalb wird mit
 // Administratorrechten nichts zurückgesetzt, sondern auf die Neuinstallation aus dem signierten Paket hingewiesen.
 // Im Zweifel (Journal nicht lesbar) false: dann entscheidet die normale Prüfung (OFFEN).
 static bool IsProtectedDir(string dir) {
  string data=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
  return String.Equals(Path.GetDirectoryName(dir),data,StringComparison.OrdinalIgnoreCase);
 }
 static bool LegacyWithoutHash(string dir) {
  try {
   if(ReadMarker(dir)!=MarkerKind.Legacy)return false;
   string journal=Path.Combine(dir,"Wiederherstellung.txt");
   if(!File.Exists(journal))return false;
   return !ReadLinesLimited(journal,64*1024).Contains("Bereit");
  } catch {return false;}
 }
 public static string ReinstallText {get {return "Das letzte Update wurde nicht abgeschlossen. Es stammt von einer älteren Version, deren Sicherungen keine Prüfsumme haben. Mit Administratorrechten setzt RDP Pilot sie deshalb nicht automatisch zurück.\n\nBitte die aktuelle Version von der Download-Seite laden und neu installieren.";}}

 // Nicht abgeschlossenes Update: nachfragen und die vorherige Version wiederherstellen (RDP Pilot wird dazu beendet
 // und danach neu gestartet). true = Wiederherstellung läuft, RDP Pilot soll sich beenden.
 public static bool OfferRepair(IWin32Window owner) {
  // im Projektordner (Erstellen.bat neben der EXE) wird nie etwas zurückgesetzt, wie beim Update
  if(InProjectFolder)return false;
  // nie aus einer Instanz mit Administratorrechten (sonst liefe die Reparatur mit geerbten Rechten) – außer auf
  // Systemen ohne normale Rechte; dort nur geschützte Arbeitsordner unter ProgramData (Repair prüft das)
  if(IsElevated&&!AlwaysElevated) {
   MessageBox.Show(owner,L.T("RDP Pilot läuft gerade mit Administratorrechten. Bitte RDP Pilot normal starten und dann aktualisieren."),AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Information);
   return false;
  }
  // erst unter der Sperre aufräumen, was nichts verändert hat; ist sie belegt, läuft gerade ein Update
  if(!WithTargetLock(CleanupLocked)) {
   MessageBox.Show(owner,L.T("Ein Update läuft bereits."),AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Information);
   return false;
  }
  string dir=PendingRestore();
  if(dir==null)return false;
  Log.Write("Update","Nicht abgeschlossenes Update gefunden: "+dir);
  if(IsProtectedDir(dir)&&LegacyWithoutHash(dir)) {
   Log.Write("Update","Altes Journal ohne Prüfsummen im geschützten Arbeitsordner, keine Wiederherstellung: "+dir);
   if(MessageBox.Show(owner,L.F("{0}\n\nDownload-Seite jetzt öffnen?",L.T("Das letzte Update wurde nicht abgeschlossen. Es stammt von einer älteren Version, deren Sicherungen keine Prüfsumme haben. Mit Administratorrechten setzt RDP Pilot sie deshalb nicht automatisch zurück.\n\nBitte die aktuelle Version von der Download-Seite laden und neu installieren.")),AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Warning)==DialogResult.Yes)
    OpenPage(null);
   return false;
  }
  if(MessageBox.Show(owner,L.F("{0}\n\nRDP Pilot stellt jetzt die vorherige Version wieder her und startet danach neu.\n\nJetzt wiederherstellen?",L.T("Das letzte Update wurde nicht abgeschlossen.")),
   AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Information)!=DialogResult.Yes)return false;
  try {Repair(dir);return true;}
  catch(Exception ex) {
   Log.Write("Update","Wiederherstellung nicht gestartet: "+ex.Message);
   MessageBox.Show(owner,L.Message(ex),AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
   return false;
  }
 }

 static void Repair(string dir) {
  if(InProjectFolder)throw new Exception("Im Projektordner wird nichts zurückgesetzt.");
  bool protectedDir=IsProtectedDir(dir);
  if(IsElevated&&!(AlwaysElevated&&protectedDir))
   throw new Exception(AlwaysElevated?"Die vorherige Version lässt sich nicht automatisch wiederherstellen. Bitte RDP Pilot neu herunterladen.":"RDP Pilot läuft gerade mit Administratorrechten.");
  if(protectedDir&&LegacyWithoutHash(dir))throw new Exception(ReinstallText);
  string exe=Application.ExecutablePath;
  bool writable=CanWrite(Path.GetDirectoryName(exe));
  // Sicherungen aus dem Temp-Ordner nie mit Administratorrechten zurückkopieren (jedes Programm des Benutzers könnte
  // sie verändert haben); dort hat das Update ohne Adminrechte gearbeitet, also reichen sie auch jetzt.
  if(!protectedDir&&!writable)
   throw new Exception("Die vorherige Version lässt sich nicht automatisch wiederherstellen. Bitte RDP Pilot neu herunterladen.");
  bool elevated=protectedDir;
  string attemptId=Guid.NewGuid().ToString("N");
  int pid=Process.GetCurrentProcess().Id;
  var vars=new StringBuilder();
  vars.Append("$ProcessId = ").Append(pid).Append("\n");
  // Die wiederhergestellte EXE kann älter als 1.56 sein: Start-Program prüft ihre Version. Ab 1.56 mit Kennung und
  // eigener Ergebnisdatei, sonst ohne Kennung und mit Kopie in die gemeinsame Update.log
  Var(vars,"AttemptId",attemptId);
  StartTexts(vars);
  vars.Append("$LegacyFallback = $true\n");
  Var(vars,"ReleaseId",attemptId);
  Var(vars,"ReleaseFile",elevated?ReleaseFileFor(attemptId):"");
  vars.Append("$ProcessStart = ").Append(ProcessStartTicks).Append("\n");
  Var(vars,"Work",dir);
  Var(vars,"Exe",exe);
  Var(vars,"ManualName",ManualName);
  Var(vars,"ManualEnName",ManualEnName);
  Var(vars,"LockName",LockName);
  Var(vars,"TargetId",TargetId);
  Var(vars,"Log",LogFor(attemptId));
  vars.Append("$Elevated = $").Append(elevated?"true":"false").Append("\n");
  vars.Append("$Tray = $false\n");
  // Reparatur-Skript als Datei im Temp-Ordner, auf der Befehlszeile nur Lader, Werte und SHA-256 (wie beim Update):
  // Ein Austausch der Datei bleibt wirkungslos, und die Befehlszeile bleibt auch bei langen Pfaden kurz.
  // Mit Administratorrechten im geschützten Ordner statt im Temp-Ordner (ab 1.83)
  if(IsElevated)CreatePrepFolder(attemptId);else Directory.CreateDirectory(Folder);
  byte[] body=new UTF8Encoding(false).GetBytes(Compact(RepairScript));
  string scriptFile=Path.Combine(BaseFor(attemptId),"Reparatur-Skript-"+Guid.NewGuid().ToString("N")+".txt");
  WriteNew(scriptFile,body);
  string scriptHash;
  using(var h=SHA256.Create())scriptHash=BitConverter.ToString(h.ComputeHash(body)).Replace("-","");
  Var(vars,"ScriptFile",scriptFile);
  Var(vars,"ScriptHash",scriptHash);
  var start=PowerShell(vars+RepairLoader);
  if(!elevated) {
   Process.Start(start);
   return;
  }
  // Neustart mit normalen Rechten über den Neustarthelfer (liest das Ergebnis aus dem geschützten Ordner)
  StartElevated(start,pid,"",exe,dir,attemptId,L.Of("Wiederherstellung"),LogFor(attemptId));
 }

 // Arbeitsordner abgebrochener Versuche (älter als ein Tag) im Temp-Ordner entfernen; Ordner mit offener
 // Wiederherstellung nie
 static void CleanOldAttempts() {
  try {
   foreach(string dir in Directory.GetDirectories(Folder)) {
    var di=new DirectoryInfo(dir);
    if((di.Attributes&FileAttributes.ReparsePoint)!=0)continue;
    if(File.Exists(Path.Combine(dir,PendingMarker)))continue;
    if(di.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-1))try {di.Delete(true);} catch {}
   }
   try {File.Delete(Path.Combine(Folder,"Update.ps1"));} catch {} // Hilfsskript bis 1.52
   // Reparatur-Skripte, Startbestätigungen und nicht abgeholte Ergebnisse dieses Ziels nach einem Tag entfernen
   foreach(string pattern in new[]{"Reparatur-Skript-*.txt",TargetId+"-*.start",TargetId+"-*.bereit",TargetId+"-*.freigabe",TargetId+"-*.empfangen",TargetId+"-*.tmp","Update-"+TargetId+"-*.log"})
    foreach(string f in Directory.GetFiles(Folder,pattern))
     try {if(File.GetLastWriteTimeUtc(f)<DateTime.UtcNow.AddDays(-1))File.Delete(f);} catch {}
   foreach(string f in Directory.GetFiles(Folder,"RDP-Pilot-*.zip"))try {File.Delete(f);} catch {} // Downloads bis 1.53
  } catch {}
 }

 // PowerShell mit dem Skript als Kommando (-EncodedCommand), nur über den festen Systempfad
 static ProcessStartInfo PowerShell(string script) {
  string system=Environment.GetFolderPath(Environment.SpecialFolder.System);
  string ps=Path.Combine(system,@"WindowsPowerShell\v1.0\powershell.exe");
  if(!File.Exists(ps))throw new Exception("Windows PowerShell wurde nicht gefunden.");
  string arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand "+
   Convert.ToBase64String(Encoding.Unicode.GetBytes(Compact(script)));
  if(arguments.Length>32000)throw new Exception("Das Update-Skript ist zu lang.");
  return new ProcessStartInfo(ps,arguments){UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=system};
 }

 // Kommentarzeilen und Einrückung weglassen
 static string Compact(string script) {
  var compact=new StringBuilder();
  foreach(string raw in script.Replace("\r","").Split('\n')) {
   string line=raw.Trim();
   if(line.Length==0||line.StartsWith("#",StringComparison.Ordinal))continue;
   compact.Append(line).Append('\n');
  }
  return compact.ToString();
 }

 // Texte für den Fall, dass sich RDP Pilot nach dem Update nicht starten lässt (Start-Program in den Skripten, ab 1.86)
 static void StartTexts(StringBuilder sb) {
  Var(sb,"MsgDone",L.T("Das Update ist installiert."));
  Var(sb,"MsgStart",L.T("RDP Pilot konnte nicht neu starten, vielleicht hat Windows-Sicherheit den Start blockiert. Bitte RDP Pilot von Hand starten."));
 }

 // Variable für das Skript als PowerShell-Text in einfachen Anführungszeichen
 static void Var(StringBuilder sb,string name,string value) {
  sb.Append('$').Append(name).Append(" = '");
  foreach(char c in value??"") {
   if(c=='\n'||c=='\r')throw new Exception("Ungültiger Pfad für das Update.");
   sb.Append(c);
   // PowerShell nimmt auch typografische einfache Anführungszeichen als Begrenzer: verdoppeln
   if(c=='\''||c=='‘'||c=='’'||c=='‚'||c=='‛')sb.Append(c);
  }
  sb.Append("'\n");
 }

 static string NoZip {get {return "Im Release ist keine passende ZIP-Datei.";}}

 // Ergebnis des letzten Updates ("OK x", "FEHLER …", "ZURUECK …", "OFFEN …") nach dem Neustart mit --nach-update
 // Das Ergebnis ist eine kurze Zeile: höchstens 16 KB lesen (ein größerer Inhalt gilt als unbekanntes Ergebnis)
 // attemptId: Versuchskennung aus --nach-update (ab 1.56); ohne Kennung die gemeinsame Datei bis 1.55. Nur das
 // Ergebnis genau dieses Versuchs und dieses Installationsziels wird gelesen und danach entfernt.
 public static string LastResult(string attemptId) {
  string file=IsAttemptId(attemptId)?LogFor(attemptId):LogFile;
  bool prep=IsElevated&&IsAttemptId(attemptId);
  try {
   // Update von einer Version bis 1.82: Ergebnis noch im Temp-Ordner; erhöht dort nur lesen
   if(prep&&!File.Exists(file))file=Path.Combine(Folder,Path.GetFileName(file));
   if(!File.Exists(file))return null;
   string text;
   using(var fs=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
    if(fs.Length>16*1024)text="FEHLER Ergebnis des Updates unlesbar (Update.log zu groß).";
    else text=Encoding.UTF8.GetString(ReadLimited(fs,16*1024)).Trim().TrimStart('\uFEFF');
   }
   if(!IsElevated)try {File.Delete(file);} catch {}
   if(prep)DeletePrepFolder(PrepFolder(attemptId));
   return text;
  } catch {return null;}
 }

 public static void OpenPage(string url) {
  Ui.Open(String.IsNullOrEmpty(url)?ReleasesPage:url);
 }

 // Skripte wie Dock Pilot ab 1.70 (Update-Logik aus WindowGrid 1.65), nur Namen angepasst. Nur ASCII-Anführungszeichen.
 // InstallLoader: steht mit den Werten auf der Befehlszeile; liest $ScriptFile einmal in den Speicher, prüft die SHA-256
 //   gegen $ScriptHash und führt genau diese Bytes aus. Weicht sie ab oder fehlt die Datei, wird nichts verändert.
 // InstallScript: Davor setzt das Programm $ProcessId, $Zip, $ZipSize, $Manifest, $Exe, $Version, $Sha256, $AssetName,
 //   $MainKey, $ReserveKey, $LockName, $TargetId, $TempRoot, $Log, $Work, $ExeName, $ManualName, $ManualEnName, $Elevated, $Tray.
 // RepairScript: Wiederherstellung nach einem nicht abgeschlossenen Update ($ProcessId, $Work, $Exe, $ManualName, $ManualEnName,
 //   $TargetId, $Log, $Elevated, $Tray). Ziele nur EXE, Liesmich oder Readme, Sicherungen nur aus <Work>\Alt\<Nummer>;
 //   im Projektordner nie. Ergebnis: ZURUECK, FEHLER (nichts verändert) oder OFFEN (kein Neustart).
 // RestartScript: Neustart nach einem Update mit Administratorrechten, selbst mit normalen Rechten
 //   ($ProcessId, $Installer, $Attempt, $Exe, $Log, $Work, $Tray); startet nur bei OK/FEHLER/ZURUECK ohne Merker.
 const string InstallLoader=@"
# alte Instanz an Prozess-ID und Startzeit erkennen (eine wiederverwendete Prozess-ID gilt nicht als alte Instanz)
# Startzeit eines fremden Prozesses (UTC-Ticks) ueber OpenProcess 0x1000 und GetProcessTimes statt Process.StartTime
# (ab 1.71, globale Vorgabe vom 08.12.2026); $null = nicht lesbar
# Mit Administratorrechten nicht noetig (Startzeit ist lesbar) und nicht erlaubt: Add-Type uebersetzt ueber Dateien im
# Temp-Ordner des Benutzers, die jedes seiner Programme austauschen koennte (ab 1.83). Ausnahme: der Neustarthelfer,
# solange TEMP auf den geschuetzten Ordner zeigt ($SafeTemp).
function Get-PidStartTicks([int]$id) {
  if ($Elevated) { return $null }
  if ($SafeTemp -and -not $script:pidTimes -and $env:TEMP -ne $SafeTemp) { return $null }
  try {
    if (-not $script:pidTimes) {
      $s = '[DllImport(""kernel32.dll"")] public static extern IntPtr OpenProcess(int a, bool i, int p); [DllImport(""kernel32.dll"")] public static extern bool CloseHandle(IntPtr h); [DllImport(""kernel32.dll"")] public static extern bool GetProcessTimes(IntPtr h, out long c, out long e, out long k, out long u);'
      $script:pidTimes = Add-Type -MemberDefinition $s -Name 'Startzeit' -Namespace 'RdpPilotAlt' -PassThru
    }
    $h = $script:pidTimes::OpenProcess(0x1000, $false, $id)
    if ($h -eq [IntPtr]::Zero) { return $null }
    try {
      $c = 0L; $e = 0L; $k = 0L; $u = 0L
      if ($script:pidTimes::GetProcessTimes($h, [ref]$c, [ref]$e, [ref]$k, [ref]$u) -and $c -gt 0) { return [DateTime]::FromFileTimeUtc($c).Ticks }
      return $null
    } finally { [void]$script:pidTimes::CloseHandle($h) }
  } catch { return $null }
}
function Test-OldInstance {
  $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
  if (-not $p) { return $false }
  if ($ProcessStart -le 0) { return $true }
  $t = Get-PidStartTicks $ProcessId
  if ($t -ne $null) { return ($t -eq $ProcessStart) }
  try { return ($p.StartTime.ToUniversalTime().Ticks -eq $ProcessStart) } catch { return $true }
}
# Steuerdatei aus dem Temp-Ordner (Startdatei, Bestaetigung, Freigabe): einmal oeffnen und aus demselben Stream
# hoechstens 257 Bytes lesen; mehr als 256 Bytes oder nicht lesbar = ungueltig ($null)
function Read-Small([string]$p) {
  try {
    $fs = [System.IO.File]::Open($p, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 257
      $n = 0
      while ($n -lt 257) { $k = $fs.Read($b, $n, 257 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -gt 256) { return $null }
    return [System.Text.Encoding]::ASCII.GetString($b, 0, $n).Trim()
  } catch { return $null }
}
# Ergebnis im Arbeitsordner je Versuch als Letztes atomar veroeffentlichen: erst .teil, dann umbenennen
function Publish-WorkResult([string]$text) {
  $final = Join-Path $Work ('Update-' + $AttemptId + '.log')
  $tmp = $final + '.teil'
  Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
  $text | Out-File -LiteralPath $tmp -Encoding utf8 -ErrorAction Stop
  Move-Item -LiteralPath $tmp -Destination $final -Force -ErrorAction Stop
}
# Ergebnis dieses Versuchs selbst anzeigen (fuer wiederhergestellte Fassungen ohne Versuchskennung): hoechstens 16 KB
# aus der eigenen Ergebnisdatei, ohne die gemeinsame Update.log anzufassen
function Show-Result([bool]$failed) {
  $text = $null
  try {
    $fs = [System.IO.File]::Open($Log, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 16385
      $n = 0
      while ($n -lt 16385) { $k = $fs.Read($b, $n, 16385 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -le 16384) { $text = (New-Object System.Text.UTF8Encoding($false)).GetString($b, 0, $n).TrimStart([char]0xFEFF).Trim() }
  } catch {}
  if (-not $text) { $text = 'OFFEN Ergebnis des Updates unbekannt.' }
  $icon = 'Warning'
  if ($text.StartsWith('OK ', [StringComparison]::Ordinal)) { $icon = 'Information' }
  foreach ($pre in @('OK ', 'FEHLER ', 'ZURUECK ', 'OFFEN ')) { if ($text.StartsWith($pre, [StringComparison]::Ordinal)) { $text = $text.Substring($pre.Length); break } }
  if ($failed) {
    if ($icon -eq 'Information') { $text = $MsgDone }
    $text += ""`n`n"" + $MsgStart
    $icon = 'Warning'
  }
  try {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($text, 'RDP Pilot', 'OK', $icon)
  } catch {}
}
# Neustart mit --nach-update und Versuchskennung. Nach einer Wiederherstellung ($LegacyFallback) kann die EXE aelter
# als 1.56 sein und kennt keine Kennung: Dann normal starten und das Ergebnis dieses Versuchs hier anzeigen. Die
# gemeinsame Update.log der aelteren Fassungen wird nicht mehr beschrieben (parallele Versuche ueberschreiben sich nicht).
function Start-Program([bool]$tray) {
  $modern = $true
  if ($LegacyFallback) { try { $modern = ([Version][System.Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).FileVersion) -ge [Version]'1.56' } catch { $modern = $false } }
  $a = @()
  $own = $modern -and $AttemptId
  if ($own) { $a = @('--nach-update', $AttemptId) }
  if ($tray) { $a += '/tray' }
  $s = @{ FilePath = $Exe; PassThru = $true; ErrorAction = 'Stop' }
  if ($a.Count -gt 0) { $s.ArgumentList = $a }
  # Start gescheitert (z. B. von Windows-Sicherheit blockiert, ab 1.86) oder gleich wieder beendet, ohne das Ergebnis
  # abzuholen: selbst melden, sonst waere RDP Pilot nach dem Update ohne Hinweis weg. Kein weiterer Startversuch.
  # (Vorlage Dock Pilot 1.110; ohne Suche nach anderen Instanzen, weil RDP Pilot mehrere Fenster nebeneinander erlaubt)
  $ok = $true
  $p = $null
  try { $p = Start-Process @s } catch { $ok = $false }
  if ($ok -and $own) { try { if ($p.WaitForExit(5000) -and (Test-Path -LiteralPath $Log)) { $ok = $false } } catch {} }
  if (-not $own -or -not $ok) { Show-Result (-not $ok) }
}
$ErrorActionPreference = 'Stop'
# geschuetzten Arbeitsordner anlegen: Besitzer Administratoren, schreiben nur SYSTEM und Administratoren, lesen angemeldete Benutzer
function New-WorkFolder {
  $admins = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')
  $system = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
  $users = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-11')
  $root = [Environment]::GetFolderPath('CommonApplicationData')
  if ((Split-Path $Work -Parent) -ne $root -or (Split-Path $Work -Leaf) -notlike ('RDP-Pilot-Update-' + $TargetId + '-*')) { throw 'Unerwarteter Arbeitsordner.' }
  $inherit = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
  $none = [System.Security.AccessControl.PropagationFlags]::None
  $sec = New-Object System.Security.AccessControl.DirectorySecurity
  $sec.SetAccessRuleProtection($true, $false)
  $sec.SetOwner($admins)
  foreach ($sid in @($admins, $system)) {
    $sec.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', $inherit, $none, 'Allow')))
  }
  $sec.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($users, 'ReadAndExecute', $inherit, $none, 'Allow')))
  if (Test-Path -LiteralPath $Work) { throw 'Der Arbeitsordner fuer das Update existiert bereits.' }
  [void][System.IO.Directory]::CreateDirectory($Work, $sec)
  $o = (Get-Acl -LiteralPath $Work).GetOwner([System.Security.Principal.SecurityIdentifier])
  if (-not ($o -eq $admins -or $o -eq $system)) { throw 'Der Arbeitsordner fuer das Update ist nicht geschuetzt.' }
}
$code = $null
try {
  # hoechstens 256 KB lesen; waehrend des Lesens darf niemand schreiben (FileShare.Read)
  $fs = [System.IO.File]::Open($ScriptFile, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    if ($fs.Length -gt 262144) { throw 'Das Update-Skript ist zu gross.' }
    $b = New-Object byte[] ([int]$fs.Length)
    $n = 0
    while ($n -lt $b.Length) { $k = $fs.Read($b, $n, $b.Length - $n); if ($k -le 0) { break }; $n += $k }
    if ($n -ne $b.Length) { throw 'Das Update-Skript ist unvollstaendig.' }
  } finally { $fs.Dispose() }
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $h = [System.BitConverter]::ToString($sha.ComputeHash($b)).Replace('-', '')
  $sha.Dispose()
  if ($h -cne $ScriptHash) { throw 'Das Update-Skript wurde veraendert.' }
  $code = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($b)
} catch {
  # eindeutiger Status: Skript nicht geladen, nichts veraendert (FEHLER = bisherige Version darf wieder starten)
  $msg = 'FEHLER Update-Skript nicht geladen, nichts veraendert: ' + $_.Exception.Message
  if ($Elevated) {
    # Ergebnis nur in den eigenen, geschuetzten Arbeitsordner; den Neustart macht der nicht erhoehte Helfer
    try { New-WorkFolder; Publish-WorkResult $msg } catch {}
  } else {
    try { $msg | Out-File -LiteralPath $Log -Encoding utf8 } catch {}
    $deadline = (Get-Date).AddSeconds(60)
    while ((Test-OldInstance) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    # nach der Frist erneut pruefen: laeuft die alte Instanz noch, nicht starten (der Start wuerde ohnehin abgefangen)
    if (Test-OldInstance) {
      try { ($msg + ' RDP Pilot wurde nicht neu gestartet, weil die alte Instanz noch laeuft.') | Out-File -LiteralPath $Log -Encoding utf8 } catch {}
    }
    elseif ($Tray) { Start-Program $true }
    else { Start-Program $false }
  }
  exit 1
}
. ([scriptblock]::Create($code))
";

 const string InstallScript=@"
$ErrorActionPreference = 'Stop'
# Regex auf fremde Daten (Journal, Manifest, Ordnernamen) mit Zeitlimit 250 ms; setzt $Matches beim Aufrufer.
# Zeitueberschreitung = nicht eindeutig pruefbar: Abbruch (Ablehnung)
function Test-Rx([string]$s, [string]$p, [switch]$i) {
  $o = [System.Text.RegularExpressions.RegexOptions]::None
  if ($i) { $o = [System.Text.RegularExpressions.RegexOptions]::IgnoreCase }
  try { $m = (New-Object System.Text.RegularExpressions.Regex($p, $o, [TimeSpan]::FromMilliseconds(250))).Match($s) }
  catch [System.Text.RegularExpressions.RegexMatchTimeoutException] { throw 'Daten nicht eindeutig pruefbar (Zeitlimit).' }
  if (-not $m.Success) { return $false }
  $g = @{}
  for ($x = 0; $x -lt $m.Groups.Count; $x++) { $g[$x] = $m.Groups[$x].Value }
  Set-Variable -Name Matches -Value $g -Scope 1
  return $true
}
# Dateien begrenzt lesen bzw. kopieren; waehrenddessen darf niemand schreiben (FileShare.Read). Bei Ueberschreitung Abbruch, Teilkopie weg.
function Read-Limited([string]$path, [long]$max) {
  $fs = [System.IO.File]::Open($path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    if ($fs.Length -gt $max) { throw ('Die Datei ist zu gross: ' + $path) }
    $buf = New-Object byte[] ([int]$fs.Length)
    $n = 0
    while ($n -lt $buf.Length) { $k = $fs.Read($buf, $n, $buf.Length - $n); if ($k -le 0) { break }; $n += $k }
    if ($n -ne $buf.Length) { throw ('Die Datei ist unvollstaendig: ' + $path) }
    return ,$buf
  } finally { $fs.Dispose() }
}
function Copy-Limited([string]$src, [string]$dst, [long]$max) {
  $in = [System.IO.File]::Open($src, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  $out = $null
  try {
    if ($in.Length -gt $max) { throw ('Die Datei ist zu gross: ' + $src) }
    $out = [System.IO.File]::Open($dst, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
    $buf = New-Object byte[] 65536
    $total = 0
    while (($k = $in.Read($buf, 0, $buf.Length)) -gt 0) {
      $total += $k
      if ($total -gt $max) { throw ('Die Datei ist zu gross: ' + $src) }
      $out.Write($buf, 0, $k)
    }
    $out.Dispose()
    $out = $null
  } catch {
    if ($out) { $out.Dispose(); $out = $null; Remove-Item -LiteralPath $dst -Force -ErrorAction SilentlyContinue }
    throw
  } finally {
    if ($out) { $out.Dispose() }
    $in.Dispose()
  }
}
# ZIP hoechstens so gross wie heruntergeladen und nie ueber 64 MB
$zipMax = [Math]::Min([long]$ZipSize, [long]67108864)
$target = Split-Path $Exe -Parent
$workReady = -not $Elevated
$result = $null
$lock = $null
$haveLock = $false
$noRestart = $false
$archive = $null
$zipStream = $null
try {
  # nur ein Update zur Zeit (Sperre bis zum Ende dieses Skripts)
  $lock = New-Object System.Threading.Mutex($false, $LockName)
  try { $haveLock = $lock.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $haveLock = $true }
  if (-not $haveLock) { throw 'Ein anderes Update laeuft gerade.' }
  # tatsaechliches Token pruefen: erhoeht nur, wenn das Programm es so gestartet hat (geschuetzter Arbeitsordner)
  $isAdmin = (New-Object System.Security.Principal.WindowsPrincipal([System.Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
  if ($isAdmin -and -not $Elevated) { throw 'Das Update laeuft unerwartet mit Administratorrechten.' }
  # erst nach bestaetigtem Ende der alten Instanz Dateien aendern
  $deadline = (Get-Date).AddSeconds(60)
  while (Test-OldInstance) {
    if ((Get-Date) -gt $deadline) { throw 'RDP Pilot wurde nicht beendet.' }
    Start-Sleep -Milliseconds 250
  }
  Start-Sleep -Milliseconds 500
  # erhoeht: nur mit ausdruecklicher Freigabe fuer genau diesen Versuch. RDP Pilot erteilt sie erst, wenn der
  # Neustarthelfer bereit ist und die Startbestaetigung geschrieben wurde; ohne Freigabe nichts veraendern.
  if ($Elevated) {
    $released = $false
    $released = ((Read-Small $ReleaseFile) -ceq $ReleaseId)
    if (-not $released) { throw 'Das Update wurde nicht freigegeben.' }
  }
  if ($Elevated) {
    $admins = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')
    $system = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
    $root = [Environment]::GetFolderPath('CommonApplicationData')
    if ((Split-Path $Work -Parent) -ne $root -or (Split-Path $Work -Leaf) -notlike ('RDP-Pilot-Update-' + $TargetId + '-*')) { throw 'Unerwarteter Arbeitsordner.' }
    # alte Arbeitsordner frueherer Updates entfernen: nur eigene (Besitzer Administratoren), keine Verknuepfungen,
    # und nur nachweislich inaktive: gleiches Ziel (diese Sperre halten wir) oder anderes Ziel ohne gehaltene Sperre
    # und mindestens eine Stunde unveraendert; Ordner ohne Zielkennung (aeltere Versionen) nur nach einer Stunde
    Get-ChildItem -LiteralPath $root -Directory -Filter 'RDP-Pilot-Update-*' -Force -ErrorAction SilentlyContinue | ForEach-Object {
      try {
        if (-not ($_.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
          $o = (Get-Acl -LiteralPath $_.FullName).GetOwner([System.Security.Principal.SecurityIdentifier])
          if ($o -eq $admins -or $o -eq $system) {
            $inactive = $false
            if (Test-Rx $_.Name '^RDP-Pilot-Update-([0-9A-F]{24})-[0-9a-f]{32}$' -i) {
              if ($Matches[1] -ceq $TargetId) { $inactive = $true }
              else {
                $held = $true
                try { $other = $null; $held = [System.Threading.Mutex]::TryOpenExisting('Global\RDP-Pilot-Update-' + $Matches[1], [ref]$other); if ($other) { $other.Dispose() } } catch { $held = $true }
                $inactive = (-not $held) -and ($_.LastWriteTimeUtc -lt [DateTime]::UtcNow.AddHours(-1))
              }
            } else {
              $inactive = $_.LastWriteTimeUtc -lt [DateTime]::UtcNow.AddHours(-1)
            }
            if (Test-Path -LiteralPath (Join-Path $_.FullName 'Wiederherstellung-offen')) { $inactive = $false }
            if ($inactive) { [System.IO.Directory]::Delete($_.FullName, $true) }
          }
        }
      } catch {}
    }
    # Arbeitsordner gleich mit Rechten anlegen (New-WorkFolder steht im Lader)
    New-WorkFolder
    $workReady = $true
    $zipWork = Join-Path $Work 'Update.zip'
    $manifestWork = Join-Path $Work 'Update.manifest'
    Copy-Limited $Zip $zipWork $zipMax
    Copy-Limited $Manifest $manifestWork 8192
  } else {
    $zipWork = $Zip
    $manifestWork = $Manifest
  }
  # Signatur des Manifests selbst pruefen (eigene Herausgeberpruefung, an der Kopie, die verwendet wird)
  $bytes = Read-Limited $manifestWork 8192
  $marker = [System.Text.Encoding]::ASCII.GetBytes([string][char]10 + 'Signatur=')
  $at = -1
  for ($i = 0; $i -le $bytes.Length - $marker.Length -and $at -lt 0; $i++) {
    $j = 0
    while ($j -lt $marker.Length -and $bytes[$i + $j] -eq $marker[$j]) { $j++ }
    if ($j -eq $marker.Length) { $at = $i }
  }
  if ($at -lt 0) { throw 'Im Manifest fehlt die Signatur.' }
  $signed = New-Object byte[] ($at + 1)
  [System.Array]::Copy($bytes, $signed, $at + 1)
  $sig = [System.Convert]::FromBase64String([System.Text.Encoding]::ASCII.GetString($bytes, $at + $marker.Length, $bytes.Length - $at - $marker.Length).Trim())
  $lines = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($signed).Split([char]10)
  $names = @('Programm', 'Version', 'Datei', 'SHA256', 'Schluessel', 'Erstellt')
  if ($lines.Count -ne 7 -or $lines[6] -ne '') { throw 'Das Manifest hat nicht den erwarteten Aufbau.' }
  $mv = @{}
  for ($i = 0; $i -lt 6; $i++) {
    $p = $names[$i] + '='
    if (-not $lines[$i].StartsWith($p, [System.StringComparison]::Ordinal)) { throw ('Im Manifest fehlt ' + $names[$i] + '.') }
    $mv[$names[$i]] = $lines[$i].Substring($p.Length)
  }
  if ($mv['Schluessel'] -ceq 'Haupt') { $keyXml = $MainKey }
  elseif ($mv['Schluessel'] -ceq 'Reserve') { $keyXml = $ReserveKey }
  else { throw 'Unbekannter Schluessel im Manifest.' }
  $csp = New-Object System.Security.Cryptography.CspParameters -ArgumentList 24
  $rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider -ArgumentList $csp
  $rsa.PersistKeyInCsp = $false
  $rsa.FromXmlString($keyXml)
  $valid = $rsa.VerifyData($signed, 'SHA256', $sig)
  $rsa.Clear()
  if (-not $valid) { throw 'Die Signatur des Updates ist ungueltig.' }
  if ($mv['Programm'] -cne 'RDP Pilot' -or $mv['Version'] -cne $Version -or $mv['Datei'] -cne $AssetName) { throw 'Das Manifest passt nicht zu diesem Update.' }
  if (-not (Test-Rx $mv['SHA256'] '^[0-9a-f]{64}$')) { throw 'Die Pruefsumme im Manifest ist ungueltig.' }
  $expected = $mv['SHA256'].ToUpperInvariant()
  if ($expected -ne $Sha256) { throw 'Die Pruefsumme im Manifest weicht von der Pruefung im Programm ab.' }
  # ZIP einmal oeffnen (waehrenddessen darf niemand schreiben oder loeschen), Pruefsumme ueber genau diesen Stream
  # berechnen und denselben Stream entpacken; er bleibt bis nach dem Austausch offen
  $zipStream = [System.IO.File]::Open($zipWork, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  if ($zipStream.Length -gt $zipMax) { throw 'Das Update ist zu gross.' }
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $hash = [System.BitConverter]::ToString($sha.ComputeHash($zipStream)).Replace('-', '')
  $sha.Dispose()
  if ($hash -ne $expected) { throw ('Die Pruefsumme des Updates stimmt nicht (erwartet ' + $expected + ', erhalten ' + $hash + ').') }
  $zipStream.Position = 0
  Add-Type -AssemblyName System.IO.Compression
  $archive = New-Object System.IO.Compression.ZipArchive($zipStream, [System.IO.Compression.ZipArchiveMode]::Read, $true)
  # nur bekannte Eintraege (feste Namen im Stammordner), je Datei begrenzt; geschrieben wird direkt aus dem Archiv ins Ziel
  function Find-Entry([string]$name, [long]$max) {
    $hits = @($archive.Entries | Where-Object { $_.FullName -eq $name })
    if ($hits.Count -gt 1) { throw ('Im ZIP steht ' + $name + ' mehrfach.') }
    if ($hits.Count -eq 0) { return $null }
    if ($hits[0].Length -gt $max) { throw ('Im ZIP ist ' + $name + ' zu gross.') }
    return $hits[0]
  }
  # erst vollstaendig in eine Hilfsdatei im Zielordner schreiben, auf den Datentraeger bringen und pruefen,
  # dann das Ziel in einem Schritt ersetzen (File.Replace bzw. File.Move): Das Ziel ist nie halb geschrieben
  function Write-Entry($entry, [string]$dst, [string]$tmp, [long]$max) {
    try {
      $in = $entry.Open()
      try {
        $out = [System.IO.File]::Open($tmp, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        try {
          $buf = New-Object byte[] 65536
          $total = 0
          while (($k = $in.Read($buf, 0, $buf.Length)) -gt 0) {
            $total += $k
            if ($total -gt $max) { throw ('Im ZIP ist ' + $entry.FullName + ' zu gross.') }
            $out.Write($buf, 0, $k)
          }
          $out.Flush($true)
        } finally { $out.Dispose() }
      } finally { $in.Dispose() }
      if ($total -ne $entry.Length) { throw ('Im ZIP ist ' + $entry.FullName + ' unvollstaendig.') }
      if (Test-Path -LiteralPath $dst) { [System.IO.File]::Replace($tmp, $dst, [NullString]::Value) }
      else { [System.IO.File]::Move($tmp, $dst) }
    } catch {
      Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
      throw
    }
  }
  # Ruecksicherung ebenso: Sicherung erst vollstaendig in eine Hilfsdatei im Zielordner, dann das Ziel in einem Schritt ersetzen
  function Restore-File([string]$src, [string]$dst) {
    $tmp = Join-Path (Split-Path $dst -Parent) ('.' + (Split-Path $dst -Leaf) + '.zurueck-' + [Guid]::NewGuid().ToString('N'))
    try {
      $in = [System.IO.File]::Open($src, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
      try {
        $out = [System.IO.File]::Open($tmp, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        try { $in.CopyTo($out); $out.Flush($true) } finally { $out.Dispose() }
        if ((Get-Item -LiteralPath $tmp).Length -ne $in.Length) { throw ('Ruecksicherung von ' + $dst + ' unvollstaendig.') }
      } finally { $in.Dispose() }
      # [NullString]::Value statt $null: PowerShell macht aus $null sonst einen leeren Text (ungueltiger Pfad)
      if (Test-Path -LiteralPath $dst) { [System.IO.File]::Replace($tmp, $dst, [NullString]::Value) }
      else { [System.IO.File]::Move($tmp, $dst) }
    } catch {
      Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
      throw
    }
  }
  $exeEntry = Find-Entry $ExeName 33554432
  if (-not $exeEntry) { throw ('Im ZIP fehlt ' + $ExeName) }
  $pairs = @(,@($exeEntry, $Exe, 33554432))
  $manualEntry = Find-Entry $ManualName 1048576
  if ($manualEntry) { $pairs += ,@($manualEntry, (Join-Path $target $ManualName), 1048576) }
  $manualEnEntry = Find-Entry $ManualEnName 1048576
  if ($manualEnEntry) { $pairs += ,@($manualEnEntry, (Join-Path $target $ManualEnName), 1048576) }
  # unter der Sperre erneut nach offenen Wiederherstellungen fuer dieses Ziel suchen (ein anderer Versuch kann seit
  # der Vorpruefung im Programm abgebrochen sein); Treffer oder fehlgeschlagene Pruefung = nichts austauschen
  $open = $null
  try {
    $roots = @(@($TempRoot, ($TargetId + '-*')), @([Environment]::GetFolderPath('CommonApplicationData'), ('RDP-Pilot-Update-' + $TargetId + '-*')))
    foreach ($r in $roots) {
      if (Test-Path -LiteralPath $r[0]) {
        foreach ($d in @(Get-ChildItem -LiteralPath $r[0] -Directory -Filter $r[1] -Force -ErrorAction Stop)) {
          if ($d.FullName -ne $Work -and (Test-Path -LiteralPath (Join-Path $d.FullName 'Wiederherstellung-offen'))) { $open = $d.FullName }
        }
      }
    }
  } catch { throw ('Offene Wiederherstellungen konnten nicht geprueft werden: ' + $_.Exception.Message) }
  if ($open) { throw ('Eine fruehere Wiederherstellung ist noch offen (' + $open + ').') }
  # Wiederherstellungsdaten dauerhaft schreiben (WriteThrough + Flush auf den Datentraeger), bevor die zugehoerige
  # Programmdatei ausgetauscht wird: Nach einem Stromausfall darf das Journal nie hinter dem Dateistand zurueckliegen.
  function Write-Durable([string]$path, [string[]]$lines, [bool]$append) {
    if ($append) { $mode = [System.IO.FileMode]::Append } else { $mode = [System.IO.FileMode]::CreateNew }
    $fs = New-Object System.IO.FileStream($path, $mode, [System.IO.FileAccess]::Write, [System.IO.FileShare]::Read, 4096, [System.IO.FileOptions]::WriteThrough)
    try {
      $nl = [string][char]13 + [char]10
      $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes(($lines -join $nl) + $nl)
      $fs.Write($bytes, 0, $bytes.Length)
      $fs.Flush($true)
    } finally { $fs.Dispose() }
  }
  function Copy-Durable([string]$src, [string]$dst) {
    $in = [System.IO.File]::Open($src, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $out = New-Object System.IO.FileStream($dst, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None, 81920, [System.IO.FileOptions]::WriteThrough)
      try { $in.CopyTo($out); $out.Flush($true) } finally { $out.Dispose() }
      if ((Get-Item -LiteralPath $dst).Length -ne $in.Length) { throw ('Sicherung von ' + $src + ' unvollstaendig.') }
    } finally { $in.Dispose() }
  }
  # Rueckfallkopien im eigenen Arbeitsordner, nicht neben den Programmdateien
  $alt = Join-Path $Work 'Alt'
  New-Item -ItemType Directory -Path $alt -Force | Out-Null
  # Journal zuerst (Format 2: geplante Dateien, dann ""Bereit""), dann der Status: Ein Status ohne vollstaendiges Journal gilt als beschaedigt.
  # Wiederherstellungsjournal: vor jedem Austausch Zielpfad, Sicherungsdatei und ob das Ziel vorher existierte
  $journal = Join-Path $Work 'Wiederherstellung.txt'
  $plan = @()
  $k = 0
  foreach ($p in $pairs) { $k++; $plan += ('Geplant ' + $k + ': Ziel: ' + $p[1]) }
  $journalHead = @((('RDP Pilot ' + $Version + ' - Wiederherstellungsjournal'), 'Journalformat 2',
    'Jede Zeile ""Vorher"" gilt als moeglicherweise ueberschrieben, auch ohne folgende Zeile ""Ersetzt"" (Abbruch waehrend des Kopierens).',
    'Wiederherstellen fuer jede Zeile ""Vorher"": bei ""Sicherung"" die Sicherungsdatei auf das Ziel zurueckkopieren (sie ist vollstaendig), bei ""Neu"" die Zieldatei loeschen, falls vorhanden.',
    '""Ersetzt n"" bestaetigt nur, dass der Austausch dieser Datei abgeschlossen wurde. Eine uebrig gebliebene ""Hilfsdatei"" kann geloescht werden.',
    '') + $plan + @('Bereit'))
  Write-Durable $journal $journalHead $false
  # Status vor dem ersten Ueberschreiben dauerhaft anlegen: bricht der Austausch ab (auch hart beendet), bleibt der
  # Arbeitsordner geschuetzt und neue Updates gesperrt. Laesst er sich nicht schreiben, wird nichts ausgetauscht.
  $pending = Join-Path $Work 'Wiederherstellung-offen'
  Write-Durable $pending @('Journalformat 2', $alt) $false
  if (-not (Test-Path -LiteralPath $pending)) { throw 'Statusdatei konnte nicht angelegt werden.' }
  $done = @()
  $i = 0
  try {
    foreach ($p in $pairs) {
      $i++
      $bak = Join-Path $alt ([string]$i)
      $tmp = Join-Path (Split-Path $p[1] -Parent) ('.' + (Split-Path $p[1] -Leaf) + '.update-' + [Guid]::NewGuid().ToString('N'))
      $had = Test-Path -LiteralPath $p[1]
      if ($had) {
        # erst vollstaendig unter Hilfsnamen kopieren, dann umbenennen: vorhandene Sicherungsdatei = vollstaendig
        Remove-Item -LiteralPath ($bak + '.teil') -Force -ErrorAction SilentlyContinue
        Copy-Durable $p[1] ($bak + '.teil')
        Move-Item -LiteralPath ($bak + '.teil') -Destination $bak -Force
        $bakHash = (Get-FileHash -LiteralPath $bak -Algorithm SHA256).Hash
        $line = 'Vorher ' + $i + ': Sicherung | Ziel: ' + $p[1] + ' | Sicherungsdatei: ' + $bak + ' | SHA256: ' + $bakHash + ' | Hilfsdatei: ' + $tmp
      } else {
        $line = 'Vorher ' + $i + ': Neu | Ziel: ' + $p[1] + ' | Hilfsdatei: ' + $tmp
      }
      Write-Durable $journal @($line) $true
      $done += ,@($p[1], $bak, $had)
      Write-Entry $p[0] $p[1] $tmp $p[2]
      Write-Durable $journal @('Ersetzt ' + $i) $true
    }
  } catch {
    # jede Datei einzeln zuruecksetzen, Fehler sammeln; bei unvollstaendiger Ruecksicherung Sicherung behalten und nicht neu starten
    $err = $_.Exception.Message
    $failed = @()
    foreach ($d in $done) {
      try {
        if ($d[2]) { Restore-File $d[1] $d[0] }
        else { Remove-Item -LiteralPath $d[0] -Force -ErrorAction Stop }
      } catch { $failed += $d[0] }
    }
    if ($failed.Count -gt 0) {
      # Status bleibt stehen: Arbeitsordner wird nie automatisch bereinigt, neue Updates sind gesperrt
      $noRestart = $true
      throw ('Ruecksicherung unvollstaendig (' + ($failed -join ', ') + '). Die alten Dateien liegen in ' + $alt + ', die Zuordnung steht in ' + $journal + '. Fehler: ' + $err)
    }
    # Ruecksicherung vollstaendig bestaetigt: Status entfernen; klappt das nicht, sicherheitshalber nicht neu starten
    try { if (Test-Path -LiteralPath $pending) { Remove-Item -LiteralPath $pending -Force -ErrorAction Stop } } catch { $noRestart = $true }
    throw
  }
  # Installation vollstaendig: erst Status entfernen, dann die Rueckfallkopien
  try { Remove-Item -LiteralPath $pending -Force -ErrorAction Stop }
  catch { $noRestart = $true; throw ('Update installiert, aber der Status in ' + $Work + ' konnte nicht entfernt werden.') }
  Remove-Item -LiteralPath $alt -Recurse -Force -ErrorAction SilentlyContinue
  $archive.Dispose()
  $zipStream.Dispose()
  Remove-Item -LiteralPath $zipWork -Force -ErrorAction SilentlyContinue
  if ($Elevated) { Remove-Item -LiteralPath $manifestWork -Force -ErrorAction SilentlyContinue }
  $result = 'OK ' + $Version
} catch {
  if ($archive) { try { $archive.Dispose() } catch {} }
  if ($zipStream) { try { $zipStream.Dispose() } catch {} }
  # Abschlussstatus: FEHLER = nichts veraendert bzw. vollstaendig zurueckgesetzt (Neustart erlaubt),
  # OFFEN = Ruecksicherung unvollstaendig (kein Neustart, Sicherung bleibt)
  if ($noRestart) { $result = 'OFFEN ' + $_.Exception.Message } else { $result = 'FEHLER ' + $_.Exception.Message }
}
if ($Elevated) {
  # Ergebnis nur in den eigenen, geschuetzten Arbeitsordner schreiben; Neustart macht der nicht erhoehte Prozess
  if ($workReady) { try { Publish-WorkResult $result } catch {} }
} else {
  try { $result | Out-File -LiteralPath $Log -Encoding utf8 } catch { $noRestart = $true }
  if (-not $noRestart) { Remove-Item -LiteralPath $Work -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($haveLock) { try { $lock.ReleaseMutex() } catch {} }
if (-not $Elevated -and -not $noRestart) {
  # nur starten, wenn die alte Instanz beendet ist (z. B. nicht nach Ablauf der Wartefrist)
  if (Test-OldInstance) {
    try { ($result + ' RDP Pilot wurde nicht neu gestartet, weil die alte Instanz noch laeuft.') | Out-File -LiteralPath $Log -Encoding utf8 } catch {}
  }
  elseif ($Tray) { Start-Program $true }
  else { Start-Program $false }
}
";

 const string RepairLoader=@"
# alte Instanz an Prozess-ID und Startzeit erkennen (eine wiederverwendete Prozess-ID gilt nicht als alte Instanz)
# Startzeit eines fremden Prozesses (UTC-Ticks) ueber OpenProcess 0x1000 und GetProcessTimes statt Process.StartTime
# (ab 1.71, globale Vorgabe vom 08.12.2026); $null = nicht lesbar
# Mit Administratorrechten nicht noetig (Startzeit ist lesbar) und nicht erlaubt: Add-Type uebersetzt ueber Dateien im
# Temp-Ordner des Benutzers, die jedes seiner Programme austauschen koennte (ab 1.83). Ausnahme: der Neustarthelfer,
# solange TEMP auf den geschuetzten Ordner zeigt ($SafeTemp).
function Get-PidStartTicks([int]$id) {
  if ($Elevated) { return $null }
  if ($SafeTemp -and -not $script:pidTimes -and $env:TEMP -ne $SafeTemp) { return $null }
  try {
    if (-not $script:pidTimes) {
      $s = '[DllImport(""kernel32.dll"")] public static extern IntPtr OpenProcess(int a, bool i, int p); [DllImport(""kernel32.dll"")] public static extern bool CloseHandle(IntPtr h); [DllImport(""kernel32.dll"")] public static extern bool GetProcessTimes(IntPtr h, out long c, out long e, out long k, out long u);'
      $script:pidTimes = Add-Type -MemberDefinition $s -Name 'Startzeit' -Namespace 'RdpPilotAlt' -PassThru
    }
    $h = $script:pidTimes::OpenProcess(0x1000, $false, $id)
    if ($h -eq [IntPtr]::Zero) { return $null }
    try {
      $c = 0L; $e = 0L; $k = 0L; $u = 0L
      if ($script:pidTimes::GetProcessTimes($h, [ref]$c, [ref]$e, [ref]$k, [ref]$u) -and $c -gt 0) { return [DateTime]::FromFileTimeUtc($c).Ticks }
      return $null
    } finally { [void]$script:pidTimes::CloseHandle($h) }
  } catch { return $null }
}
function Test-OldInstance {
  $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
  if (-not $p) { return $false }
  if ($ProcessStart -le 0) { return $true }
  $t = Get-PidStartTicks $ProcessId
  if ($t -ne $null) { return ($t -eq $ProcessStart) }
  try { return ($p.StartTime.ToUniversalTime().Ticks -eq $ProcessStart) } catch { return $true }
}
# Steuerdatei aus dem Temp-Ordner (Startdatei, Bestaetigung, Freigabe): einmal oeffnen und aus demselben Stream
# hoechstens 257 Bytes lesen; mehr als 256 Bytes oder nicht lesbar = ungueltig ($null)
function Read-Small([string]$p) {
  try {
    $fs = [System.IO.File]::Open($p, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 257
      $n = 0
      while ($n -lt 257) { $k = $fs.Read($b, $n, 257 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -gt 256) { return $null }
    return [System.Text.Encoding]::ASCII.GetString($b, 0, $n).Trim()
  } catch { return $null }
}
# Ergebnis im Arbeitsordner je Versuch als Letztes atomar veroeffentlichen: erst .teil, dann umbenennen
function Publish-WorkResult([string]$text) {
  $final = Join-Path $Work ('Update-' + $AttemptId + '.log')
  $tmp = $final + '.teil'
  Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
  $text | Out-File -LiteralPath $tmp -Encoding utf8 -ErrorAction Stop
  Move-Item -LiteralPath $tmp -Destination $final -Force -ErrorAction Stop
}
# Ergebnis dieses Versuchs selbst anzeigen (fuer wiederhergestellte Fassungen ohne Versuchskennung): hoechstens 16 KB
# aus der eigenen Ergebnisdatei, ohne die gemeinsame Update.log anzufassen
function Show-Result([bool]$failed) {
  $text = $null
  try {
    $fs = [System.IO.File]::Open($Log, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 16385
      $n = 0
      while ($n -lt 16385) { $k = $fs.Read($b, $n, 16385 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -le 16384) { $text = (New-Object System.Text.UTF8Encoding($false)).GetString($b, 0, $n).TrimStart([char]0xFEFF).Trim() }
  } catch {}
  if (-not $text) { $text = 'OFFEN Ergebnis des Updates unbekannt.' }
  $icon = 'Warning'
  if ($text.StartsWith('OK ', [StringComparison]::Ordinal)) { $icon = 'Information' }
  foreach ($pre in @('OK ', 'FEHLER ', 'ZURUECK ', 'OFFEN ')) { if ($text.StartsWith($pre, [StringComparison]::Ordinal)) { $text = $text.Substring($pre.Length); break } }
  if ($failed) {
    if ($icon -eq 'Information') { $text = $MsgDone }
    $text += ""`n`n"" + $MsgStart
    $icon = 'Warning'
  }
  try {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($text, 'RDP Pilot', 'OK', $icon)
  } catch {}
}
# Neustart mit --nach-update und Versuchskennung. Nach einer Wiederherstellung ($LegacyFallback) kann die EXE aelter
# als 1.56 sein und kennt keine Kennung: Dann normal starten und das Ergebnis dieses Versuchs hier anzeigen. Die
# gemeinsame Update.log der aelteren Fassungen wird nicht mehr beschrieben (parallele Versuche ueberschreiben sich nicht).
function Start-Program([bool]$tray) {
  $modern = $true
  if ($LegacyFallback) { try { $modern = ([Version][System.Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).FileVersion) -ge [Version]'1.56' } catch { $modern = $false } }
  $a = @()
  $own = $modern -and $AttemptId
  if ($own) { $a = @('--nach-update', $AttemptId) }
  if ($tray) { $a += '/tray' }
  $s = @{ FilePath = $Exe; PassThru = $true; ErrorAction = 'Stop' }
  if ($a.Count -gt 0) { $s.ArgumentList = $a }
  # Start gescheitert (z. B. von Windows-Sicherheit blockiert, ab 1.86) oder gleich wieder beendet, ohne das Ergebnis
  # abzuholen: selbst melden, sonst waere RDP Pilot nach dem Update ohne Hinweis weg. Kein weiterer Startversuch.
  # (Vorlage Dock Pilot 1.110; ohne Suche nach anderen Instanzen, weil RDP Pilot mehrere Fenster nebeneinander erlaubt)
  $ok = $true
  $p = $null
  try { $p = Start-Process @s } catch { $ok = $false }
  if ($ok -and $own) { try { if ($p.WaitForExit(5000) -and (Test-Path -LiteralPath $Log)) { $ok = $false } } catch {} }
  if (-not $own -or -not $ok) { Show-Result (-not $ok) }
}
$code = $null
try {
  # hoechstens 256 KB lesen; waehrend des Lesens darf niemand schreiben (FileShare.Read)
  $fs = [System.IO.File]::Open($ScriptFile, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    if ($fs.Length -gt 262144) { throw 'Das Reparatur-Skript ist zu gross.' }
    $b = New-Object byte[] ([int]$fs.Length)
    $n = 0
    while ($n -lt $b.Length) { $k = $fs.Read($b, $n, $b.Length - $n); if ($k -le 0) { break }; $n += $k }
    if ($n -ne $b.Length) { throw 'Das Reparatur-Skript ist unvollstaendig.' }
  } finally { $fs.Dispose() }
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $h = [System.BitConverter]::ToString($sha.ComputeHash($b)).Replace('-', '')
  $sha.Dispose()
  if ($h -cne $ScriptHash) { throw 'Das Reparatur-Skript wurde veraendert.' }
  $code = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($b)
} catch {
  # nichts veraendert. Erhoeht: ohne Ergebnisdatei beenden (Neustarthelfer: Ergebnis unbekannt, kein Neustart).
  # Ohne Adminrechte: FEHLER ins Protokoll und die bisherige Version wieder starten.
  if (-not $Elevated) {
    $msg = 'FEHLER Reparatur-Skript nicht geladen, nichts veraendert: ' + $_.Exception.Message
    try { $msg | Out-File -LiteralPath $Log -Encoding utf8 } catch {}
    $deadline = (Get-Date).AddSeconds(60)
    while ((Test-OldInstance) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    if (-not (Test-OldInstance)) { Start-Program $false }
  }
  exit 1
}
. ([scriptblock]::Create($code))
";

 const string RepairScript=@"
$ErrorActionPreference = 'Stop'
# Regex auf fremde Daten (Journal, Manifest, Ordnernamen) mit Zeitlimit 250 ms; setzt $Matches beim Aufrufer.
# Zeitueberschreitung = nicht eindeutig pruefbar: Abbruch (Ablehnung)
# Textdatei mit Groessengrenze: einmal oeffnen (FileShare.Read), hoechstens max Bytes lesen; mehr = Abbruch
function Read-Lines([string]$path, [int]$max) {
  $fs = [System.IO.File]::Open($path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    $b = New-Object byte[] ($max + 1)
    $n = 0
    while ($n -lt $b.Length) { $k = $fs.Read($b, $n, $b.Length - $n); if ($k -le 0) { break }; $n += $k }
  } finally { $fs.Dispose() }
  if ($n -gt $max) { throw ('Die Datei ist zu gross: ' + $path) }
  $text = (New-Object System.Text.UTF8Encoding($false)).GetString($b, 0, $n).TrimStart([char]0xFEFF).Replace([string][char]13, '')
  $parts = $text.Split([char]10)
  if ($parts.Length -gt 0 -and $parts[$parts.Length - 1] -eq '') { $parts = $parts[0..($parts.Length - 2)] }
  if ($text.Length -eq 0) { $parts = @() }
  return ,([string[]]$parts)
}
function Test-Rx([string]$s, [string]$p, [switch]$i) {
  $o = [System.Text.RegularExpressions.RegexOptions]::None
  if ($i) { $o = [System.Text.RegularExpressions.RegexOptions]::IgnoreCase }
  try { $m = (New-Object System.Text.RegularExpressions.Regex($p, $o, [TimeSpan]::FromMilliseconds(250))).Match($s) }
  catch [System.Text.RegularExpressions.RegexMatchTimeoutException] { throw 'Daten nicht eindeutig pruefbar (Zeitlimit).' }
  if (-not $m.Success) { return $false }
  $g = @{}
  for ($x = 0; $x -lt $m.Groups.Count; $x++) { $g[$x] = $m.Groups[$x].Value }
  Set-Variable -Name Matches -Value $g -Scope 1
  return $true
}
$result = $null
$noRestart = $false
$haveLock = $false
$lock = $null
$workTrusted = $false
$target = Split-Path $Exe -Parent
try {
  $deadline = (Get-Date).AddSeconds(60)
  while ((Test-OldInstance) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
  if (Test-OldInstance) { throw 'RDP Pilot wurde nicht beendet.' }
  # im Projektordner (Erstellen.bat neben der EXE) nie etwas zuruecksetzen
  if (Test-Path -LiteralPath (Join-Path $target 'Erstellen.bat')) { throw 'Im Projektordner wird nichts zurueckgesetzt.' }
  # tatsaechliches Token pruefen: erhoeht nur, wenn das Programm es so gestartet hat
  $isAdmin = (New-Object System.Security.Principal.WindowsPrincipal([System.Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
  if ($isAdmin -and -not $Elevated) { throw 'Die Wiederherstellung laeuft unerwartet mit Administratorrechten.' }
  # erhoeht: nur mit ausdruecklicher Freigabe fuer genau diesen Versuch. RDP Pilot erteilt sie erst, wenn der
  # Neustarthelfer bereit ist und die Startbestaetigung geschrieben wurde; ohne Freigabe nichts veraendern.
  if ($Elevated) {
    $released = $false
    $released = ((Read-Small $ReleaseFile) -ceq $ReleaseId)
    if (-not $released) { throw 'Die Wiederherstellung wurde nicht freigegeben.' }
  }
  # dieselbe Sperre wie das Update: nie zwei Wiederherstellungen oder Update und Wiederherstellung gleichzeitig
  $lock = New-Object System.Threading.Mutex($false, $LockName)
  try { $haveLock = $lock.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $haveLock = $true }
  if (-not $haveLock) { throw 'Ein anderes Update laeuft gerade.' }
  # unter der Sperre erneut pruefen: Eine andere Wiederherstellung kann inzwischen fertig sein
  if (-not (Test-Path -LiteralPath (Join-Path $Work 'Wiederherstellung-offen'))) { throw 'Es ist keine Wiederherstellung mehr offen.' }
  $item = Get-Item -LiteralPath $Work -Force
  if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) { throw 'Unerwarteter Arbeitsordner.' }
  if ($Elevated) {
    $admins = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')
    $system = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
    $root = [Environment]::GetFolderPath('CommonApplicationData')
    if ((Split-Path $Work -Parent) -ne $root -or (Split-Path $Work -Leaf) -notlike ('RDP-Pilot-Update-' + $TargetId + '-*')) { throw 'Unerwarteter Arbeitsordner.' }
    $o = (Get-Acl -LiteralPath $Work).GetOwner([System.Security.Principal.SecurityIdentifier])
    if (-not ($o -eq $admins -or $o -eq $system)) { throw 'Der Arbeitsordner ist nicht geschuetzt.' }
  }
  # Erhoeht: Arbeitsordner, Journal, Ordner Alt und jede Sicherung muessen den Administratoren oder SYSTEM gehoeren,
  # duerfen keine Umleitung sein und duerfen fuer niemand anderen beschreibbar sein (wirksame ACL, ohne reine
  # Vererbungseintraege). Sonst koennte ein Prozess ohne Adminrechte untergeschobene Dateien zuruecksetzen lassen.
  $trusted = @('S-1-5-32-544', 'S-1-5-18', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464')
  $writeMask = 0x2 -bor 0x4 -bor 0x10 -bor 0x40 -bor 0x100 -bor 0x10000 -bor 0x40000 -bor 0x80000 -bor 0x10000000 -bor 0x40000000
  function Assert-Protected([string]$p) {
    if (-not $Elevated) { return }
    $it = Get-Item -LiteralPath $p -Force
    if ($it.Attributes -band [System.IO.FileAttributes]::ReparsePoint) { throw ('Unerwartete Umleitung: ' + $p) }
    $acl = Get-Acl -LiteralPath $p
    if ($trusted -notcontains $acl.GetOwner([System.Security.Principal.SecurityIdentifier]).Value) { throw ('Nicht geschuetzt (Besitzer): ' + $p) }
    foreach ($rule in $acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier])) {
      if ($rule.AccessControlType -ne [System.Security.AccessControl.AccessControlType]::Allow) { continue }
      if ($rule.PropagationFlags -band [System.Security.AccessControl.PropagationFlags]::InheritOnly) { continue }
      if ($trusted -contains $rule.IdentityReference.Value) { continue }
      if (([int64]$rule.FileSystemRights -band $writeMask) -ne 0) { throw ('Nicht geschuetzt (Schreibrecht fuer ' + $rule.IdentityReference.Value + '): ' + $p) }
    }
  }
  Assert-Protected $Work
  function Restore-File([string]$src, [string]$dst) {
    $tmp = Join-Path (Split-Path $dst -Parent) ('.' + (Split-Path $dst -Leaf) + '.zurueck-' + [Guid]::NewGuid().ToString('N'))
    try {
      $in = [System.IO.File]::Open($src, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
      try {
        $out = [System.IO.File]::Open($tmp, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        try { $in.CopyTo($out); $out.Flush($true) } finally { $out.Dispose() }
        if ((Get-Item -LiteralPath $tmp).Length -ne $in.Length) { throw ('Ruecksicherung von ' + $dst + ' unvollstaendig.') }
      } finally { $in.Dispose() }
      if (Test-Path -LiteralPath $dst) { [System.IO.File]::Replace($tmp, $dst, [NullString]::Value) }
      else { [System.IO.File]::Move($tmp, $dst) }
    } catch {
      Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
      throw
    }
  }
  $allowed = @($Exe, (Join-Path $target $ManualName), (Join-Path $target $ManualEnName))
  $journal = Join-Path $Work 'Wiederherstellung.txt'
  # Journal vollstaendig und streng pruefen, bevor irgendetwas zurueckgesetzt wird (dieselben Regeln wie im Programm,
  # ReadMarker/ReadJournal). Passt etwas nicht: Stand ungeklaert, Merker bleibt, kein Neustart (OFFEN).
  # Drei Formate: Format 2 (Merker ""Journalformat 2"" + Alt-Ordner; Formatzeile, ""Geplant 1..n"", ""Bereit"", Hash,
  # ""Ersetzt"" Pflicht), Format 1.55 (Merker nur Alt-Ordner; ""Bereit"", Hash, ""Ersetzt"" optional), Format 1.54
  # (Merker nur Alt-Ordner; ohne ""Bereit"" und Hash). Unbekannter Merker oder fehlendes Journal: ungeklaert.
  $noRestart = $true
  $markerFile = Join-Path $Work 'Wiederherstellung-offen'
  Assert-Protected $markerFile
  $altDir = Join-Path $Work 'Alt'
  $mraw = Read-Lines $markerFile 4096
  $mlines = @($mraw | ForEach-Object { $_.Trim().TrimStart([char]0xFEFF) } | Where-Object { $_.Length -gt 0 })
  if ($mlines.Count -eq 2 -and $mlines[0] -ceq 'Journalformat 2' -and $mlines[1] -eq $altDir) { $format2 = $true }
  elseif ($mlines.Count -eq 1 -and $mlines[0] -eq $altDir) { $format2 = $false }
  else { throw 'Der Status ist nicht lesbar.' }
  $entries = @()
  $keywords = '^(Bereit$|Journalformat 2$|Geplant |Vorher |Ersetzt )'
  if (-not (Test-Path -LiteralPath $journal -PathType Leaf)) { throw 'Das Wiederherstellungsjournal fehlt.' }
  Assert-Protected $journal
  if (Test-Path -LiteralPath $altDir) { Assert-Protected $altDir }
  $workTrusted = $true
  $lines = Read-Lines $journal 65536
  if ($lines.Count -lt 2 -or -not $lines[0].StartsWith('RDP Pilot ') -or -not $lines[0].EndsWith(' - Wiederherstellungsjournal')) { throw 'Das Journal ist nicht lesbar.' }
  $format155 = (-not $format2) -and ($lines -ccontains 'Bereit')
  $withHash = $format2 -or $format155
  # Altformat 1.54 ohne Pruefsummen: mit Administratorrechten nichts zurueckspielen (Sicherungen nicht pruefbar),
  # sondern abbrechen; RDP Pilot verweist auf die Neuinstallation aus dem signierten Paket
  if ($Elevated -and -not $withHash) { throw 'Altes Journal ohne Pruefsummen: mit Administratorrechten wird nicht zurueckgesetzt, bitte neu installieren.' }
  $planned = @()
  $i = 1
  if ($format2) {
    if ($lines[1] -cne 'Journalformat 2') { throw 'Das Journal ist nicht lesbar.' }
    $i = 2
  }
  if ($format2) { $first = 'Geplant ' } elseif ($format155) { $first = 'Bereit' } else { $first = 'Vorher ' }
  while ($i -lt $lines.Count -and -not $lines[$i].StartsWith($first)) { if (Test-Rx $lines[$i] $keywords) { throw 'Das Journal ist nicht lesbar.' }; $i++ }
  if ($format2) {
    while ($i -lt $lines.Count -and $lines[$i].StartsWith('Geplant ')) {
      if (-not (Test-Rx $lines[$i] '^Geplant (\d+): Ziel: ([^|]+)$')) { throw 'Das Journal ist nicht lesbar.' }
      if ($Matches[1] -ne [string]($planned.Count + 1) -or $allowed -notcontains $Matches[2] -or $planned -contains $Matches[2]) { throw 'Unerwarteter Eintrag im Journal.' }
      $planned += $Matches[2]
      $i++
    }
    if ($planned.Count -eq 0) { throw 'Das Journal ist unvollstaendig.' }
  }
  if ($withHash) {
    if ($i -ge $lines.Count -or $lines[$i] -cne 'Bereit') { throw 'Das Journal ist unvollstaendig.' }
    $i++
  }
  $replacedLast = $true
    for (; $i -lt $lines.Count; $i++) {
      $line = $lines[$i]
      if (Test-Rx $line '^Ersetzt (\d+)$') {
        if ($entries.Count -eq 0 -or $replacedLast -or $Matches[1] -ne $entries[$entries.Count - 1].N) { throw 'Das Journal ist nicht lesbar.' }
        $replacedLast = $true
        continue
      }
      if ($withHash) { $ok = Test-Rx $line '^Vorher (\d+): (Sicherung|Neu) \| Ziel: ([^|]+?)(?: \| Sicherungsdatei: [^|]+? \| SHA256: ([0-9A-F]{64}))? \| Hilfsdatei: ([^|]+)$' }
      else { $ok = Test-Rx $line '^Vorher (\d+): (Sicherung|Neu) \| Ziel: ([^|]+?)()(?: \| Sicherungsdatei: [^|]+?)? \| Hilfsdatei: ([^|]+)$' }
      if (-not $ok) { throw 'Das Journal ist nicht lesbar.' }
      $e = @{ N = $Matches[1]; Kind = $Matches[2]; Dst = $Matches[3]; Hash = [string]$Matches[4]; Tmp = $Matches[5] }
      if ($e.N -ne [string]($entries.Count + 1) -or ($format2 -and $entries.Count -gt 0 -and -not $replacedLast) -or $allowed -notcontains $e.Dst) { throw 'Unerwarteter Eintrag im Journal.' }
      if ($format2 -and ($entries.Count -ge $planned.Count -or $planned[$entries.Count] -ne $e.Dst)) { throw 'Unerwarteter Eintrag im Journal.' }
      if ($withHash) {
        if ($e.Kind -eq 'Sicherung' -and $e.Hash.Length -eq 0) { throw 'Das Journal ist nicht lesbar.' }
        if ($e.Kind -eq 'Neu' -and $line.Contains(' | Sicherungsdatei: ')) { throw 'Das Journal ist nicht lesbar.' }
      }
      if ($e.Kind -eq 'Sicherung') {
        $alt = Join-Path $Work 'Alt'
        $e.Bak = Join-Path $alt $e.N
        # Stromausfall zwischen Kopie und Umbenennen: die vollstaendige .teil-Datei nur mit passender Pruefsumme nehmen
        if (-not (Test-Path -LiteralPath $e.Bak -PathType Leaf) -and $e.Hash.Length -gt 0 -and (Test-Path -LiteralPath ($e.Bak + '.teil') -PathType Leaf)) { $e.Bak = $e.Bak + '.teil' }
        if (-not (Test-Path -LiteralPath $e.Bak -PathType Leaf)) { throw ('Sicherung fehlt: ' + $e.Bak) }
        Assert-Protected $alt
        Assert-Protected $e.Bak
        $bakHash = (Get-FileHash -LiteralPath $e.Bak -Algorithm SHA256).Hash
        if ($e.Hash.Length -gt 0 -and $bakHash -ne $e.Hash) { throw ('Sicherung veraendert: ' + $e.Bak) }
        $e.Hash = $bakHash
      }
      foreach ($x in $entries) { if ($x.Dst -eq $e.Dst) { throw 'Das Journal nennt ein Ziel doppelt.' } }
      $entries += ,$e
      $replacedLast = $false
  }
  # ab hier kann schon eine Datei zurueckgesetzt sein: jeder Abbruch ist OFFEN (Merker bleibt, kein Neustart)
  $failed = @()
  foreach ($e in $entries) {
    $kind = $e.Kind; $dst = $e.Dst; $tmp = $e.Tmp
    try {
      if ($kind -eq 'Sicherung') {
        $bak = $e.Bak
        $same = (Test-Path -LiteralPath $dst) -and ((Get-FileHash -LiteralPath $dst -Algorithm SHA256).Hash -eq $e.Hash)
        if (-not $same) { Restore-File $bak $dst }
      } elseif (Test-Path -LiteralPath $dst) {
        Remove-Item -LiteralPath $dst -Force
      }
      if ((Split-Path $tmp -Parent) -eq $target -and (Split-Path $tmp -Leaf) -like ('.' + (Split-Path $dst -Leaf) + '.update-*')) {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
      }
    } catch { $failed += ($dst + ': ' + $_.Exception.Message) }
  }
  if ($failed.Count -gt 0) { $noRestart = $true; throw ('Wiederherstellung unvollstaendig (' + ($failed -join '; ') + ').') }
  Remove-Item -LiteralPath (Join-Path $Work 'Wiederherstellung-offen') -Force
  # vollstaendig zurueckgesetzt und Merker entfernt: Neustart erlaubt
  $noRestart = $false
  $result = 'ZURUECK Die vorherige Version wurde wiederhergestellt.'
} catch {
  if ($noRestart) { $result = 'OFFEN ' + $_.Exception.Message } else { $result = 'FEHLER ' + $_.Exception.Message }
}
if ($haveLock) { try { $lock.ReleaseMutex() } catch {} }
if ($Elevated) {
  # Ergebnis nur in einen gepruefen Arbeitsordner; sonst ohne Ergebnisdatei beenden (Neustarthelfer: Ergebnis unbekannt,
  # kein Neustart)
  if (-not $workTrusted) { if ($haveLock) { try { $lock.ReleaseMutex() } catch {} }; exit 1 }
  try { Publish-WorkResult $result } catch {}
} else {
  try { $result | Out-File -LiteralPath $Log -Encoding utf8 } catch { $noRestart = $true }
  if ($result.StartsWith('ZURUECK')) { Remove-Item -LiteralPath $Work -Recurse -Force -ErrorAction SilentlyContinue }
  if (-not $noRestart -and -not (Test-OldInstance)) {
    if ($Tray) { Start-Program $true }
    else { Start-Program $false }
  }
}
";

 const string RestartScript=@"
# alte Instanz an Prozess-ID und Startzeit erkennen (eine wiederverwendete Prozess-ID gilt nicht als alte Instanz)
# Startzeit eines fremden Prozesses (UTC-Ticks) ueber OpenProcess 0x1000 und GetProcessTimes statt Process.StartTime
# (ab 1.71, globale Vorgabe vom 08.12.2026); $null = nicht lesbar
# Mit Administratorrechten nicht noetig (Startzeit ist lesbar) und nicht erlaubt: Add-Type uebersetzt ueber Dateien im
# Temp-Ordner des Benutzers, die jedes seiner Programme austauschen koennte (ab 1.83). Ausnahme: der Neustarthelfer,
# solange TEMP auf den geschuetzten Ordner zeigt ($SafeTemp).
function Get-PidStartTicks([int]$id) {
  if ($Elevated) { return $null }
  if ($SafeTemp -and -not $script:pidTimes -and $env:TEMP -ne $SafeTemp) { return $null }
  try {
    if (-not $script:pidTimes) {
      $s = '[DllImport(""kernel32.dll"")] public static extern IntPtr OpenProcess(int a, bool i, int p); [DllImport(""kernel32.dll"")] public static extern bool CloseHandle(IntPtr h); [DllImport(""kernel32.dll"")] public static extern bool GetProcessTimes(IntPtr h, out long c, out long e, out long k, out long u);'
      $script:pidTimes = Add-Type -MemberDefinition $s -Name 'Startzeit' -Namespace 'RdpPilotAlt' -PassThru
    }
    $h = $script:pidTimes::OpenProcess(0x1000, $false, $id)
    if ($h -eq [IntPtr]::Zero) { return $null }
    try {
      $c = 0L; $e = 0L; $k = 0L; $u = 0L
      if ($script:pidTimes::GetProcessTimes($h, [ref]$c, [ref]$e, [ref]$k, [ref]$u) -and $c -gt 0) { return [DateTime]::FromFileTimeUtc($c).Ticks }
      return $null
    } finally { [void]$script:pidTimes::CloseHandle($h) }
  } catch { return $null }
}
function Test-OldInstance {
  $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
  if (-not $p) { return $false }
  if ($ProcessStart -le 0) { return $true }
  $t = Get-PidStartTicks $ProcessId
  if ($t -ne $null) { return ($t -eq $ProcessStart) }
  try { return ($p.StartTime.ToUniversalTime().Ticks -eq $ProcessStart) } catch { return $true }
}
# Steuerdatei aus dem Temp-Ordner (Startdatei, Bestaetigung, Freigabe): einmal oeffnen und aus demselben Stream
# hoechstens 257 Bytes lesen; mehr als 256 Bytes oder nicht lesbar = ungueltig ($null)
function Read-Small([string]$p) {
  try {
    $fs = [System.IO.File]::Open($p, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 257
      $n = 0
      while ($n -lt 257) { $k = $fs.Read($b, $n, 257 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -gt 256) { return $null }
    return [System.Text.Encoding]::ASCII.GetString($b, 0, $n).Trim()
  } catch { return $null }
}
# Ergebnis selbst anzeigen (fehlte hier bis 1.85, der Aufruf in Start-Program blieb ohne Wirkung); es steht schon in $text
function Show-Result([bool]$failed) {
  $m = [string]$text
  $icon = 'Warning'
  if ($m.StartsWith('OK ')) { $icon = 'Information' }
  $m = $m.Substring($m.IndexOf(' ') + 1)
  if ($failed) {
    if ($icon -eq 'Information') { $m = $MsgDone; $icon = 'Warning' }
    $m += ""`n`n"" + $MsgStart
  }
  try {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($m, 'RDP Pilot', 'OK', $icon)
  } catch {}
}
# Neustart mit --nach-update und Versuchskennung. Nach einer Wiederherstellung ($LegacyFallback) kann die EXE aelter
# als 1.56 sein und kennt keine Kennung: Dann normal starten und das Ergebnis dieses Versuchs hier anzeigen. Die
# gemeinsame Update.log der aelteren Fassungen wird nicht mehr beschrieben (parallele Versuche ueberschreiben sich nicht).
function Start-Program([bool]$tray) {
  $modern = $true
  # erhoeht liegt das Ergebnis im geschuetzten Ordner, den erst 1.83 kennt; aeltere Fassungen: hier anzeigen
  $min = '1.56'
  if ($SafeTemp) { $min = '1.83' }
  if ($LegacyFallback) { try { $modern = ([Version][System.Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).FileVersion) -ge [Version]$min } catch { $modern = $false } }
  $a = @()
  $own = $modern -and $AttemptId
  if ($own) { $a = @('--nach-update', $AttemptId) }
  if ($tray) { $a += '/tray' }
  $s = @{ FilePath = $Exe; PassThru = $true; ErrorAction = 'Stop' }
  if ($a.Count -gt 0) { $s.ArgumentList = $a }
  # Start gescheitert (z. B. von Windows-Sicherheit blockiert, ab 1.86) oder gleich wieder beendet, ohne das Ergebnis
  # abzuholen: selbst melden, sonst waere RDP Pilot nach dem Update ohne Hinweis weg. Kein weiterer Startversuch.
  # (Vorlage Dock Pilot 1.110; ohne Suche nach anderen Instanzen, weil RDP Pilot mehrere Fenster nebeneinander erlaubt)
  $ok = $true
  $p = $null
  try { $p = Start-Process @s } catch { $ok = $false }
  if ($ok -and $own) { try { if ($p.WaitForExit(5000) -and (Test-Path -LiteralPath $Log)) { $ok = $false } } catch {} }
  if (-not $own -or -not $ok) { Show-Result (-not $ok) }
}
$ErrorActionPreference = 'SilentlyContinue'
# Laeuft der Helfer mit Administratorrechten (keine normalen Rechte auf diesem System), uebersetzt Add-Type im geschuetzten
# Ordner statt im Temp-Ordner. Beide Typen vor dem Neustart laden, dann die Umgebung zuruecksetzen: RDP Pilot erbt sie.
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
if ($SafeTemp) {
  $env:TEMP = $SafeTemp
  $env:TMP = $SafeTemp
  [void](Get-PidStartTicks $ProcessId)
}
# Startbestaetigung abwarten: RDP Pilot schreibt nach dem Start des erhoehten Skripts dessen Prozess-ID in $StartFile
# (oder ABBRUCH). Endet RDP Pilot ohne Bestaetigung bzw. kommt ABBRUCH, wurde nichts Erhoehtes gestartet: beenden.
$Installer = 0
# Bereitschaft melden: erst danach startet RDP Pilot das erhoehte Skript
try { 'bereit' | Out-File -LiteralPath $ReadyFile -Encoding ascii } catch {}
$end = (Get-Date).AddMinutes(15)
while ((Get-Date) -lt $end) {
  if (Test-Path -LiteralPath $StartFile) {
    $s = [string](Read-Small $StartFile)
    Remove-Item -LiteralPath $StartFile -Force
    $t = $s.Trim(); if ($t.Length -ge 1 -and $t.Length -le 10 -and $t.Trim('0123456789'.ToCharArray()).Length -eq 0) { $Installer = [int]$t }
    break
  }
  if (-not (Test-OldInstance)) {
    Start-Sleep -Milliseconds 500
    if (-not (Test-Path -LiteralPath $StartFile)) { break }
  } else { Start-Sleep -Milliseconds 250 }
}
if ($Installer -le 0) { exit }
# Handle auf genau diesen Prozess oeffnen (SYNCHRONIZE | QUERY_LIMITED_INFORMATION, auch fuer erhoehte Prozesse
# erlaubt). RDP Pilot haelt seinen eigenen Handle offen, bis diese Bestaetigung da ist: Die Prozess-ID kann bis
# dahin nicht neu vergeben werden, danach haelt dieser Handle den Prozess fest.
$hInst = [IntPtr]::Zero
$k32 = $null
$waitNote = $null
try {
  $sig = '[DllImport(""kernel32.dll"", SetLastError = true)] public static extern IntPtr OpenProcess(int access, bool inherit, int pid); [DllImport(""kernel32.dll"", SetLastError = true)] public static extern uint WaitForSingleObject(IntPtr handle, int ms); [DllImport(""kernel32.dll"")] public static extern bool CloseHandle(IntPtr handle); [DllImport(""kernel32.dll"")] public static extern bool GetProcessTimes(IntPtr handle, out long creation, out long exit, out long kernel, out long user);'
  $k32 = Add-Type -MemberDefinition $sig -Name 'Warten' -Namespace 'RdpPilotNeustart' -PassThru
  $hInst = $k32::OpenProcess(0x00101000, $false, $Installer)
  if ($hInst -eq [IntPtr]::Zero) { $waitNote = 'Kein Zugriff auf das Update (Windows-Fehler ' + [System.Runtime.InteropServices.Marshal]::GetLastWin32Error() + '), Rueckfall auf die Prozess-ID.' }
} catch { $waitNote = 'Warten ueber Handle nicht moeglich, Rueckfall auf die Prozess-ID: ' + $_.Exception.Message }
if ($SafeTemp) {
  $env:TEMP = $oldTemp
  $env:TMP = $oldTmp
}
# Startzeit des erhoehten Skripts merken (ueber den Handle bzw. OpenProcess 0x1000), damit im Rueckfall auf die
# Prozess-ID ein Prozess mit anderer Startzeit nicht als das Update gilt
function Get-StartTicks([IntPtr]$h) {
  if ($h -eq [IntPtr]::Zero -or -not $k32) { return $null }
  $c = 0L; $e = 0L; $kt = 0L; $u = 0L
  if ($k32::GetProcessTimes($h, [ref]$c, [ref]$e, [ref]$kt, [ref]$u)) { return $c }
  return $null
}
function Get-InstallerTicks {
  if ($hInst -ne [IntPtr]::Zero) { return (Get-StartTicks $hInst) }
  if (-not $k32) { return $null }
  $hq = $k32::OpenProcess(0x1000, $false, $Installer)
  if ($hq -eq [IntPtr]::Zero) { return $null }
  try { return (Get-StartTicks $hq) } finally { [void]$k32::CloseHandle($hq) }
}
$instTicks = Get-InstallerTicks
# Kein Handle (z. B. UAC mit einem anderen Administratorkonto): Rueckfall auf die Prozess-ID. Bis zur Bestaetigung
# haelt RDP Pilot seinen eigenen Handle offen; die Prozess-ID kann bis dahin nicht neu vergeben werden.
# Empfang bestaetigen: erst danach gibt RDP Pilot das erhoehte Skript frei
try { [string]$Installer | Out-File -LiteralPath $AckFile -Encoding ascii } catch { exit }
# $true = laeuft noch. Liegt das Ergebnis dieses Versuchs vor, ist das Skript fertig (es schreibt es als Letztes).
# WAIT_OBJECT_0 (0) = beendet, WAIT_TIMEOUT (258) = laeuft; WAIT_FAILED: Fehlercode merken und ab dann ueber die
# Prozess-ID pruefen. Im Rueckfall gilt ein Prozess mit anderer Startzeit nicht als das Update.
$workLog = Join-Path $Work ('Update-' + $AttemptId + '.log')
$unclearEnd = $null
# $endConfirmed: Ende des Updates belegt (Ergebnisdatei, Handle signalisiert, kein Prozess mit der ID, andere
# Startzeit). Nur dann darf der Versuchsordner geloescht werden; sonst bleibt er fuer die spaetere Bereinigung.
$endConfirmed = $false
function Test-Installer {
  if (Test-Path -LiteralPath $workLog) { $script:endConfirmed = $true; return $false }
  if ($hInst -ne [IntPtr]::Zero) {
    $r = $k32::WaitForSingleObject($hInst, 0)
    if ($r -eq 0) { $script:endConfirmed = $true; return $false }
    if ($r -eq 258) { return $true }
    $script:waitNote = 'Warten auf das Update fehlgeschlagen (Windows-Fehler ' + [System.Runtime.InteropServices.Marshal]::GetLastWin32Error() + '), Rueckfall auf die Prozess-ID.'
    try { [void]$k32::CloseHandle($hInst) } catch {}
    $script:hInst = [IntPtr]::Zero
  }
  $p = Get-Process -Id $Installer -ErrorAction SilentlyContinue
  if (-not $p) { $script:endConfirmed = $true; return $false }
  # Startzeit vergleichbar: gleiche Startzeit = noch das Update, andere = beendet. Laesst sich die aktuelle Startzeit
  # nicht lesen (ab 1.70, Befund P3 vom 07.12.2026), ist die Identitaet ebenso ungeklaert wie ohne gemerkte Startzeit.
  if ($instTicks -ne $null) {
    $now = Get-InstallerTicks
    if ($now -ne $null) { if ($now -ne $instTicks) { $script:endConfirmed = $true; return $false }; return $true }
  }
  # Identitaet ungeklaert (kein Handle, Startzeit nicht vergleichbar): Ein Prozess mit dieser ID beweist nichts. Dann zaehlt nur
  # noch die Ergebnisdatei dieses Versuchs (oben); kommt sie nicht innerhalb einer kurzen Frist, endet das Warten,
  # und ohne Ergebnis wird ein unklarer Zustand gemeldet (kein Neustart). Nur wenn gar kein Prozess mit dieser ID
  # mehr laeuft, ist das Update sicher beendet (siehe oben).
  if (-not $waitNote) { $script:waitNote = 'Das Update liess sich nur ueber die Prozess-ID verfolgen.' }
  if ($script:unclearEnd -eq $null) { $script:unclearEnd = (Get-Date).AddMinutes(2) }
  return ((Get-Date) -lt $script:unclearEnd)
}
# Neustart erst nach bestaetigtem Ende des Installers; bei Fristablauf Fehler melden und nicht starten
$end = (Get-Date).AddMinutes(15)
$finished = $false
while ((Get-Date) -lt $end) {
  if (-not (Test-Installer)) { $finished = $true; break }
  Start-Sleep -Milliseconds 500
}
if ($hInst -ne [IntPtr]::Zero) { try { [void]$k32::CloseHandle($hInst) } catch {} }
if (-not $finished) {
  $msg = 'FEHLER Das Update ist nach 15 Minuten nicht fertig geworden. RDP Pilot wurde nicht neu gestartet.'
  if ($waitNote) { $msg += ' ' + $waitNote }
  $msg | Out-File -LiteralPath $Log -Encoding utf8
  exit
}
Start-Sleep -Milliseconds 300
$text = $null
try {
  $fs = [System.IO.File]::Open($workLog, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    $b = New-Object byte[] 16385
    $n = 0
    while ($n -lt 16385) { $k = $fs.Read($b, $n, 16385 - $n); if ($k -le 0) { break }; $n += $k }
  } finally { $fs.Dispose() }
  if ($n -le 16384) { $text = (New-Object System.Text.UTF8Encoding($false)).GetString($b, 0, $n).TrimStart([char]0xFEFF) }
} catch {}
if ($text) { $text = $text.Trim() }
# Versuchsordner (Eingabedateien des Updates) nur bei belegtem Ende loeschen: Laeuft das Update moeglicherweise noch,
# bleibt er erhalten und wird spaeter von der Bereinigung entfernt
if ($Attempt -and $endConfirmed) { Remove-Item -LiteralPath $Attempt -Recurse -Force }
# Neustart nur bei eindeutigem Abschluss: installiert (OK) oder nichts veraendert bzw. vollstaendig zurueckgesetzt (FEHLER)
$clear = $text -and ($text.StartsWith('OK ', [StringComparison]::Ordinal) -or $text.StartsWith('FEHLER ', [StringComparison]::Ordinal) -or $text.StartsWith('ZURUECK ', [StringComparison]::Ordinal)) -and -not (Test-Path -LiteralPath (Join-Path $Work 'Wiederherstellung-offen'))
if (-not $clear) {
  if (-not $text) { $text = 'OFFEN Ergebnis des Updates unbekannt.'; if ($waitNote) { $text += ' ' + $waitNote } }
  ($text + ' RDP Pilot wurde nicht neu gestartet.') | Out-File -LiteralPath $Log -Encoding utf8
  exit
}
$text | Out-File -LiteralPath $Log -Encoding utf8
# alte Instanz muss beendet sein (Ladefehler kommen sehr frueh)
$deadline = (Get-Date).AddSeconds(60)
while ((Test-OldInstance) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
if (Test-OldInstance) {
  ($text + ' RDP Pilot wurde nicht neu gestartet, weil die alte Instanz noch laeuft.') | Out-File -LiteralPath $Log -Encoding utf8
  exit
}
if ($Tray) { Start-Program $true }
else { Start-Program $false }
";

 // Aus dem Release-Text nur einen Abschnitt ("## Änderungen" bzw. "## Changes"), Punkte als "•", ohne Markdown
 internal static string ExtractNotes(string body,string heading) {
  if(String.IsNullOrEmpty(body))return "";
  var lines=body.Replace("\r\n","\n").Split('\n');
  var sb=new StringBuilder();
  bool inside=false,any=false;
  foreach(string raw in lines) {
   string l=raw.Trim();
   if(l.StartsWith("#")) {
    if(inside)break;
    inside=l.TrimStart('#').Trim().StartsWith(heading,StringComparison.OrdinalIgnoreCase);
    continue;
   }
   if(!inside||l.Length==0)continue;
   if(l.StartsWith("- ")||l.StartsWith("* "))l="•  "+l.Substring(2).Trim();
   l=l.Replace("**","").Replace("`","");
   if(any)sb.Append("\r\n");
   sb.Append(l);
   any=true;
  }
  return sb.ToString();
 }
}

enum UpdateKind {Unknown,Current,Available,Failed,Checking,PreRelease}

// Stand der Update-Prüfung für das Info-Fenster: Überschrift, zweite Zeile und
// technischer Originaltext für "Details" (More, nur bei Fehlern)
sealed class UpdateStatus {
 public readonly UpdateKind Kind;
 public readonly string Title,Detail,More;
 public UpdateStatus(UpdateKind kind,string title,string detail):this(kind,title,detail,null){}
 public UpdateStatus(UpdateKind kind,string title,string detail,string more){Kind=kind;Title=title;Detail=detail??"";More=more??"";}

 // Stand aus einer Ausnahme der Prüfung: feste Kurzmeldung, Originaltext in den Details
 public static UpdateStatus FromError(Exception ex) {
  if(ex is UpdateCheck.PreReleaseOnlyException)
   return new UpdateStatus(UpdateKind.PreRelease,L.T("Nur Vorabversionen"),L.T("Noch keine fertige Version."));
  string shortText=ex.Message??"";
  string more=ex.Data.Contains("Detail")?ex.Data["Detail"] as string:null;
  // Unbekannter Fehler: kein eigener Text, nur "Details" mit der Originalmeldung
  if(more==null&&!IsShort(shortText)){more=shortText;shortText="";}
  return new UpdateStatus(UpdateKind.Failed,L.T("Prüfung nicht möglich"),L.Shown(shortText),more);
 }
 static bool IsShort(string t) {
  foreach(var k in new[]{"Nicht erreichbar.","Keine Verbindung.","Keine Antwort.","Zu viele Anfragen.","Antwort unlesbar."})
   if(t==k)return true;
  return false;
 }
}

// Verbindung des Info-Fensters zur Update-Prüfung im Hauptfenster
sealed class UpdateHooks {
 public Func<UpdateStatus> Status;
 public Func<bool> Auto;                 // "Automatisch prüfen" (aus: "Automatische Prüfung aus" im Info-Fenster)
 public Func<Task<UpdateStatus>> CheckNow;
 public Func<bool> CanInstall;
 public Action Install;
 public Action OpenPage;
}

// Symbole aus Segoe Fluent Icons, nach den tatsächlich gezeichneten Pixeln zentriert
static class Glyphs {
 public const string Completed="",Download="",Warning="",Info="",Sync="",Refresh="",Globe="",Later=""; // Release-Seite Globus, Später Uhr (feste Symbolliste)

 public static Bitmap Render(string glyph,Color color,int size) {
  if(String.IsNullOrEmpty(glyph))return null;
  try {
   using(var font=new Font(Ui.IconFont!=null?Ui.IconFont.FontFamily.Name:"Segoe MDL2 Assets",size,GraphicsUnit.Pixel)) {
    int big=size*2;
    using(var work=new Bitmap(big,big,PixelFormat.Format32bppArgb)) {
     using(var g=Graphics.FromImage(work)) {
      g.Clear(Color.Transparent);
      g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
      using(var b=new SolidBrush(color))
      using(var sf=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
       g.DrawString(glyph,font,b,new RectangleF(0,0,big,big),sf);
     }
     // sichtbaren Bereich ermitteln und mittig in das Ergebnis setzen
     int minX=big,minY=big,maxX=-1,maxY=-1;
     var data=work.LockBits(new Rectangle(0,0,big,big),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
     var px=new byte[data.Stride*big];
     Marshal.Copy(data.Scan0,px,0,px.Length);
     work.UnlockBits(data);
     for(int y=0;y<big;y++)for(int x=0;x<big;x++) {
      if(px[y*data.Stride+x*4+3]<8)continue;
      if(x<minX)minX=x;if(x>maxX)maxX=x;if(y<minY)minY=y;if(y>maxY)maxY=y;
     }
     var result=new Bitmap(size,size,PixelFormat.Format32bppArgb);
     if(maxX<0)return result;
     int w=maxX-minX+1,h=maxY-minY+1;
     using(var g=Graphics.FromImage(result)) {
      g.Clear(Color.Transparent);
      g.DrawImage(work,new Rectangle((size-w)/2,(size-h)/2,w,h),new Rectangle(minX,minY,w,h),GraphicsUnit.Pixel);
     }
     return result;
    }
   }
  } catch {return null;}
 }
}

// Symbol des Update-Stands (11 pt)
class StatusGlyph:Control {
 string glyph;
 Color color;
 public StatusGlyph() {
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
 }
 public void Set(string g,Color c){glyph=g;color=c;Invalidate();}
 protected override void OnPaint(PaintEventArgs e) {
  e.Graphics.Clear(Parent!=null?Parent.BackColor:Ui.Surface);
  int gs=(int)Math.Round(11f*96f/72f*Ui.S);
  using(var img=Glyphs.Render(glyph,color,gs))
   if(img!=null)e.Graphics.DrawImage(img,(Width-gs)/2,(Height-gs)/2,gs,gs);
 }
}

// Schalter (Windows-11-Stil)
class ToggleSwitch:Control {
 bool on,hover;
 public event EventHandler CheckedChanged;
 public ToggleSwitch() {
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
  Cursor=Cursors.Hand;
  Size=new Size(Ui.Px(40),Ui.Px(28));
 }
 public bool Checked {
  get{return on;}
  set{if(on==value)return;on=value;Invalidate();if(CheckedChanged!=null)CheckedChanged(this,EventArgs.Empty);}
 }
 protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
 protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
 protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);hover=false;Cursor=Enabled?Cursors.Hand:Cursors.Default;Invalidate();}
 protected override void OnMouseClick(MouseEventArgs e){base.OnMouseClick(e);if(e.Button==MouseButtons.Left&&Enabled)Checked=!Checked;}
 protected override void OnPaint(PaintEventArgs e) {
  var g=e.Graphics;
  g.Clear(Parent!=null?Parent.BackColor:Ui.Surface);
  g.SmoothingMode=SmoothingMode.AntiAlias;
  int sw=Ui.Px(36),sh=Ui.Px(18);
  var r=new RectangleF(Width-sw-1.5f,(Height-sh)/2f,sw,sh);
  // gesperrt: blasser, ohne Hover
  Color back=Parent!=null?Parent.BackColor:Ui.Surface;
  Func<Color,Color> dim=c=>Enabled?c:Ui.Blend(back,c,0.4f);
  using(var p=Ui.Round(r,r.Height/2)) {
   if(on) using(var b=new SolidBrush(dim(hover?Ui.PrimaryHover:Ui.Primary)))g.FillPath(b,p);
   else {
    using(var b=new SolidBrush(hover?Ui.SurfaceHover:Ui.Surface))g.FillPath(b,p);
    using(var pen=new Pen(dim(Ui.Muted),Math.Max(1f,Ui.S)))g.DrawPath(pen,p);
   }
  }
  float kd=(on?12:10)*Ui.S*(hover?1.1f:1f);
  float kx=on?r.Right-3.5f*Ui.S-kd:r.X+4*Ui.S;
  using(var b=new SolidBrush(on?Ui.OnPrimary:dim(Ui.Muted)))g.FillEllipse(b,kx,r.Y+(r.Height-kd)/2,kd,kd);
 }
}

// Hinweisleiste oben im Hauptfenster: neue Version mit "Jetzt aktualisieren", "Release-Seite" und "Später"
class UpdateBar:Control {
 public readonly ModernButton Install,Page,Later;
 // Bei wenig Platz zweizeilig: oben fett "Neue Version x", darunter grau "Installiert ist y" (null = immer einzeilig)
 string newVersion;
 public string NewVersion {get {return newVersion;} set {newVersion=value;Invalidate();}}
 public UpdateBar() {
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
  BackColor=Ui.Bg;
  Font=Ui.UiSemibold;
  Install=new ModernButton(L.T("Jetzt aktualisieren"),ButtonKind.Primary,Glyphs.Download);
  Page=new ModernButton(L.T("Release-Seite"),ButtonKind.Secondary,Glyphs.Globe);
  Later=new ModernButton(L.T("Später"),ButtonKind.Secondary,Glyphs.Later);
  foreach(var b in new[]{Install,Page,Later}) {
   b.Margin=Padding.Empty;
   b.RowSize=true;
   Controls.Add(b);
  }
 }
 protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);Invalidate();}
 // Eigene Hintergrundfarbe = Füllfarbe der Leiste: Die Knöpfe malen ihre runden Ecken mit der
 // Hintergrundfarbe des Elternelements aus, sonst stünden dort helle Zwickel in Fensterfarbe
 Color OuterBack {get {return Parent!=null?Parent.BackColor:Ui.Bg;}}
 Color Fill {get {return Ui.Blend(OuterBack,Ui.Accent,0.14f);}}
 protected override void OnParentChanged(EventArgs e){base.OnParentChanged(e);BackColor=Fill;}
 protected override void OnParentBackColorChanged(EventArgs e){base.OnParentBackColorChanged(e);BackColor=Fill;}
 protected override void OnLayout(LayoutEventArgs e) {
  base.OnLayout(e);
  if(Install==null||Page==null||Later==null)return;
  int x=Width-Ui.Px(12);
  foreach(var b in new[]{Later,Page,Install}) {
   x-=b.Width;
   b.Location=new Point(x,(Height-b.Height)/2);
   x-=Ui.Px(10);
  }
 }
 protected override void OnPaint(PaintEventArgs e) {
  var g=e.Graphics;
  Color back=OuterBack;
  if(BackColor!=Fill){BackColor=Fill;foreach(Control c in Controls)c.Invalidate();}
  g.Clear(back);
  g.SmoothingMode=SmoothingMode.AntiAlias;
  using(var p=Ui.Round(new RectangleF(0.5f,0.5f,Width-1.5f,Height-1.5f),Ui.Px(8)))
  using(var b=new SolidBrush(Fill))
  using(var pen=new Pen(Ui.Blend(back,Ui.Accent,0.45f))) {g.FillPath(b,p);g.DrawPath(pen,p);}
  int x=Ui.Px(16),gs=(int)Math.Round(11f*96f/72f*Ui.S);
  using(var img=Glyphs.Render(Glyphs.Download,Ui.Accent,gs))
   if(img!=null)g.DrawImage(img,x,(Height-gs)/2,gs,gs);
  x+=Ui.Px(34);
  int right=(Install!=null?Install.Left:Width)-Ui.Px(12);
  const TextFormatFlags flags=TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
  int room=Math.Max(10,right-x);
  if(newVersion!=null&&TextRenderer.MeasureText(g,Text,Font,new Size(int.MaxValue,Height),flags|TextFormatFlags.NoPadding).Width>room) {
   // zweizeilig: Zeilen mit NoPadding messen und als Block senkrecht mittig setzen
   string top=L.F("Neue Version {0}",newVersion),bottom=L.F("Installiert ist {0}",AppInfo.DisplayVersion);
   Font small=Ui.UiFont;
   int h1=TextRenderer.MeasureText(g,top,Font,new Size(int.MaxValue,Height),flags|TextFormatFlags.NoPadding).Height;
   int h2=TextRenderer.MeasureText(g,bottom,small,new Size(int.MaxValue,Height),flags|TextFormatFlags.NoPadding).Height;
   int gap=Ui.Px(2),y=(Height-h1-gap-h2)/2;
   TextRenderer.DrawText(g,top,Font,new Rectangle(x,y,room,h1),Ui.TextColor,flags|TextFormatFlags.NoPadding);
   TextRenderer.DrawText(g,bottom,small,new Rectangle(x,y+h1+gap,room,h2),Ui.Muted,flags|TextFormatFlags.NoPadding);
  } else
   TextRenderer.DrawText(g,Text,Font,new Rectangle(x,0,room,Height),Ui.TextColor,flags|TextFormatFlags.VerticalCenter);
 }
}

// Kleiner JSON-Leser (Objekte, Listen, Texte, Zahlen, true/false/null) für die GitHub-Antwort
static class MiniJson {
 public static object Parse(string s) {
  int i=0;
  object v=Value(s,ref i,0);
  Skip(s,ref i);
  if(i!=s.Length)throw new InvalidDataException("JSON: unerwartete Zeichen am Ende.");
  return v;
 }
 static void Skip(string s,ref int i){while(i<s.Length&&Char.IsWhiteSpace(s[i]))i++;}
 const int MaxDepth=64; // tiefer verschachtelte Antworten gelten als unlesbar (kein Stapelüberlauf)
 static object Value(string s,ref int i,int depth) {
  if(depth>MaxDepth)throw new InvalidDataException("JSON: zu tief verschachtelt.");
  Skip(s,ref i);
  if(i>=s.Length)throw new InvalidDataException("JSON: unerwartetes Ende.");
  char c=s[i];
  if(c=='{') {
   var d=new Dictionary<string,object>();
   i++;Skip(s,ref i);
   if(i<s.Length&&s[i]=='}'){i++;return d;}
   while(true) {
    Skip(s,ref i);
    string key=Str(s,ref i);
    Skip(s,ref i);
    Expect(s,ref i,':');
    d[key]=Value(s,ref i,depth+1);
    Skip(s,ref i);
    if(i<s.Length&&s[i]==','){i++;continue;}
    Expect(s,ref i,'}');
    return d;
   }
  }
  if(c=='[') {
   var l=new List<object>();
   i++;Skip(s,ref i);
   if(i<s.Length&&s[i]==']'){i++;return l;}
   while(true) {
    l.Add(Value(s,ref i,depth+1));
    Skip(s,ref i);
    if(i<s.Length&&s[i]==','){i++;continue;}
    Expect(s,ref i,']');
    return l;
   }
  }
  if(c=='"')return Str(s,ref i);
  if(Word(s,ref i,"true"))return true;
  if(Word(s,ref i,"false"))return false;
  if(Word(s,ref i,"null"))return null;
  int start=i;
  while(i<s.Length&&"+-0123456789.eE".IndexOf(s[i])>=0)i++;
  if(i==start)throw new InvalidDataException("JSON: unerwartetes Zeichen '"+c+"'.");
  double num;
  Double.TryParse(s.Substring(start,i-start),NumberStyles.Float,CultureInfo.InvariantCulture,out num);
  return num;
 }
 static bool Word(string s,ref int i,string w) {
  if(String.CompareOrdinal(s,i,w,0,w.Length)!=0)return false;
  i+=w.Length;
  return true;
 }
 static void Expect(string s,ref int i,char c) {
  if(i>=s.Length||s[i]!=c)throw new InvalidDataException("JSON: '"+c+"' erwartet.");
  i++;
 }
 static string Str(string s,ref int i) {
  Expect(s,ref i,'"');
  var sb=new StringBuilder();
  while(true) {
   if(i>=s.Length)throw new InvalidDataException("JSON: Text ohne Ende.");
   char c=s[i++];
   if(c=='"')return sb.ToString();
   if(c!='\\'){sb.Append(c);continue;}
   if(i>=s.Length)throw new InvalidDataException("JSON: Text ohne Ende.");
   char e=s[i++];
   switch(e) {
    case 'n':sb.Append('\n');break;
    case 'r':sb.Append('\r');break;
    case 't':sb.Append('\t');break;
    case 'b':sb.Append('\b');break;
    case 'f':sb.Append('\f');break;
    case 'u':
     if(i+4>s.Length)throw new InvalidDataException("JSON: \\u unvollständig.");
     sb.Append((char)Int32.Parse(s.Substring(i,4),NumberStyles.HexNumber,CultureInfo.InvariantCulture));
     i+=4;
     break;
    default:sb.Append(e);break; // \" \\ \/
   }
  }
 }
}

}