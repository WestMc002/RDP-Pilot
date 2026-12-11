// RDP Pilot – RDP-Sitzungen auf den richtigen Monitor lenken
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RDPilot {

// Fußzeile: links grau "© <Jahr> · <Programm>", rechts klein und grau "www.westmc002.de" (anklickbar).
// Abweichung von den Globalen Richtlinien: kein GS-Logo und kein Name (das GS-Logo steht im Info-Fenster)
public class FooterPanel:Panel {
 const string Url="https://www.westmc002.de";
 Rectangle link;
 bool hover;
 public FooterPanel() {
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
  BackColor=Ui.Bg;
 }
 protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);Invalidate();}
 protected override void OnPaint(PaintEventArgs e) {
  var g=e.Graphics;
  g.Clear(BackColor);
  var flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
  var size=TextRenderer.MeasureText(g,AppInfo.Website,Ui.SmallFont,Size.Empty,flags);
  // Links und rechts gleich weit von der Kante: "©" bringt links etwa 1 × Skalierung Rand mit,
  // deshalb rechts um 1 × Skalierung einrücken
  link=new Rectangle(Width-Ui.Px(1)-size.Width,(Height-size.Height)/2,size.Width,size.Height);
  TextRenderer.DrawText(g,AppInfo.Website,Ui.SmallFont,link.Location,hover?Ui.Accent:Ui.Muted,flags);
  TextRenderer.DrawText(g,Text,Ui.SmallFont,new Rectangle(0,0,Math.Max(0,link.X-Ui.Px(18)),Height),Ui.Muted,
   flags|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
 }
 protected override void OnMouseMove(MouseEventArgs e) {
  bool h=link.Contains(e.Location);
  if(h!=hover){hover=h;Cursor=h?Cursors.Hand:Cursors.Default;Invalidate();}
  base.OnMouseMove(e);
 }
 protected override void OnMouseLeave(EventArgs e) {
  if(hover){hover=false;Cursor=Cursors.Default;Invalidate();}
  base.OnMouseLeave(e);
 }
 protected override void OnMouseClick(MouseEventArgs e) {
  if(e.Button==MouseButtons.Left&&link.Contains(e.Location)) {
   try {Process.Start(new ProcessStartInfo(Url){UseShellExecute=true});} catch {}
  }
  base.OnMouseClick(e);
 }
}

public class MainForm:Form {
 readonly List<MonitorInfo> monitors;
 readonly List<string> paths=new List<string>();
 readonly string folder;
 RdpFile current;

 HeaderPanel header;
 FooterPanel footer;
 TableLayoutPanel layout;
 ToolTip tips;
 // Update-Prüfung über GitHub (Globale Richtlinien, Abschnitt "Updates")
 UpdateBar updateBar;
 UpdateInfo update;        // neuere Version (null = keine)
 bool updateRunning,installing;
 // "Automatisch aktualisieren": ist das Programm beschäftigt, alle 5 Minuten erneut versuchen
 readonly System.Windows.Forms.Timer autoUpdateRetry=new System.Windows.Forms.Timer{Interval=5*60*1000};
 UpdateStatus updateFailure; // Ergebnis der letzten Prüfung von Hand bei Fehler bzw. "Nur Vorabversionen" (Info-Fenster)
 string installFailure;      // automatisches Aktualisieren gescheitert: Originaltext für "Details" (null = nein)
 // Neustart durch das Update-Skript (--nach-update): Ergebnis melden
 public static bool AfterUpdate;
 // "--aktualisieren": RDP Pilot lief mit Administratorrechten und hat sich für das Update mit normalen Rechten neu
 // gestartet – gleich prüfen und ohne weitere Rückfrage installieren (Fehler werden gemeldet, nie ein weiterer Neustart)
 public static bool InstallNow;
 // alte Instanz (Prozess-ID), die sich für "--aktualisieren" beendet hat; ihre Startzeit liest AcceptRestart
 public static int OldPid;
 public static string OldToken; // Kennung des Updateauftrags (ab 1.69)
 // Release aus dem Updateauftrag (ab 1.70): ohne Rückfrage wird nur genau diese Version mit dieser Prüfsumme installiert
 public static string ApprovedVersion,ApprovedSha256;
 public static string UpdateAttempt; // Versuchskennung aus --nach-update (ab 1.56), sonst null
 // Wechsel der Sprache im Info-Fenster: Das Hauptfenster schließt sich und Program öffnet es neu in der neuen Sprache
 // (mit derselben Verbindung, an derselben Stelle, mit der schon gefundenen neuen Version und wieder offenem Info-Fenster)
 public bool ReopenForLanguage;
 public string ReopenFile;
 static bool reopened;
 static Rectangle reopenBounds;
 static FormWindowState reopenState;
 static UpdateInfo reopenUpdate;
 // Fenstergröße: 1 s nach dem Ziehen speichern; barGrow = um die Hinweisleiste gewachsene Höhe (wird beim Ausblenden
 // wieder abgezogen und nie mitgespeichert)
 readonly System.Windows.Forms.Timer sizeSave=new System.Windows.Forms.Timer{Interval=1000};
 FormWindowState lastState=FormWindowState.Normal;
 int barGrow;
 Size defaultSize;
 // Layout-Version der gespeicherten Fenstergröße (Globale Richtlinien › Fenstergröße und -position)
 const int WindowLayoutVersion=1;
 static int ScalePercent{get{return (int)Math.Round(Ui.S*100);}}
 ModernSelect select=new ModernSelect();
 MonitorMap map=new MonitorMap();
 ModernCheck resolution=new ModernCheck(Texte.Get(TextId.ResolutionCheck));
 ModernCheck backupCheck=new ModernCheck(Texte.Get(TextId.BackupCheck));
 InfoBar info=new InfoBar();
 Label connectionInfo=new Label(),selectionInfo=new Label();
 ModernButton connect,save,start,restore,openFolder,settingsButton,browse,identify;
 FaintLink ids;
 // Ordner und Bildschirme werden überwacht; Änderungen kurz sammeln, dann neu einlesen
 FileSystemWatcher watcher;
 readonly System.Windows.Forms.Timer folderTimer=new System.Windows.Forms.Timer{Interval=600};
 readonly System.Windows.Forms.Timer displayTimer=new System.Windows.Forms.Timer{Interval=1200};
 readonly bool live; // false bei den Demo-Screenshots: nichts überwachen
 // Programmordner darf von selbst aufgelistet und überwacht werden (lokal, ohne Umleitung); sonst nur mit F5
 readonly bool folderAuto;

 public MainForm(string startFile):this(startFile,null){}

 // folderOverride: anderer Ordner für die Verbindungen (nur für die Demo-Screenshots)
 public MainForm(string startFile,string folderOverride) {
  folder=folderOverride??AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
  live=folderOverride==null&&!Demo.Active&&Monitors.Override==null;
  bool folderMissing;
  folderAuto=!live||RdpFile.SafeToTouch(folder,out folderMissing);
  monitors=Monitors.Load();

  Text=AppInfo.Product+" "+AppInfo.DisplayVersion;
  try {Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);} catch {}
  AutoScaleMode=AutoScaleMode.None;Font=Ui.UiFont;BackColor=Ui.Bg;ForeColor=Ui.TextColor;
  StartPosition=FormStartPosition.CenterScreen;AllowDrop=true;KeyPreview=true;

  connect=new ModernButton(Texte.Get(TextId.SaveConnect),ButtonKind.Primary,"");
  save=new ModernButton(Texte.Get(TextId.Save),ButtonKind.Secondary,"");
  start=new ModernButton(Texte.Get(TextId.ConnectOnly),ButtonKind.Secondary,"");
  restore=new ModernButton(Texte.Get(TextId.RestoreOriginal),ButtonKind.Secondary,"");
  openFolder=new ModernButton(Texte.Get(TextId.OpenFolder),ButtonKind.Secondary,"");
  browse=new ModernButton(Texte.Get(TextId.OtherFile),ButtonKind.Ghost,"");
  identify=new ModernButton(Texte.Get(TextId.Identify),ButtonKind.Ghost,"\uE7F4");
  foreach(var b in new[]{browse,identify}){b.Height=Ui.Px(32);b.Margin=new Padding(0);}
  openFolder.Margin=new Padding(0);
  settingsButton=new ModernButton(Texte.Get(TextId.Settings),ButtonKind.Secondary,""){Margin=new Padding(0)};

  // Kopfbereich
  header=new HeaderPanel{Dock=DockStyle.Fill,Margin=new Padding(0,0,0,Ui.Px(12)),Title=AppInfo.Product,Subtitle=Texte.Get(TextId.AppDescription),Badge=Texte.Get(TextId.VersionX,AppInfo.DisplayVersion)};
  header.Logo=LoadBitmap("AppIcon.png");
  header.Controls.Add(openFolder);header.Controls.Add(settingsButton);
  // rechts "Ordner öffnen", links daneben "Einstellungen" (ab 1.68)
  header.Resize+=(s,e)=>{
   openFolder.Location=new Point(header.Width-openFolder.Width,(header.Height-openFolder.Height)/2);
   settingsButton.Location=new Point(openFolder.Left-Ui.Px(8)-settingsButton.Width,openFolder.Top);
  };

  // Karte Verbindung
  var connectionCard=new Card{Dock=DockStyle.Fill,Margin=new Padding(0,0,0,Ui.Px(14)),Padding=new Padding(Ui.Px(8))};
  var connectionHead=MakeHead(Texte.Get(TextId.HeadConnection),connectionInfo,new Control[]{browse});
  var selectHost=new Panel{Dock=DockStyle.Fill,BackColor=Ui.Surface,Padding=new Padding(Ui.Px(8),Ui.Px(2),Ui.Px(8),Ui.Px(8))};
  select.Dock=DockStyle.Top;select.Placeholder=Texte.Get(TextId.SelectPlaceholder);
  selectHost.Controls.Add(select);
  connectionCard.Controls.Add(selectHost);connectionCard.Controls.Add(connectionHead);selectHost.BringToFront();

