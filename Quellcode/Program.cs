// RDP Pilot – RDP-Sitzungen auf den richtigen Monitor lenken
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle(RDPilot.AppInfo.Product)]
[assembly: AssemblyProduct(RDPilot.AppInfo.Product)]
[assembly: AssemblyDescription("RDP-Sitzungen auf den richtigen Monitor lenken")]
[assembly: AssemblyCopyright("© 2026 Günther Schoder")]

namespace RDPilot {

public static partial class AppInfo {
 public const string Product="RDP Pilot";
 public const string FullName="RDP Pilot";
 public const string Author="Günther Schoder";
 public const string Website="www.westmc002.de";
 // Angezeigte Version: nur Haupt.Neben (z. B. 1.68); die volle Nummer mit Datum bleibt in der Dateiversion und
 // steht im Info-Fenster im Tooltip (Globale Richtlinien › Kurze Versionsnummer, Referenz Wake on LAN 1.114)
 public static string DisplayVersion {get {return ShortVersion(Version);}}
 // "1.68.2026.1206" -> "1.68"; kurze Nummern bleiben unverändert
 public static string ShortVersion(string version) {
  var parts=(version??"").Split('.');
  return parts.Length>2?parts[0]+"."+parts[1]:version??"";
 }
}

static class Program {
 // Aufruf:
 //   "RDP Pilot.exe"                             -> Oberfläche
 //   "RDP Pilot.exe"    Test.rdp                 -> Oberfläche mit vorausgewählter Datei
 //   "RDP Pilot.exe"    Test.rdp 2,1             -> Monitore setzen (erster = Hauptmonitor), ohne Oberfläche
 //   "RDP Pilot.exe"    Test.rdp 1,2 /connect    -> setzen und Verbindung starten
 //   zusätzlich /backup                                  -> vorher Sicherung .rdp.bak anlegen
 //   "RDP Pilot.exe"    --screenshots [Ordner]   -> Screenshots für GitHub aus Beispieldaten (Standard: Screenshots)
 [STAThread] static int Main(string[] args) {
  Native.EnableDpiAwareness();
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  // Neustart durch das Update-Skript: Ergebnis im Hauptfenster melden, sonst normal starten
  if(args.Length>0&&args[0].Equals("--nach-update",StringComparison.OrdinalIgnoreCase)) {
   MainForm.AfterUpdate=true;
   args=args.Skip(1).ToArray();
   // ab 1.56 folgt die Versuchskennung (32 Hex-Zeichen): nur das Ergebnis genau dieses Versuchs anzeigen
   if(args.Length>0&&UpdateCheck.Rx(args[0],"^[0-9a-f]{32}$").Success) {
    MainForm.UpdateAttempt=args[0];
    args=args.Skip(1).ToArray();
   }
  }
  // "--aktualisieren": Neustart mit normalen Rechten aus einer Instanz mit Administratorrechten, um das Update zu
  // installieren (ohne weitere Rückfrage, nie ein weiterer Neustart; ab 1.69 nur mit bestätigtem Updateauftrag)
  if(args.Length>0&&args[0].Equals("--aktualisieren",StringComparison.OrdinalIgnoreCase)) {
   MainForm.InstallNow=true;
   args=args.Skip(1).ToArray();
   // Prozess-ID der alten Instanz und Kennung des Updateauftrags (ab 1.69; ohne bestätigten Auftrag über den Kanal
   // der alten Instanz wird nicht installiert, UpdateCheck.AcceptRestart)
   int pid;
   if(args.Length>=2&&UpdateCheck.Rx(args[0],"^[0-9]{1,10}$").Success&&UpdateCheck.Rx(args[1],"^[0-9a-f]{32}$").Success&&
      Int32.TryParse(args[0],out pid)) {
    MainForm.OldPid=pid;
    MainForm.OldToken=args[1];
    args=args.Skip(2).ToArray();
   }
  }
  // Screenshots mit Beispieldaten (hell und dunkel) für GitHub, z. B. aus der Erstellen.bat
  if(args.Length>0&&args[0].Equals("--screenshots",StringComparison.OrdinalIgnoreCase)) {
   L.Set("de"); // Screenshots für GitHub bleiben deutsch
   Ui.Init();
   UpdateCheck.Disabled=true; // keine Update-Prüfung bei den Screenshots
   string outDir=args.Length>1?args[1]:Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Screenshots");
   return Demo.RunScreenshots(outDir)?0:1;
  }
  string file=args.Length>0?args[0]:null;
  string monitorArg=args.Length>1&&!args[1].StartsWith("/")&&!args[1].StartsWith("-")?args[1]:null;
  bool connect=args.Any(a=>a.Equals("/connect",StringComparison.OrdinalIgnoreCase)||a.Equals("-connect",StringComparison.OrdinalIgnoreCase));
  bool backup=args.Any(a=>a.Equals("/backup",StringComparison.OrdinalIgnoreCase)||a.Equals("-backup",StringComparison.OrdinalIgnoreCase));
  // Sprache der Oberfläche (Einstellung "Sprache": Automatisch, Deutsch oder English); Vorschaubilder deutsch
  if(file=="--preview")L.Set("de");
  else {UpdateSettings.Load();L.Set(UpdateSettings.Language);}
  if(file!=null&&monitorArg!=null)return CommandLine(file,monitorArg,connect,backup);
  Ui.Init();
  if(file=="--preview")return Preview();
  try {
   // Nach dem Wechsel der Sprache im Info-Fenster öffnet sich das Hauptfenster neu in der neuen Sprache
   while(true) {
    var form=new MainForm(file);
    Application.Run(form);
    if(!form.ReopenForLanguage)break;
    file=form.ReopenFile;
    MainForm.PrepareReopen(form);
   }
  }
  catch(Exception e){MessageBox.Show(L.Message(e),AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
  return 0;
 }

 // --preview: Vorschaubilder der Oberfläche (hell und dunkel) nach "Design\Vorschau"
 static int Preview() {
  UpdateCheck.Disabled=true; // keine Update-Prüfung bei den Vorschaubildern
  string dir=Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Design"),"Vorschau");
  return Capture(dir,"Vorschau-hell.png","Vorschau-dunkel.png");
 }

 static int Capture(string dir,string lightName,string darkName) {
  try {
   Directory.CreateDirectory(dir);
   foreach(bool dark in new[]{false,true}) {
    Ui.ApplyPalette(dark);
    using(var form=new MainForm(null)) {
     form.StartPosition=FormStartPosition.Manual;
     form.Location=new System.Drawing.Point(-30000,-30000);
     form.ShowInTaskbar=false;
     form.Show();
     Application.DoEvents();
     // Ganzes Fenster zeichnen und dann nur den Fensterinhalt ausschneiden:
     // DrawToBitmap zeichnet sonst die alte Titelleiste mit und schneidet unten ab
     using(var full=new System.Drawing.Bitmap(form.Width,form.Height)) {
      form.DrawToBitmap(full,new System.Drawing.Rectangle(0,0,form.Width,form.Height));
      var origin=form.PointToScreen(System.Drawing.Point.Empty);
      var client=new System.Drawing.Rectangle(origin.X-form.Left,origin.Y-form.Top,form.ClientSize.Width,form.ClientSize.Height);
      using(var bitmap=full.Clone(client,full.PixelFormat))
       bitmap.Save(Path.Combine(dir,dark?darkName:lightName),System.Drawing.Imaging.ImageFormat.Png);
     }
     form.Close();
    }
   }
   return 0;
  } catch {return 1;}
 }

 static int CommandLine(string file,string monitorArg,bool connect,bool backup) {
  try {
   if(!File.Exists(file))throw L.Error("RDP-Datei nicht gefunden: {0}",file);
   var monitors=Monitors.Load();
   var selection=new System.Collections.Generic.List<MonitorInfo>();
   foreach(string part in monitorArg.Split(new[]{',',';','+'},StringSplitOptions.RemoveEmptyEntries)) {
    int nr;
    if(!Int32.TryParse(part.Trim(),out nr)||nr<1||nr>monitors.Count)
     throw L.Error("Monitor {0} existiert nicht (vorhanden: 1-{1}).",part.Trim(),monitors.Count);
    var m=monitors[nr-1];
    if(!selection.Contains(m))selection.Add(m);
   }
   string problem;
   var rdp=RdpLaunch.Read(Path.GetFullPath(file),out problem);
   if(problem!=null)throw new Exception(problem);
   // Einstellungen (außer Monitorauswahl) vor dem Speichern merken: Ändert ein anderes Programm etwas bis zum
   // Start, wird nicht verbunden
   string settings=rdp.SettingsSignature;
   // Der zuerst genannte Monitor wird Hauptmonitor der Sitzung
   rdp.ApplyMonitors(selection,true,selection[0]);
   rdp.Save(backup);
   if(connect) {
    // derselbe Prüf- und Startweg wie in der Oberfläche; ohne Rückfrage: bei Mehrdeutigkeit oder geändertem
    // Ziel abbrechen (Rückgabewert 1)
    var fresh=RdpLaunch.Read(rdp.Path,out problem);
    if(problem!=null)throw new Exception(problem);
    if(fresh.SettingsSignature!=settings)throw L.Error("„{0}“ wurde während des Speicherns von einem anderen Programm geändert. Nicht verbunden.",Path.GetFileNameWithoutExtension(rdp.Path));
    RdpLaunch.Start(fresh,null);
   }
   return 0;
  } catch(Exception e) {
   Ui.Init(); // Meldung im Programmdesign
   MessageBox.Show(L.Message(e),AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Error);
   return 1;
  }
 }
}

}