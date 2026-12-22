// RDP Pilot – Fehlerprotokoll
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;

namespace RDPilot {

// Fehlerprotokoll Fehler.log in %LOCALAPPDATA%\RDP Pilot (wie Dock Pilot). Schreibt nur bei Fehlern, wirft selbst
// nie eine Ausnahme; ab 256 KB wird die Datei zu Fehler.alt.log umbenannt (nichts wird eingelesen). Technisches zu Updates steht hier,
// Meldungen an Anwender nennen keine Pfade.
static class Log {
 static readonly object Gate=new object();
 const long MaxBytes=256*1024;

 public static string Folder {
  get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),AppInfo.FullName);}
 }
 public static string FilePath {get {return Path.Combine(Folder,"Fehler.log");}}

 public static void Write(string area,string text) {
  if(Demo.Active)return;
  try {
   lock(Gate) {
    string line=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+AppInfo.Version+"  "+area+": "+
     (text??"").Replace("\r\n"," | ").Replace('\n',' ').Replace('\r',' ');
    // Ab 256 KB wird Fehler.log vorher zu Fehler.alt.log; geschrieben wird nur in die echte Datei, nie über eine
    // Verknüpfung oder einen Hardlink (der Ordner gehört dem Benutzer, RDP Pilot kann als Administrator laufen). Fehlt der
    // Ordner, legt SafeFile ihn an.
    SafeFile.Append(FilePath,line+Environment.NewLine,MaxBytes,"Fehler.alt.log");
   }
  } catch {}
 }

 public static void Write(string area,Exception ex) {
  if(ex==null)return;
  string detail=ex.Data.Contains("Detail")?ex.Data["Detail"] as string:null;
  Write(area,ex.Message+(String.IsNullOrEmpty(detail)?"":" – "+detail));
 }
}

}