  // Karte Monitore
  var monitorCard=new Card{Dock=DockStyle.Fill,Margin=new Padding(0,0,0,Ui.Px(14)),Padding=new Padding(Ui.Px(8))};
  // Unauffälliger Link für den Support: Monitor-IDs der Remotedesktopverbindung
  ids=new FaintLink(Texte.Get(TextId.ShowIds));
  var monitorHead=MakeHead(Texte.Get(TextId.HeadMonitors),selectionInfo,new Control[]{identify,ids});
  var monitorFoot=new Panel{Dock=DockStyle.Bottom,Height=Ui.Px(44),BackColor=Ui.Surface,Padding=new Padding(Ui.Px(10),0,0,Ui.Px(4))};
  resolution.Location=new Point(Ui.Px(10),(Ui.Px(40)-resolution.Height)/2);
  resolution.Checked=true;
  monitorFoot.Controls.Add(resolution);
  // Sicherung ist standardmäßig aus
  backupCheck.Checked=false;
  monitorFoot.Controls.Add(backupCheck);
  monitorFoot.Resize+=(s,e)=>backupCheck.Location=new Point(Math.Max(resolution.Right+Ui.Px(24),monitorFoot.Width-backupCheck.Width-Ui.Px(12)),(Ui.Px(40)-backupCheck.Height)/2);
  var help=new HelpSteps{Dock=DockStyle.Bottom,Height=Ui.Px(96),BackColor=Ui.Surface};
  map.Dock=DockStyle.Fill;map.Monitors=monitors;
  monitorCard.Controls.Add(map);monitorCard.Controls.Add(help);monitorCard.Controls.Add(monitorFoot);monitorCard.Controls.Add(monitorHead);map.BringToFront();

  // Aktionen
  var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,Margin=new Padding(0,0,0,Ui.Px(14)),Padding=new Padding(0),BackColor=Ui.Bg,WrapContents=false};
  actions.Controls.AddRange(new Control[]{connect,save,start,restore});
  // "Original wiederherstellen" rechtsbündig, getrennt von den Hauptaktionen links
  EventHandler alignRestore=(s,e)=>{
   int used=0;
   foreach(var b in new[]{connect,save,start})used+=b.Width+b.Margin.Horizontal;
   restore.Margin=new Padding(Math.Max(Ui.Px(8),actions.ClientSize.Width-used-restore.Width),0,0,0);
  };
  actions.Resize+=alignRestore;restore.SizeChanged+=alignRestore;

  info.Dock=DockStyle.Fill;info.Margin=new Padding(0,0,0,Ui.Px(10)); // Fußzeile: Abstand Hinweis → Text = Text → Fensterrand (unten 11, weil die Schrift in ihrer Zeile ca. 1 tiefer sitzt)

  footer=new FooterPanel{Dock=DockStyle.Fill,Margin=new Padding(0)};
  footer.Text="© "+DateTime.Now.Year+" · "+AppInfo.FullName;
  header.BadgeClick+=(s,e)=>ShowAbout();
  settingsButton.Click+=(s,e)=>ShowSettings();

  // Hinweisleiste bei neuer Version (nur sichtbar, wenn es eine gibt)
  updateBar=new UpdateBar{Dock=DockStyle.Fill,Margin=new Padding(0,0,0,Ui.Px(12)),Visible=false};
  updateBar.Install.Click+=async (s,e)=>await InstallUpdate();
  updateBar.Page.Click+=(s,e)=>OpenReleasePage();
  updateBar.Later.Click+=(s,e)=>ShowUpdateBar(false);
  AboutDialog.Updates=MakeUpdateHooks();

  layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(Ui.Px(24),Ui.Px(18),Ui.Px(24),Ui.Px(11)),ColumnCount=1,RowCount=7,BackColor=Ui.Bg};
  layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Ui.Px(76)));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,0)); // Update-Hinweis
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Ui.Px(44)+Ui.Px(54)+Ui.Px(16)+Ui.Px(14)));
  layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Ui.Px(52)));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Ui.Px(66)));
  layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Ui.Px(38)));
  layout.Controls.Add(header,0,0);layout.Controls.Add(updateBar,0,1);layout.Controls.Add(connectionCard,0,2);layout.Controls.Add(monitorCard,0,3);
  layout.Controls.Add(actions,0,4);layout.Controls.Add(info,0,5);layout.Controls.Add(footer,0,6);
  Controls.Add(layout);

  // Bildschirm: der beim letzten Schließen benutzte, sonst der mit dem Mauszeiger (Globale Richtlinien ›
  // Fenstergröße und -position); bei den Demo-Screenshots immer der Hauptbildschirm ohne gespeicherte Werte
  if(live)UpdateSettings.Load();
  bool keep=live&&UpdateSettings.WindowLayout>=WindowLayoutVersion&&UpdateSettings.WindowWidth>0&&UpdateSettings.WindowHeight>0;
  Screen screen=live?Screen.FromPoint(Cursor.Position):Screen.PrimaryScreen;
  if(live&&!String.IsNullOrEmpty(UpdateSettings.WindowScreen))
   foreach(var sc in Screen.AllScreens)
    if(String.Equals(sc.DeviceName,UpdateSettings.WindowScreen,StringComparison.OrdinalIgnoreCase)){screen=sc;break;}
  Rectangle work=screen.WorkingArea;
  // Fensterhöhe an die Monitoranordnung anpassen, damit die Karte ohne Leerraum gefüllt ist
  int width=Math.Min(Ui.Px(900),work.Width-Ui.Px(40));
  int mapHeight=Ui.Px(220);
  if(monitors.Count>0) {
   Rectangle u=monitors[0].Bounds;
   foreach(var m in monitors)u=Rectangle.Union(u,m.Bounds);
   int mapWidth=width-Ui.Px(48)-Ui.Px(16)-Ui.Px(32);
   mapHeight=(int)(mapWidth*(double)u.Height/u.Width)+Ui.Px(32);
   mapHeight=Math.Max(Ui.Px(200),Math.Min(Ui.Px(420),mapHeight));
  }
  int fixedHeight=Ui.Px(18)+Ui.Px(76)+Ui.Px(128)+Ui.Px(44)+Ui.Px(96)+Ui.Px(44)+Ui.Px(16)+Ui.Px(14)+Ui.Px(52)+Ui.Px(66)+Ui.Px(38)+Ui.Px(11);
  ClientSize=new Size(width,Math.Min(fixedHeight+mapHeight,work.Height-Ui.Px(40)));
  int chrome=Height-ClientSize.Height;
  MinimumSize=new Size(Math.Min(Ui.Px(820),work.Width),Math.Min(fixedHeight+Ui.Px(160)+chrome,work.Height));
  defaultSize=Size;
  // gespeicherte Größe (skalierungsunabhängig umgerechnet, auf Arbeitsbereich und Mindestgröße begrenzt), immer mittig;
  // mit "Fensterposition merken" an der gespeicherten Stelle, sofern der Bildschirm noch da ist
  StartPosition=FormStartPosition.Manual;
  if(keep) {
   double f=UpdateSettings.WindowScale>0?(double)ScalePercent/UpdateSettings.WindowScale:1;
   int w=(int)Math.Round(UpdateSettings.WindowWidth*f),h=(int)Math.Round(UpdateSettings.WindowHeight*f);
   Size=new Size(Math.Max(MinimumSize.Width,Math.Min(w,work.Width)),Math.Max(MinimumSize.Height,Math.Min(h,work.Height)));
  }
  Location=new Point(work.X+(work.Width-Width)/2,work.Y+(work.Height-Height)/2);
  if(keep&&UpdateSettings.WindowRememberPosition&&String.Equals(screen.DeviceName,UpdateSettings.WindowScreen,StringComparison.OrdinalIgnoreCase)) {
   double f=UpdateSettings.WindowScale>0?(double)ScalePercent/UpdateSettings.WindowScale:1;
   int x=work.X+(int)Math.Round(UpdateSettings.WindowX*f),yy=work.Y+(int)Math.Round(UpdateSettings.WindowY*f);
   x=Math.Max(work.Left,Math.Min(x,work.Right-Width));
   yy=Math.Max(work.Top,Math.Min(yy,work.Bottom-Height));
   Location=new Point(x,yy);
  }
  if(keep&&UpdateSettings.WindowMaximized)WindowState=FormWindowState.Maximized;
  lastState=WindowState;
  if(live) {
   // auch beim Ziehen speichern (kurz danach), damit nach einem Absturz nicht die alte Größe zurückkommt
   sizeSave.Tick+=(s,e)=>{sizeSave.Stop();SaveWindowSize();};
   ResizeEnd+=(s,e)=>{sizeSave.Stop();sizeSave.Start();};
   SizeChanged+=(s,e)=>{
    if(!IsHandleCreated||WindowState==lastState)return;
    lastState=WindowState; // Maximieren/Wiederherstellen
    sizeSave.Stop();sizeSave.Start();
   };
  }
  // nach dem Wechsel der Sprache an derselben Stelle wie vorher
  if(reopened&&!reopenBounds.IsEmpty) {
   StartPosition=FormStartPosition.Manual;
   Bounds=reopenBounds;
   if(reopenState==FormWindowState.Maximized)WindowState=FormWindowState.Maximized;
  }

  // Ereignisse
  select.SelectedIndexChanged+=(s,e)=>LoadCurrent();
  map.SelectionChanged+=(s,e)=>UpdateState(true);
  identify.Click+=(s,e)=>IdentifyMonitors();
  folderTimer.Tick+=(s,e)=>{folderTimer.Stop();FolderChanged();};
  displayTimer.Tick+=(s,e)=>{displayTimer.Stop();ReloadMonitors(true);};
  browse.Click+=(s,e)=>Browse();
  openFolder.Click+=(s,e)=>Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),Quote(folder)); // fester Pfad
  save.Click+=(s,e)=>SaveCurrent(false);
  connect.Click+=(s,e)=>SaveCurrent(true);
  start.Click+=(s,e)=>StartOnly();
  restore.Click+=(s,e)=>RestoreBackup();
  ids.Click+=(s,e)=>ShowIds();
  DragEnter+=(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
  DragDrop+=(s,e)=>{
   var files=e.Data.GetData(DataFormats.FileDrop) as string[];
   if(files==null)return;
   foreach(string f in files)if(f.EndsWith(".rdp",StringComparison.OrdinalIgnoreCase))AddPath(f,true);
  };

  // Hilfetexte bei Mouseover
  tips=new ModernToolTip{AutoPopDelay=15000,InitialDelay=400,ReshowDelay=150,ShowAlways=true};
  tips.SetToolTip(ids,Texte.Get(TextId.TipIds));
  tips.SetToolTip(openFolder,Texte.Get(TextId.TipOpenFolder));
  tips.SetToolTip(settingsButton,Texte.Get(TextId.TipSettings));
  tips.SetToolTip(identify,Texte.Get(TextId.TipIdentify));
  tips.SetToolTip(browse,Texte.Get(TextId.TipBrowse));
  tips.SetToolTip(select,Texte.Get(TextId.TipSelect));
  tips.SetToolTip(resolution,Texte.Get(TextId.TipResolution));
  tips.SetToolTip(backupCheck,Texte.Get(TextId.TipBackup));
  tips.SetToolTip(connect,Texte.Get(TextId.TipConnect));
  tips.SetToolTip(save,Texte.Get(TextId.TipSave));
  tips.SetToolTip(start,Texte.Get(TextId.TipStart));
  tips.SetToolTip(restore,Texte.Get(TextId.TipRestore));
  tips.SetToolTip(footer,Texte.Get(TextId.TipFooter,folder));
  tips.SetToolTip(header,Texte.Get(TextId.TipHeader,AppInfo.FullName));
  tips.SetToolTip(selectionInfo,Texte.Get(TextId.TipSelection));

  ApplyTheme();
  // zuletzt gewählte Verbindung vor dem ersten Einlesen merken (das Einlesen wählt sonst die erste aus)
  string last=null;
  if(live){UpdateSettings.Load();last=UpdateSettings.LastFile;}
  ReloadList(null);
  if(live) {
   // gemerkte Verbindungen aus anderen Ordnern wieder in die Liste, zuletzt gewählte Verbindung wieder auswählen
   // Netzwerkpfade und Pfade mit Umleitung (Verknüpfung, Abzweigung, Cloud-Platzhalter) werden dabei nicht angefasst
   // (kein Zugriff auf einen Server beim Start), sondern erst gelesen, wenn man sie auswählt; eine solche zuletzt
   // gewählte Verbindung wird deshalb nicht automatisch ausgewählt.
   foreach(string f in UpdateSettings.Files.ToList()) {
    bool missing;
    if(!RdpFile.SafeToTouch(f,out missing))AddPath(f,false,true);
    else if(!missing)AddPath(f,false);
   }
   bool lastMissing;
   if(String.IsNullOrEmpty(startFile)&&last!=null&&RdpFile.SafeToTouch(last,out lastMissing)&&!lastMissing)AddPath(last,true);
  }
  if(!String.IsNullOrEmpty(startFile)&&File.Exists(startFile))AddPath(startFile,true);
  if(!folderAuto)Status(Texte.Get(TextId.StatusFolderNetwork),InfoKind.Info);
  else if(paths.Count==0)Status(Texte.Get(TextId.StatusNoRdp),InfoKind.Warning);
 }

 Panel MakeHead(string title,Label detail,Control[] buttons) {
  var head=new Panel{Dock=DockStyle.Top,Height=Ui.Px(44),BackColor=Ui.Surface};
  var titleLabel=new Label{Text=title,AutoSize=true,Font=Ui.UiSemibold,ForeColor=Ui.TextColor,BackColor=Ui.Surface};
  detail.AutoSize=true;detail.Font=Ui.SmallFont;detail.ForeColor=Ui.Muted;detail.Tag="muted";detail.BackColor=Ui.Surface;detail.UseMnemonic=false;
  head.Controls.Add(titleLabel);head.Controls.Add(detail);
  foreach(var b in buttons)head.Controls.Add(b);
  EventHandler layoutHead=(s,e)=>{
   titleLabel.Location=new Point(Ui.Px(10),(head.Height-titleLabel.Height)/2);
   detail.Location=new Point(titleLabel.Right+Ui.Px(10),(head.Height-detail.Height)/2+1);
   int x=head.Width-Ui.Px(2);
   foreach(var b in buttons){x-=b.Width;b.Location=new Point(x,(head.Height-b.Height)/2);x-=Ui.Px(4);}
  };
  head.Resize+=layoutHead;detail.SizeChanged+=layoutHead;
  return head;
 }

 static Bitmap LoadBitmap(string name) {
  try {
   using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) {
    if(stream!=null)return new Bitmap(stream);
   }
   string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name);
   if(File.Exists(file))using(var temp=new Bitmap(file))return new Bitmap(temp);
  } catch {}
  return null;
 }

 static string Quote(string s){return "\""+s+"\"";}

 // Support: Monitor-IDs der Remotedesktopverbindung, wie das Programm sie ermittelt,
 // auf Wunsch zum Vergleich die Anzeige von mstsc /l
 void ShowIds() {
  var lines=new List<string>();
  foreach(var m in Monitors.Load().OrderBy(x=>x.Id)) {
   var b=m.Bounds;
   lines.Add(Texte.Get(TextId.IdsLine,m.Id,m.Nr,m.Primary?Texte.Get(TextId.PrimaryMark):"",b.Width,b.Height,b.Left,b.Top,b.Right-1,b.Bottom-1));
  }
  var answer=MessageBox.Show(this,Texte.Get(TextId.IdsMessage,String.Join("\n",lines)),
   AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2);
  if(answer==DialogResult.Yes)Run(RdpLaunch.Mstsc,"/l");
 }

 // --- Bildschirme: identifizieren und Änderungen erkennen -----------------------------
 // Blendet auf jedem Bildschirm kurz seine Nummer ein
 void IdentifyMonitors() {
  if(!live)return;
  ReloadMonitors(true);
  IdentifyOverlay.ShowAll(monitors,map.Selection);
 }

 static bool SameMonitors(IList<MonitorInfo> a,IList<MonitorInfo> b) {
  if(a.Count!=b.Count)return false;
  for(int i=0;i<a.Count;i++)
   if(a[i].Bounds!=b[i].Bounds||a[i].Id!=b[i].Id||a[i].Primary!=b[i].Primary)return false;
  return true;
 }

 // Liest die Bildschirme neu ein, wenn sie sich geändert haben (z. B. Notebook an- oder abgedockt).
 // Die Auswahl wird dann wieder aus der Verbindung gelesen. Rückgabe: true, wenn sich etwas geändert hat.
 bool ReloadMonitors(bool report) {
  if(!live||IsDisposed)return false;
  var fresh=Monitors.Load();
  if(fresh.Count==0||SameMonitors(fresh,monitors))return false;
  IdentifyOverlay.CloseAll();
  monitors.Clear();
  monitors.AddRange(fresh);
  map.Monitors=monitors;
  LoadCurrent();
  // eine Warnung zu fehlenden Bildschirmen (aus LoadCurrent) bleibt stehen
  if(report&&info.Kind!=InfoKind.Warning)
   Status(Texte.Get(TextId.DisplaysChanged,monitors.Count),InfoKind.Info);
  return true;
 }

 void OnDisplayChanged(object sender,EventArgs e) {
  if(IsDisposed||!IsHandleCreated)return;
  // Windows meldet eine Änderung oft mehrfach hintereinander: kurz warten, dann einmal einlesen
  try {BeginInvoke(new Action(()=>{displayTimer.Stop();displayTimer.Start();}));} catch {}
 }

 // --- Ordner überwachen -----------------------------------------------------------------
 // Bildschirme immer überwachen; den Programmordner nur, wenn er lokal und ohne Umleitung ist (sonst F5)
 void StartWatching() {
  Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=OnDisplayChanged;
  if(!folderAuto)return;
  try {
   watcher=new FileSystemWatcher(folder,"*.rdp"){NotifyFilter=NotifyFilters.FileName,IncludeSubdirectories=false,SynchronizingObject=this};
   FileSystemEventHandler changed=(s,e)=>{folderTimer.Stop();folderTimer.Start();};
   watcher.Created+=changed;
   watcher.Deleted+=changed;
   watcher.Renamed+=(s,e)=>{folderTimer.Stop();folderTimer.Start();};
   watcher.EnableRaisingEvents=true;
  } catch {watcher=null;} // z. B. Laufwerk ohne Benachrichtigungen: F5 liest von Hand neu ein
 }

 bool InFolder(string path){return String.Equals(Path.GetDirectoryName(path),folder,StringComparison.OrdinalIgnoreCase);}

 // Im Ordner sind .rdp-Dateien dazugekommen oder verschwunden: Liste neu aufbauen.
 // Die gewählte Verbindung und eine noch nicht gespeicherte Monitorauswahl bleiben erhalten.
 void FolderChanged() {
  if(IsDisposed)return;
  List<string> files;
  try {files=Directory.GetFiles(folder,"*.rdp").Select(f=>Path.GetFullPath(f)).ToList();} catch {return;}
  var known=paths.Where(p=>InFolder(p)).ToList();
  if(files.Count==known.Count&&files.All(f=>known.Contains(f,StringComparer.OrdinalIgnoreCase)))return;
  string cur=CurrentPath();
  bool stays=cur!=null&&File.Exists(cur);
  var keepSelection=map.Selection;
  var keepMain=map.MainMonitor;
  ReloadList(cur);
  if(stays)map.SetSelection(keepSelection,keepMain);
  Status(Texte.Get(TextId.FolderChanged,Connections(paths.Count)),InfoKind.Info);
 }

 // F5: Ordner und Bildschirme von Hand neu einlesen
 protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
  if(keyData==Keys.F5) {
   ReloadMonitors(false);
   ReloadList(CurrentPath(),true);
   if(info.Kind!=InfoKind.Warning&&info.Kind!=InfoKind.Error)
    Status(Texte.Get(TextId.Reloaded,Connections(paths.Count),monitors.Count==1?Texte.Get(TextId.ScreenOne):Texte.Get(TextId.ScreenMany,monitors.Count)),InfoKind.Info);
   return true;
  }
  return base.ProcessCmdKey(ref msg,keyData);
 }
 static string Connections(int count){return count==1?Texte.Get(TextId.ConnOne):Texte.Get(TextId.ConnMany,count);}

 protected override void Dispose(bool disposing) {
  if(disposing) {
   try {Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=OnDisplayChanged;} catch {}
   if(watcher!=null){try {watcher.EnableRaisingEvents=false;watcher.Dispose();} catch {} watcher=null;}
   folderTimer.Dispose();
   autoUpdateRetry.Dispose();
   sizeSave.Dispose();
   displayTimer.Dispose();
   IdentifyOverlay.CloseAll();
  }
  base.Dispose(disposing);
 }

 // "Nur verbinden": verbindet mit der Auswahl, die gerade im Fenster zu sehen ist, ohne die Datei zu ändern.
 // Weicht sie von der gespeicherten ab, startet mstsc mit einer Kopie unter %TEMP%\RDP Pilot,
 // in die die Auswahl geschrieben wird. Sonst wird die Datei direkt gestartet (vorher Prüfung, ob die
 // gespeicherten Bildschirme gerade angeschlossen sind).
 void StartOnly() {
  if(current==null)return;
  var sel=map.Selection;
  var main=map.MainMonitor;
  if(sel.Count>0&&SelectionDiffers(sel,main)) {
   if(sel.Count>1&&!Monitors.Adjacent(sel)) {
    var answer=MessageBox.Show(this,Texte.Get(TextId.NotAdjacentConnect),
     AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
    if(answer!=DialogResult.Yes)return;
   }
   if(LaunchChecked(current,f=>f.ApplyMonitors(sel,resolution.Checked,main)))
    Status(Texte.Get(TextId.ConnectedOnly,Monitors.Describe(sel)),InfoKind.Info);
   return;
  }
  string missing=current.MissingMonitors(monitors);
  if(missing!=null) {
   var answer=MessageBox.Show(this,Texte.Get(TextId.MissingConnect,Path.GetFileNameWithoutExtension(current.Path),missing),
    AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Warning);
   if(answer!=DialogResult.Yes)return;
  }
  LaunchChecked(current,null);
 }

 // Startet mstsc mit genau der Fassung, die geprüft wurde (RdpLaunch): Die Datei wird frisch eingelesen,
 // mehrdeutige Ziel- oder Gateway-Einträge werden abgelehnt, und weicht irgendeine Einstellung außer der
 // Monitorauswahl von der angezeigten Fassung (shown) ab, werden die Änderungen gezeigt und der Start muss
 // bestätigt werden.
 // modify ändert nur die Kopie, die mstsc bekommt.
 bool LaunchChecked(RdpFile shown,Action<RdpFile> modify) {
  string name=Path.GetFileNameWithoutExtension(shown.Path);
  try {
   string problem;
   var fresh=RdpLaunch.Read(shown.Path,out problem);
   if(problem!=null){Status(problem,InfoKind.Error);return false;}
   if(fresh.SettingsSignature!=shown.SettingsSignature) {
    // Ziel- und Sicherheitsänderungen vollständig vorne, alle Änderungen ungekürzt unter „Alle Änderungen“
    Func<string> all;
    string summary=shown.DescribeChanges(fresh,out all);
    var answer=MessageBox.ShowDetails(this,Texte.Get(TextId.ChangedSinceShown,name,summary),all,Texte.Get(TextId.AllChanges),
     MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
    if(answer!=DialogResult.Yes){Status(Texte.Get(TextId.NotConnectedChanged),InfoKind.Warning);return false;}
   }
   RdpLaunch.Start(fresh,modify);
   return true;
  } catch(Exception ex){Status(Texte.Get(TextId.ConnectFailed,Texte.Message(ex)),InfoKind.Error);return false;}
 }


 // Weicht die Auswahl im Fenster (Monitore oder Hauptmonitor) von der gespeicherten ab?
 bool SelectionDiffers(IList<MonitorInfo> sel,MonitorInfo main) {
  var saved=current.CurrentMonitors(monitors);
  if(current.MissingMonitors(monitors)!=null)return true;
  if(saved.Count!=sel.Count||saved.Any(m=>!sel.Contains(m)))return true;
  if(sel.Count>1) {
   var savedMain=current.CurrentMain(monitors);
   if(savedMain!=null&&main!=null&&savedMain!=main)return true;
  }
  return false;
 }

 // Systemprogramme (Explorer, mstsc) nur über feste Pfade und direkt starten, nicht über die Shell
 void Run(string file,string args) {
  try {Process.Start(new ProcessStartInfo(file,args){UseShellExecute=false});}
  catch(Exception ex){Status(Texte.Get(TextId.StartFailed,file,Texte.Message(ex)),InfoKind.Error);}
 }

 void Status(string text,InfoKind kind){info.SetMessage(text,kind);}

 // --- Update-Prüfung über GitHub (Globale Richtlinien, Abschnitt "Updates") ----------
 // Automatisch still kurz nach dem Start, höchstens alle 20 Stunden; nicht bei Vorschaubildern und Screenshots
 protected override void OnShown(EventArgs e) {
  base.OnShown(e);
  if(live){StartWatching();RdpLaunch.CleanTemp(TimeSpan.FromMinutes(10));}
  if(UpdateCheck.Disabled||Demo.Active)return;
  UpdateSettings.Load();
  autoUpdateRetry.Tick+=(s,a)=>{autoUpdateRetry.Stop();TryAutoUpdate();};
  if(reopened) {
   // nach dem Wechsel der Sprache: bekannte neue Version wieder anzeigen, Einstellungen wieder öffnen, nur die
   // normale automatische Prüfung (höchstens alle 20 Stunden)
   reopened=false;
   if(reopenUpdate!=null){update=reopenUpdate;reopenUpdate=null;ShowUpdateBar(true);}
   if(reopenSettings){reopenSettings=false;BeginInvoke(new Action(ShowSettings));}
   var later=new System.Windows.Forms.Timer{Interval=15000};
   later.Tick+=async (s,a)=>{later.Stop();later.Dispose();await CheckForUpdates(false);};
   later.Start();
   return;
  }
  if(AfterUpdate) {
   // Neustart durch das Update-Skript: Ergebnis melden
   // Meldungen ohne Technik und ohne Pfade; Einzelheiten nur ins Fehlerprotokoll
   string result=UpdateCheck.LastResult(UpdateAttempt);
   if(result!=null&&result.StartsWith("OK "))Status(Texte.Get(TextId.UpdateInstalled,AppInfo.ShortVersion(result.Substring(3).Trim())),InfoKind.Success);
   else if(result!=null&&result.StartsWith("ZURUECK")) {
    Log.Write("Update",result);
    Status(Texte.Get(TextId.PreviousRestored),InfoKind.Success);
   }
   else if(result!=null) {
    Log.Write("Update",result);
    Status(Texte.Get(TextId.UpdateNotInstalledLog),InfoKind.Error);
   }
  }
  // bei jedem Start still prüfen, etwa 15 s nach dem Start, ohne 20-Stunden-Sperre
  if(InstallNow) {
   BeginInvoke(new Action(async ()=>{
    // ab 1.69: nur installieren, wenn die alte Instanz den Auftrag über ihren Kanal erteilt hat und diese Instanz ihn
    // übernommen und bestätigt hat (UpdateCheck.AcceptRestart); sonst normal weiterlaufen, ohne zu installieren
    // (z. B. von Hand mit "--aktualisieren" gestartet), der Grund steht im Fehlerprotokoll
    int oldPid=OldPid;
    string token=OldToken;
    long oldStart=0;
    string approvedVersion=null,approvedSha=null;
    string refused=await Task.Run(()=>UpdateCheck.AcceptRestart(oldPid,token,out oldStart,out approvedVersion,out approvedSha));
    ApprovedVersion=approvedVersion;
    ApprovedSha256=approvedSha;
    if(refused!=null) {
     Log.Write("Update","Start mit „--aktualisieren“ ohne Updateauftrag – nicht installiert ("+refused+").");
     InstallNow=false;
     StartUpdateTimer();
     return;
    }
    // erst installieren, wenn die alte Instanz mit Administratorrechten nachweislich beendet ist
    bool ended=await Task.Run(()=>UpdateCheck.WaitForOldInstance(oldPid,oldStart,10000));
    if(!ended) {
     Log.Write("Update","Neustart mit normalen Rechten: Ende der alten Instanz (Prozess "+OldPid+") nicht bestätigt, nicht installiert.");
     MessageBox.Show(this,Texte.Get(TextId.OldInstanceRunning,AppInfo.FullName),AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
     // wie bei einem abgelehnten Auftrag normal weiterlaufen, mit der üblichen Prüfung nach dem Start
     InstallNow=false;
     StartUpdateTimer();
     return;
    }
    await CheckForUpdates(true);
    if(update!=null) {
     // nur das Release, dem in der alten Instanz zugestimmt wurde (Version und signierte Prüfsumme aus dem Auftrag);
     // ist inzwischen ein anderes veröffentlicht, erneut fragen (Rückfrage mit der neuen Version)
     if(!String.Equals(update.Version,ApprovedVersion,StringComparison.Ordinal)||
        !String.Equals(update.Sha256,ApprovedSha256,StringComparison.OrdinalIgnoreCase)) {
      Log.Write("Update","Updateauftrag für Version "+ApprovedVersion+", gefunden wurde "+update.Version+
       " (oder eine andere Prüfsumme) – nicht ohne neue Zustimmung installiert.");
      InstallNow=false;
      await InstallUpdate();
     }
     else await InstallUpdate(true,true);
    }
    // Ab 1.74 (Befund P3 vom 11.12.2026): Endet der übernommene Auftrag, ohne dass RDP Pilot für die Installation
    // beendet wird (kein Update gefunden, anderes Release abgelehnt, Installation gescheitert), normal weiterlaufen,
    // mit der üblichen Prüfung nach dem Start
    if(!installing&&!IsDisposed) {
     InstallNow=false;
     StartUpdateTimer();
    }
   }));
   return;
  }
  StartUpdateTimer();
 }

 // bei jedem Start still prüfen, etwa 15 s nach dem Start, ohne 20-Stunden-Sperre
 void StartUpdateTimer() {
  var timer=new System.Windows.Forms.Timer{Interval=15000};
  timer.Tick+=async (s,a)=>{
   timer.Stop();
   timer.Dispose();
   await CheckForUpdates(false,true);
  };
  timer.Start();
 }

 UpdateHooks MakeUpdateHooks() {
  return new UpdateHooks{
   Status=CurrentUpdateStatus,
   Auto=()=>{UpdateSettings.Load();return UpdateSettings.Auto;},
   CheckNow=()=>CheckForUpdates(true),
   CanInstall=()=>update!=null&&!String.IsNullOrEmpty(update.ZipUrl)&&CanStartInstall(UpdateCheck.InstallBlocker()),
   Install=()=>BeginInvoke(new Action(()=>{var t=InstallUpdate();})), // erst nach dem Schließen des Info-Fensters
   OpenPage=OpenReleasePage
  };
 }

 // Stand für das Info-Fenster: Symbol, Überschrift und zweite Zeile
 UpdateStatus CurrentUpdateStatus() {
  UpdateSettings.Load();
  string last=UpdateSettings.Last==DateTime.MinValue?"":Texte.Get(TextId.LastChecked,Texte.Date(UpdateSettings.Last.ToLocalTime()));
  // Fehler zuerst: auch ein fehlgeschlagenes automatisches Update steht so mit "Details" im Info-Fenster
  if(updateFailure!=null)return updateFailure;
  // automatisches Aktualisieren gescheitert: Kurzmeldung mit "Details" statt der letzten Prüfung
  if(update!=null&&installFailure!=null)return new UpdateStatus(UpdateKind.Available,Texte.Get(TextId.VersionAvailable,AppInfo.ShortVersion(update.Version)),Texte.Get(TextId.UpdateFailedShort),installFailure);
  // neue Version, aber nicht (gültig) signiert: wird nicht installiert, Grund mit "Details"
  if(update!=null&&update.Problem!=null)return new UpdateStatus(UpdateKind.Available,Texte.Get(TextId.VersionAvailable,AppInfo.ShortVersion(update.Version)),Texte.Local(update.Problem),update.ProblemDetail);
  if(update!=null)return new UpdateStatus(UpdateKind.Available,Texte.Get(TextId.VersionAvailable,AppInfo.ShortVersion(update.Version)),last);
  if(UpdateSettings.Last==DateTime.MinValue)return new UpdateStatus(UpdateKind.Unknown,Texte.Get(TextId.NotYetChecked),"");
  return new UpdateStatus(UpdateKind.Current,Texte.Get(TextId.Current),last);
 }

 Task<UpdateStatus> CheckForUpdates(bool manual){return CheckForUpdates(manual,false);}

 // Neueste Version auf GitHub abfragen. Automatisch (manual = false) still: beim Start (atStart) immer,
 // sonst höchstens alle 20 Stunden. Fehler erscheinen nur im Info-Fenster.
 async Task<UpdateStatus> CheckForUpdates(bool manual,bool atStart) {
  if(UpdateCheck.Disabled||Demo.Active||updateRunning)return CurrentUpdateStatus();
  UpdateSettings.Load();
  if(!manual&&(!UpdateSettings.Auto||(!atStart&&(DateTime.UtcNow-UpdateSettings.Last).TotalHours<20)))return CurrentUpdateStatus();
  updateRunning=true;
  try {
   // vor der Prüfung unter der Ziel-Sperre aufräumen, was ein abgebrochenes Update hinterlassen hat
   var release=await Task.Run(()=>{UpdateCheck.Cleanup();return UpdateCheck.Latest();});
   updateFailure=null;
   UpdateSettings.Last=DateTime.UtcNow;
   UpdateSettings.Save();
   if(UpdateCheck.IsNewer(release.Version)) {
    if(update==null||update.Version!=release.Version)installFailure=null;
    update=release;
    ShowUpdateBar(true);
    // "Automatisch aktualisieren": ohne Rückfrage installieren, sobald nichts mehr läuft (nicht bei "Jetzt prüfen")
    if(!manual&&UpdateSettings.AutoInstall&&!String.IsNullOrEmpty(release.ZipUrl)&&
     (UpdateCheck.InstallBlocker()==null||(!InstallNow&&UpdateCheck.OnlyElevationBlocks(release))))
     BeginInvoke(new Action(TryAutoUpdate));
   } else {
    update=null;
    ShowUpdateBar(false);
   }
  } catch(Exception ex) {
   // "Nur Vorabversionen" ist kein Fehler: gilt als geprüft
   if(ex is UpdateCheck.PreReleaseOnlyException){UpdateSettings.Last=DateTime.UtcNow;UpdateSettings.Save();update=null;ShowUpdateBar(false);}
   updateFailure=UpdateStatus.FromError(ex); // erscheint nur im Info-Fenster
  } finally {updateRunning=false;}
  return CurrentUpdateStatus();
 }

 // Beschäftigt: ungespeicherte Monitorauswahl oder ein Dialog (Info-Fenster, Rückfrage, Datei öffnen) ist offen
 bool BusyForUpdate() {
  if(current!=null&&map.Selection.Count>0&&current.MissingMonitors(monitors)==null&&SelectionDiffers(map.Selection,map.MainMonitor))return true;
  foreach(Form f in Application.OpenForms)
   if(f!=this&&f.Visible&&f.Modal)return true;
  return !CanFocus; // modaler Systemdialog (z. B. Datei öffnen) sperrt das Hauptfenster
 }

 // "Automatisch aktualisieren": installieren, wenn nichts läuft – sonst alle 5 Minuten erneut versuchen
 void TryAutoUpdate() {
  if(IsDisposed||update==null||installing||Demo.Active||!UpdateSettings.AutoInstall||!UpdateSettings.Auto)return;
  // läuft RDP Pilot mit Administratorrechten: mit normalen Rechten neu starten und dort installieren
  // (nie nach "--aktualisieren", damit sich nichts im Kreis startet)
  bool restart=!InstallNow&&UpdateCheck.OnlyElevationBlocks(update);
  if(!restart&&(UpdateCheck.InstallBlocker()!=null||String.IsNullOrEmpty(update.ZipUrl)))return;
  if(UpdateCheck.Busy)return;
  if(BusyForUpdate()){autoUpdateRetry.Stop();autoUpdateRetry.Start();return;}
  if(restart) {
   if(UpdateCheck.RestartUnelevated(update)){installing=true;Close();}
   return;
  }
  var t=InstallUpdate(true);
 }

 void ShowUpdateBar(bool show) {
  if(IsDisposed)return;
  show=show&&update!=null;
  if(show) {
   updateBar.Text=Texte.Get(TextId.BarText,AppInfo.ShortVersion(update.Version),AppInfo.DisplayVersion);
   updateBar.NewVersion=AppInfo.ShortVersion(update.Version);
   string blocker=UpdateCheck.InstallBlocker();
   // nicht abgeschlossenes Update: Der Knopf bietet die Wiederherstellung an
   updateBar.Install.Enabled=CanStartInstall(blocker)&&!String.IsNullOrEmpty(update.ZipUrl);
   string tip=blocker==null?null:Texte.Local(blocker);
   if(blocker==UpdateCheck.PendingText)tip=Texte.Get(TextId.BarPending);
   if(blocker==UpdateCheck.ElevatedText&&!InstallNow)tip=Texte.Get(TextId.BarElevatedRestart,AppInfo.FullName);
   // ohne gültige Signatur nur die Kurzmeldung; der technische Text steht im Info-Fenster unter "Details"
   tips.SetToolTip(updateBar.Install,tip??(update.Problem!=null?Texte.Get(TextId.NotInstalledProblem,Texte.Local(update.Problem)):
    String.IsNullOrEmpty(update.ZipUrl)?Texte.Get(TextId.NoZip):Texte.Get(TextId.TipInstallBar)));
   tips.SetToolTip(updateBar.Page,Texte.Get(TextId.TipReleasePage));
   tips.SetToolTip(updateBar.Later,Texte.Get(TextId.TipLater));
   string notes=Texte.Language==UiLanguage.EN&&!String.IsNullOrEmpty(update.NotesEn)?update.NotesEn:update.Notes;
   tips.SetToolTip(updateBar,String.IsNullOrEmpty(notes)?Texte.Get(TextId.NotesOnPage):Texte.Get(TextId.ChangesHeader)+"\r\n"+notes);
  }
  if(show==updateBar.Visible)return;
  int barHeight=Ui.Px(52)+Ui.Px(12);
  updateBar.Visible=show;
  layout.RowStyles[1].Height=show?barHeight:0;
  // Fenster um die Leiste vergrößern, soweit der Bildschirm reicht, und beim Ausblenden genau um den gewachsenen
  // Betrag wieder verkleinern (sonst wächst das Fenster mit jedem Update); gespeichert wird ohne Leiste
  if(WindowState==FormWindowState.Normal) {
   var wa=Screen.FromControl(this).WorkingArea;
   if(show){int grow=Math.Max(0,Math.Min(barHeight,wa.Bottom-Bottom));if(grow>0)Height+=grow;barGrow=grow;}
   else {if(barGrow>0)Height=Math.Max(MinimumSize.Height,Height-barGrow);barGrow=0;}
  }
  else if(!show)barGrow=0;
 }

 // Installieren möglich: kein Hindernis, nur ein nicht abgeschlossenes Update (dann zuerst Wiederherstellung) oder nur
 // die Administratorrechte (dann Neustart mit normalen Rechten, im Zweifel Rückfall auf die Meldung)
 static bool CanStartInstall(string blocker){return blocker==null||blocker==UpdateCheck.PendingText||(!InstallNow&&blocker==UpdateCheck.ElevatedText);}

 void OpenReleasePage() {
  UpdateCheck.OpenPage(update!=null?update.Url:null);
 }

 Task InstallUpdate(){return InstallUpdate(false,false);}
 Task InstallUpdate(bool automatic){return InstallUpdate(automatic,false);}

 // report: Fehler auch ohne Rückfrage melden (nach "--aktualisieren" hat der Benutzer das Update ausdrücklich gewollt)
 async Task InstallUpdate(bool automatic,bool report) {
  if(update==null||installing)return;
  var info=update;
  // nur ein Update zur Zeit, auch über mehrere RDP-Pilot-Fenster und Konten hinweg
  if(UpdateCheck.Busy) {
   if(!automatic)MessageBox.Show(this,Texte.Get(TextId.Running),AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Information);
   return;
  }
  // nicht abgeschlossenes Update: erst die vorherige Version wiederherstellen (nur von Hand, mit Rückfrage)
  if(UpdateCheck.InstallBlocker()==UpdateCheck.PendingText) {
   if(automatic&&!report)return;
   // zuerst still aufräumen, was nichts verändert hat (unter der Sperre des Installationsziels)
   UpdateCheck.Cleanup();
   if(UpdateCheck.InstallBlocker()==UpdateCheck.PendingText) {
    if(UpdateCheck.OfferRepair(this)){installing=true;Close();}
    return;
   }
  }
  // mit Administratorrechten (und normale Rechte vorhanden): mit normalen Rechten neu starten und dort installieren
  if(!automatic&&!InstallNow&&UpdateCheck.InstallBlocker()==UpdateCheck.ElevatedText) {
   if(UpdateCheck.OnlyElevationBlocks(info)) {
    if(MessageBox.Show(this,Texte.Get(TextId.AskRestartUnelevated,AppInfo.FullName,AppInfo.ShortVersion(info.Version)),
     AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
    if(UpdateCheck.RestartUnelevated(info)){installing=true;Close();return;}
   }
   // Neustart nicht möglich: wie bisher auf den normalen Start verweisen
   MessageBox.Show(this,Texte.Get(TextId.ElevatedText),AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Information);
   return;
  }
  if(!automatic) {
   if(MessageBox.Show(this,Texte.Get(TextId.AskUpdateNow,AppInfo.FullName,AppInfo.ShortVersion(info.Version)),AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
  }
  installing=true;
  foreach(var b in new[]{updateBar.Install,updateBar.Page,updateBar.Later})b.Enabled=false;
  string barText=updateBar.Text;
  try {
   updateBar.NewVersion=null; // während des Downloads einzeilig
   updateBar.Text=Texte.Get(TextId.LoadingVersion,AppInfo.ShortVersion(info.Version));
   await UpdateCheck.Install(info,percent=>BeginInvoke(new Action(()=>updateBar.Text=Texte.Get(TextId.LoadingVersionPercent,AppInfo.ShortVersion(info.Version),percent))));
   Close(); // das Skript wartet auf das Programmende, ersetzt die EXE und startet neu
  } catch(Exception ex) {
   // automatisch: keine Meldung – die Hinweisleiste bleibt, die Kurzmeldung mit "Details" steht im Info-Fenster
   Log.Write(automatic?"Update automatisch installieren":"Update installieren",ex);
   if(automatic)installFailure=(ex.Data["Detail"] as string)??ex.Message;
   if(automatic&&report)
    MessageBox.Show(this,Texte.Get(TextId.UpdateNotInstalledRunsOn,AppInfo.FullName,Texte.Message(ex)),
     AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
   else if(!automatic) {
    // technischer Text (deutsch) nur unter "Details", nicht in der Meldung selbst
    string detail=ex.Data.Contains("Detail")?ex.Data["Detail"] as string:null;
    if(String.IsNullOrEmpty(detail))
     MessageBox.Show(this,Texte.Get(TextId.UpdateFailedMessage,Texte.Message(ex)),AppInfo.FullName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
    else
     MessageBox.ShowDetails(this,Texte.Get(TextId.UpdateFailedMessage,Texte.Message(ex)),()=>detail,Texte.Get(TextId.Details),
      MessageBoxButtons.OK,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button1);
   }
   updateBar.Text=barText;
   updateBar.NewVersion=AppInfo.ShortVersion(info.Version);
   updateBar.Page.Enabled=true;
   updateBar.Later.Enabled=true;
   updateBar.Install.Enabled=CanStartInstall(UpdateCheck.InstallBlocker());
   installing=false;
  }
 }

 // Info-Fenster (Klick auf die Versions-Plakette)
 void ShowAbout() {
  if(IsDisposed||installing)return;
  AboutDialog.ShowFor(this,folder);
 }

 // Einstellungen (ab 1.68): Sprache, Fenster, Updates. Nach dem Wechsel der Sprache schließt sich das Hauptfenster
 // und öffnet sich neu (Program), mit wieder offenen Einstellungen
 void ShowSettings() {
  if(IsDisposed||installing)return;
  bool autoInstallBefore=UpdateSettings.AutoInstall;
  bool rememberBefore=UpdateSettings.WindowRememberPosition;
  bool languageChanged=SettingsDialog.ShowFor(this,ResetWindowSize,()=>{
   // "Fensterposition merken" eingeschaltet: aktuelle Stelle gleich sichern
   if(UpdateSettings.WindowRememberPosition&&!rememberBefore)SaveWindowSize(true);
   rememberBefore=UpdateSettings.WindowRememberPosition;
   // "Automatisch aktualisieren" eingeschaltet: sofort versuchen, wenn schon eine neue Version bekannt ist
   if(UpdateSettings.AutoInstall&&!autoInstallBefore&&update!=null)BeginInvoke(new Action(TryAutoUpdate));
   autoInstallBefore=UpdateSettings.AutoInstall;
  });
  if(!languageChanged||!live||installing||IsDisposed)return;
  reopenSettings=true;
  ReopenForLanguage=true;
  ReopenFile=CurrentPath();
  reopenBounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
  // ohne die Hinweisleiste: das neue Fenster wächst beim Einblenden selbst wieder darum
  if(barGrow>0&&WindowState==FormWindowState.Normal)reopenBounds.Height=Math.Max(MinimumSize.Height,reopenBounds.Height-barGrow);
  reopenState=WindowState==FormWindowState.Maximized?FormWindowState.Maximized:FormWindowState.Normal;
  reopenUpdate=update;
  BeginInvoke(new Action(Close));
 }

 static bool reopenSettings;

 // "Standardgröße wiederherstellen": Standardgröße, mittig auf dem aktuellen Bildschirm
 void ResetWindowSize() {
  if(IsDisposed)return;
  WindowState=FormWindowState.Normal;
  var wa=Screen.FromControl(this).WorkingArea;
  int extra=updateBar.Visible?Ui.Px(52)+Ui.Px(12):0;
  Size=new Size(Math.Max(MinimumSize.Width,Math.Min(defaultSize.Width,wa.Width)),Math.Max(MinimumSize.Height,Math.Min(defaultSize.Height+extra,wa.Height)));
  barGrow=updateBar.Visible?Math.Min(extra,Math.Max(0,Height-Math.Min(defaultSize.Height,wa.Height))):0;
  Location=new Point(wa.X+(wa.Width-Width)/2,wa.Y+(wa.Height-Height)/2);
  SaveWindowSize(true);
 }

 // Fenstergröße sichern: normale Größe ohne Hinweisleiste, maximiert, Bildschirm und Stelle (nur lokal, nicht bei
 // den Demo-Screenshots); geschrieben wird nur bei einer Änderung
 void SaveWindowSize(){SaveWindowSize(false);}
 void SaveWindowSize(bool force) {
  if(!live||!IsHandleCreated)return;
  UpdateSettings.Load();
  bool changed=force;
  // minimiert: Bildschirm und "maximiert" nicht aus dem minimierten Zustand ablesen, die bisherigen Werte bleiben
  if(WindowState!=FormWindowState.Minimized) {
   bool maximized=WindowState==FormWindowState.Maximized;
   var normal=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
   var scr=maximized?Screen.FromControl(this):Screen.FromRectangle(normal);
   int x=normal.X-scr.WorkingArea.X,y=normal.Y-scr.WorkingArea.Y;
   if(maximized!=UpdateSettings.WindowMaximized||!String.Equals(scr.DeviceName,UpdateSettings.WindowScreen,StringComparison.Ordinal)||
      x!=UpdateSettings.WindowX||y!=UpdateSettings.WindowY) {
    UpdateSettings.WindowMaximized=maximized;
    UpdateSettings.WindowScreen=scr.DeviceName;
    UpdateSettings.WindowX=x;
    UpdateSettings.WindowY=y;
    changed=true;
   }
  }
  if(ScalePercent!=UpdateSettings.WindowScale){UpdateSettings.WindowScale=ScalePercent;changed=true;}
  var size=WindowState==FormWindowState.Normal?Size:RestoreBounds.Size;
  if(barGrow>0)size=new Size(size.Width,Math.Max(MinimumSize.Height,size.Height-barGrow));
  if(changed||size.Width!=UpdateSettings.WindowWidth||size.Height!=UpdateSettings.WindowHeight||UpdateSettings.WindowLayout!=WindowLayoutVersion) {
   UpdateSettings.WindowLayout=WindowLayoutVersion;
   UpdateSettings.WindowWidth=size.Width;
   UpdateSettings.WindowHeight=size.Height;
   UpdateSettings.Save();
  }
 }

 // Beim Schließen (auch vor dem Update-Neustart und vor dem Neuöffnen in einer anderen Sprache) die Größe sichern
 protected override void OnFormClosing(FormClosingEventArgs e) {
  sizeSave.Stop();
  SaveWindowSize();
  base.OnFormClosing(e);
 }

 // Vor dem neuen Hauptfenster: Ergebnis eines Updates und "--aktualisieren" gelten nur für den ersten Start
 public static void PrepareReopen(MainForm old) {
  reopened=true;
  AfterUpdate=false;
  InstallNow=false;
  UpdateAttempt=null;
 }

 // Für die Demo-Screenshots: Verbindungsliste aufklappen
 internal ContextMenuStrip OpenConnectionListForDemo(){return select.OpenMenuForDemo();}
 internal void SetConnectionListOpenForDemo(bool value){select.SetOpenForDemo(value);}

 // --- RDP-Liste ---------------------------------------------------------------
 string CurrentPath(){return select.SelectedIndex>=0&&select.SelectedIndex<paths.Count?paths[select.SelectedIndex]:null;}

 static string DescribeFile(string path) {
  try {return Describe(RdpFile.Load(path));} catch {return "";}
 }
 static string Describe(RdpFile f) {
  string server=f.Server,user=f.User;
  if(server.Length>0&&user.Length>0)return server+"  ·  "+user;
  return server+user;
 }

 void AddPath(string path,bool selectIt){AddPath(path,selectIt,false);}
 // lazy: Netzwerkpfad nicht lesen, bevor er ausgewählt wird
 void AddPath(string path,bool selectIt,bool lazy) {
  string full=Path.GetFullPath(path);
  // ohne ausdrückliche Auswahl nur lesen, was lokal ist und über keine Umleitung führt (auch im Programmordner)
  if(!selectIt){bool missing;lazy=!RdpFile.SafeToTouch(full,out missing);}
  if(!RdpFile.IsRdp(full)){Status(Texte.Get(TextId.NoRdpFile,Path.GetFileName(full)),InfoKind.Warning);return;}
  int index=paths.FindIndex(p=>String.Equals(p,full,StringComparison.OrdinalIgnoreCase));
  if(index<0) {
   paths.Add(full);
   string title=Path.GetFileNameWithoutExtension(full);
   if(!InFolder(full))title=title+"  ("+Path.GetDirectoryName(full)+")";
   select.Items.Add(new ModernSelect.Item{Title=title,Detail=lazy&&!selectIt?Texte.Get(TextId.NetworkLazy):DescribeFile(full),Tag=full});
   index=paths.Count-1;
   if(!InFolder(full))RememberFile(full);
  }
  UpdateCount();
  if(selectIt){if(select.SelectedIndex==index)LoadCurrent();else select.SelectedIndex=index;}
 }

 // Verbindung aus einem anderen Ordner merken, damit sie beim nächsten Start wieder in der Liste steht
 void RememberFile(string full) {
  if(!live)return;
  UpdateSettings.Load();
  if(UpdateSettings.Files.Contains(full,StringComparer.OrdinalIgnoreCase))return;
  UpdateSettings.Files.Add(full);
  // nicht mehr vorhandene Dateien entfernen, Liste begrenzen
  UpdateSettings.Files.RemoveAll(f=>{bool missing;return RdpFile.SafeToTouch(f,out missing)&&missing;}); // Netzwerk und Umleitungen nicht prüfen
  while(UpdateSettings.Files.Count>UpdateSettings.MaxFiles)UpdateSettings.Files.RemoveAt(0);
  UpdateSettings.Save();
 }

 // Zuletzt gewählte Verbindung merken
 void RememberLast(string full) {
  if(!live||full==null)return;
  UpdateSettings.Load();
  if(String.Equals(UpdateSettings.LastFile,full,StringComparison.OrdinalIgnoreCase))return;
  UpdateSettings.LastFile=full;
  UpdateSettings.Save();
 }

 void ReloadList(string keep){ReloadList(keep,false);}
 // manual: von Hand (F5) – dann auch einen Programmordner im Netzwerk oder hinter einer Umleitung auflisten
 void ReloadList(string keep,bool manual) {
  // über "Andere Datei …" hinzugefügte Verbindungen aus anderen Ordnern bleiben in der Liste
  // Netzwerk und umgeleitete Pfade dabei nicht anfassen (bleiben ungelesen in der Liste)
  var external=paths.Where(p=>{bool missing;return !InFolder(p)&&(!RdpFile.SafeToTouch(p,out missing)||!missing);}).ToList();
  paths.Clear();select.Clear();
  if(folderAuto||manual) try {
   foreach(string f in Directory.GetFiles(folder,"*.rdp").OrderBy(f=>Path.GetFileName(f),StringComparer.CurrentCultureIgnoreCase))AddPath(f,false);
  } catch(Exception ex){Status(Texte.Get(TextId.FolderReadFailed,Texte.Message(ex)),InfoKind.Error);}
  foreach(string f in external)AddPath(f,false,true); // AddPath liest nur, was SafeToTouch erlaubt
  // keep ist die Verbindung, die man gerade ausgewählt hatte (ausdrücklich gewählt, darf also gelesen werden)
  bool keepMissing;
  if(keep!=null&&(!RdpFile.SafeToTouch(keep,out keepMissing)||!keepMissing))AddPath(keep,true);
  else {
   // von selbst nur eine lokale Verbindung ohne Umleitung auswählen; Netzwerk und umgeleitete Pfade erst, wenn
   // man sie anklickt
   int first=paths.FindIndex(p=>{bool missing;return RdpFile.SafeToTouch(p,out missing)&&!missing;});
   if(first>=0)select.SelectedIndex=first;
   else LoadCurrent();
  }
  UpdateCount();
 }

 void UpdateCount() {
  int inFolder=paths.Count(p=>InFolder(p));
  connectionInfo.Text=inFolder==1?Texte.Get(TextId.CountInFolderOne):Texte.Get(TextId.CountInFolder,inFolder);
 }

 void Browse() {
  using(var dialog=new OpenFileDialog()) {
   dialog.Filter=Texte.Get(TextId.FileFilter);
   string cur=CurrentPath();
   dialog.InitialDirectory=cur!=null?Path.GetDirectoryName(cur):folder;
   if(dialog.ShowDialog(this)==DialogResult.OK)AddPath(dialog.FileName,true);
  }
 }

 void LoadCurrent() {
  string path=CurrentPath();
  RememberLast(path);
  current=null;
  if(path!=null) {
   try {
    current=RdpFile.Load(path);
    var item=select.SelectedItem;
    if(item!=null){item.Detail=Describe(current);select.Invalidate();}
    map.SetSelection(current.CurrentMonitors(monitors),current.CurrentMain(monitors));
    var sel=map.Selection;
    Status(Texte.Get(TextId.StartsOn,Path.GetFileNameWithoutExtension(path),Monitors.Describe(sel),sel.Count>1?Texte.Get(TextId.MainSuffix,map.MainMonitor.Nr):""),InfoKind.Info);
   } catch(Exception ex) {
    Status(Texte.Get(TextId.FileReadFailed,Texte.Message(ex)),InfoKind.Error);
   }
  } else {
   map.SetSelection(monitors.Where(m=>m.Primary));
  }
  UpdateState();
  // Die Verbindung ist auf Bildschirme eingestellt, die es gerade nicht gibt (z. B. unterwegs ohne Dockingstation)
  string missing=current!=null?current.MissingMonitors(monitors):null;
  if(missing!=null)
   Status(Texte.Get(TextId.MissingStatus,Path.GetFileNameWithoutExtension(current.Path),missing),InfoKind.Warning);
 }

 // selectionChanged: Auswahl wurde geändert -> Infozeile immer neu schreiben
 void UpdateState() {UpdateState(false);}
 void UpdateState(bool selectionChanged) {
  var sel=map.Selection;
  var main=map.MainMonitor;
  selectionInfo.Text=Texte.Get(TextId.SelectedCount,sel.Count,monitors.Count)+(main!=null?Texte.Get(TextId.SelectedMain,main.Nr):"");
  resolution.Enabled=sel.Count<=1;
  bool ok=current!=null&&sel.Count>0;
  connect.Enabled=ok;save.Enabled=ok;start.Enabled=current!=null;
  restore.Enabled=current!=null&&File.Exists(current.Path+".bak");
  if(current!=null&&sel.Count>1&&!Monitors.Adjacent(sel))
   Status(Texte.Get(TextId.NotAdjacentStatus),InfoKind.Warning);
  else if(current!=null&&sel.Count==0)
   Status(Texte.Get(TextId.SelectAtLeastOne),InfoKind.Warning);
  else if(current!=null&&(selectionChanged||info.Kind==InfoKind.Warning))
   Status(Texte.Get(TextId.SelectionStatus,Monitors.Describe(sel),main!=null?Texte.Get(TextId.SelectionMain,main.Nr):""),InfoKind.Info);
 }

 void SaveCurrent(bool andConnect) {
  if(current==null)return;
  var sel=map.Selection;
  if(sel.Count==0){Status(Texte.Get(TextId.SelectAtLeastOne),InfoKind.Warning);return;}
  if(!Monitors.Adjacent(sel)) {
   var answer=MessageBox.Show(this,Texte.Get(TextId.NotAdjacentSave),AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
   if(answer!=DialogResult.Yes)return;
  }
  bool backupCreated=false;
  // Fassung, deren Ziel angezeigt wurde: Daran misst "Speichern & verbinden" später, ob sich das Ziel geändert hat
  RdpFile shown=current.CopyTo(current.Path);
  try {
   current.ApplyMonitors(sel,resolution.Checked,map.MainMonitor);
   backupCreated=current.Save(backupCheck.Checked);
  } catch(RdpFile.ChangedOnDiskException) {
   // Die Datei wurde inzwischen außerhalb geändert (z. B. in der Remotedesktopverbindung): nichts überschreiben,
   // sondern auf Wunsch die aktuelle Fassung neu laden und nur die Monitorauswahl übernehmen
   var answer=MessageBox.Show(this,Texte.Get(TextId.ChangedSinceLoad,Path.GetFileName(current.Path)),AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
   if(answer!=DialogResult.Yes){Status(Texte.Get(TextId.NotSavedChanged),InfoKind.Warning);return;}
   try {
    var fresh=RdpFile.Load(current.Path);
    fresh.ApplyMonitors(sel,resolution.Checked,map.MainMonitor);
    backupCreated=fresh.Save(backupCheck.Checked);
    current=fresh;
   } catch(Exception ex) {
    Status(Texte.Get(TextId.SaveFailed,Texte.Message(ex)),InfoKind.Error);
    return;
   }
  } catch(Exception ex) {
   Status(Texte.Get(TextId.SaveFailed,Texte.Message(ex)),InfoKind.Error);
   return;
  }
  string text=Texte.Get(TextId.Saved,Monitors.Describe(sel));
  if(sel.Count>1)text+=Texte.Get(TextId.MainSuffix,map.MainMonitor.Nr);
  else text+=" ("+sel[0].Bounds.Width+" x "+sel[0].Bounds.Height+")";
  if(backupCreated)text+=Texte.Get(TextId.BackupCreated,Path.GetFileName(current.Path)+".bak");
  Status(text+".",InfoKind.Success);
  UpdateState();
  if(andConnect) {
   if(LaunchChecked(shown,null))Close();
  }
 }

 void RestoreBackup() {
  if(current==null)return;
  string backup=current.Path+".bak";
  if(!File.Exists(backup))return;
  var answer=MessageBox.Show(this,Texte.Get(TextId.AskRestore,Path.GetFileName(backup)),AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
  if(answer!=DialogResult.Yes)return;
  try {
   // über eine vollständig geschriebene Hilfsdatei; nur, wenn die Datei noch der angezeigten Fassung entspricht
   RdpFile.ReplaceWith(current.Path,backup,current);
   File.Delete(backup);
  } catch(RdpFile.ChangedOnDiskException) {
   Status(Texte.Get(TextId.NotRestoredChanged,Path.GetFileName(current.Path)),InfoKind.Warning);
   return;
  } catch(Exception ex){Status(Texte.Get(TextId.RestoreFailed,Texte.Message(ex)),InfoKind.Error);return;}
  LoadCurrent();
  Status(Texte.Get(TextId.OriginalRestored),InfoKind.Success);
 }

 // --- Farbschema ----------------------------------------------------------------
 protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Native.DarkTitle(Handle);}
 // Windows meldet einen Wechsel zwischen hellem und dunklem Modus mit WM_SETTINGCHANGE "ImmersiveColorSet"
 protected override void WndProc(ref Message m) {
  base.WndProc(ref m);
  // ImmersiveColorSet kommt bei Wechsel hell/dunkel und bei geänderter Akzentfarbe,
  // WM_DWMCOLORIZATIONCOLORCHANGED (0x0320) ebenfalls bei geänderter Akzentfarbe
  bool colorChange=m.Msg==0x0320||(m.Msg==0x001A&&m.LParam!=IntPtr.Zero&&Marshal.PtrToStringUni(m.LParam)=="ImmersiveColorSet");
  if(colorChange){Ui.ApplyPalette(Ui.DetectDark());ApplyTheme();}
 }
 void ApplyTheme() {
  BackColor=Ui.Bg;ForeColor=Ui.TextColor;
  ApplyTheme(this,false);
  if(IsHandleCreated)Native.DarkTitle(Handle);
  Invalidate(true);
 }
 static void ApplyTheme(Control parent,bool inCard) {
  foreach(Control control in parent.Controls) {
   bool card=inCard;
   if(control is Card){control.BackColor=Ui.Bg;card=true;}
   else if(!(control is ModernButton))control.BackColor=inCard?Ui.Surface:Ui.Bg;
   if(control is Label)control.ForeColor=(control.Tag as string)=="muted"?Ui.Muted:Ui.TextColor;
   ApplyTheme(control,card);
  }
 }
}

// Kurze Anleitung unter der Monitorauswahl: drei nummerierte Schritte nebeneinander
public class HelpSteps:Control {
 static readonly TextId[][] Steps={
  new[]{TextId.Step1Title,TextId.Step1Text},
  new[]{TextId.Step2Title,TextId.Step2Text},
  new[]{TextId.SaveConnect,TextId.Step3Text}
 };
 public HelpSteps() {
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
 }
 protected override void OnPaint(PaintEventArgs e) {
  var g=e.Graphics;
  g.Clear(BackColor);
  g.SmoothingMode=SmoothingMode.AntiAlias;
  using(var pen=new Pen(Ui.Border)) g.DrawLine(pen,Ui.Px(10),0,Width-Ui.Px(10),0);
  int pad=Ui.Px(12),gap=Ui.Px(20),badge=Ui.Px(22);
  int col=(Width-pad*2-gap*2)/3;
  var center=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding;
  for(int i=0;i<Steps.Length;i++) {
   int x=pad+i*(col+gap),y=Ui.Px(14);
   var circle=new Rectangle(x,y,badge,badge);
   using(var brush=new SolidBrush(Ui.Blend(Ui.Surface,Ui.Primary,Ui.Dark?0.35f:0.14f))) g.FillEllipse(brush,circle);
   TextRenderer.DrawText(g,(i+1).ToString(),Ui.SmallFont,circle,Ui.Dark?Ui.TextColor:Ui.Primary,center);
   int tx=x+badge+Ui.Px(10),tw=Math.Max(10,col-badge-Ui.Px(10));
   var titleFlags=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis;
   Size ts=TextRenderer.MeasureText(g,Texte.Get(Steps[i][0]),Ui.UiSemibold,new Size(tw,int.MaxValue),titleFlags);
   TextRenderer.DrawText(g,Texte.Get(Steps[i][0]),Ui.UiSemibold,new Rectangle(tx,y+(badge-ts.Height)/2,tw,ts.Height),Ui.TextColor,titleFlags);
   var bodyFlags=TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis;
   int by=y+badge+Ui.Px(4);
   TextRenderer.DrawText(g,Texte.Get(Steps[i][1]),Ui.SmallFont,new Rectangle(tx,by,tw,Height-by-Ui.Px(6)),Ui.Muted,bodyFlags);
  }
 }
}

// Sehr dezenter Textlink (kaum sichtbar), z. B. für Support-Funktionen
public class FaintLink:Control {
 bool hover;
 const TextFormatFlags Flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding;
 public FaintLink(string text) {
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
  Text=text;Font=Ui.SmallFont;Cursor=Cursors.Hand;TabStop=false;Margin=new Padding(0);
  Size=new Size(TextRenderer.MeasureText(text,Font,Size.Empty,Flags).Width+Ui.Px(20),Ui.Px(24));
 }
 protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
 protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
 protected override void OnPaint(PaintEventArgs e) {
  Color back=Parent!=null?Parent.BackColor:Ui.Surface;
  e.Graphics.Clear(back);
  // Ruhezustand fast in Hintergrundfarbe, bei Mouseover etwas deutlicher
  Color fore=Ui.Blend(back,Ui.Muted,hover?0.6f:0.18f);
  TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,fore,Flags|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
 }
}

}