// RDP Pilot – RDP-Sitzungen auf den richtigen Monitor lenken
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace RDPilot {

// Einstellungen als Seite im Hauptfenster (ab 1.75, vorher eigenes Fenster ab 1.68; ohne Navigation links, weil
// RDP Pilot nur diese eine weitere Seite hat). Karten Allgemein (Sprache), Fenster (Fensterposition merken,
// Standardgröße) und Updates (Automatisch prüfen, Automatisch aktualisieren) in der festen Reihenfolge der Globalen
// Richtlinien (Einstellungsseiten › Einheitliche Anordnung, Referenz Wake on LAN 1.113): schmal eine Spalte, ab
// 900 × Skalierung Inhaltsbreite zwei Spalten, ohne Höchstbreite (die Karten wachsen mit dem Fenster, seit 21.12.2026). Jede Zeile: Titel, darunter grau die Erklärung,
// rechts Schalter, Auswahl oder Knopf. Schalter und Auswahl gelten erst mit "Speichern"; "Abbrechen" verwirft alles
// und führt zur Verbindungsansicht zurück. "Standardgröße › Wiederherstellen" ist eine Aktion und wirkt sofort. Nach
// dem Speichern geht es ebenfalls zur Verbindungsansicht zurück, die Infozeile meldet "Einstellungen gespeichert."
// (Wunsch des Nutzers, abweichend von "Seite bleibt offen"); ändert sich die Sprache, öffnet sich das Hauptfenster
// in der neuen Sprache neu.
public class SettingsPage:Panel {
 // Aktion "Standardgröße wiederherstellen" (Hauptfenster), Rückmeldung nach dem Speichern, Sprache umgestellt und
 // zurück zur Verbindungsansicht ("Abbrechen" und nach dem Speichern)
 public Action ResetSize;
 public Action Saved;
 public Action<string> SaveFailed; // Grund; die Seite bleibt offen
 public Action LanguageChanged;
 public Action Back;

 readonly ModernSelect language;
 readonly ToggleSwitch position,check,autoInstall;
 readonly ModernButton save,cancel;
 readonly List<Row> rows=new List<Row>();
 readonly List<Card> cards=new List<Card>();
 readonly Dictionary<Card,Label> cardTitles=new Dictionary<Card,Label>();
 readonly Font titleFont,smallFont;
 string baseline;

 class Row {
  public Card Card;
  public Label Title,Desc;
  public Control Right;
 }

 // Bei den Demo-Screenshots (Demo.Active) die Vorgaben statt der gespeicherten Einstellungen zeigen
 public SettingsPage() {
  bool demo=Demo.Active;
  if(!demo)UpdateSettings.Load();
  SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
  AutoScroll=true;
  BackColor=Ui.Bg;ForeColor=Ui.TextColor;Font=Ui.UiFont;
  titleFont=new Font("Segoe UI Semibold",11.5f);
  smallFont=new Font("Segoe UI",8.75f);

  // ---------- Allgemein ----------
  var general=NewCard(L.T("Allgemein"));
  language=new ModernSelect{ShowIcon=false,Width=Ui.Px(210),Height=Ui.Px(36),BackColor=Ui.Surface};
  // „Automatisch (<erkannte Sprache>)“ oben, darunter die vorhandenen Sprachen mit eigenem Namen in fester Reihenfolge
  language.Items.Add(new ModernSelect.Item{Title=L.F("Automatisch ({0})",L.AutoLanguage.Name),Tag=L.AutoSetting,Plain=true});
  foreach(var l in L.Languages)language.Items.Add(new ModernSelect.Item{Title=l.Name,Tag=l.Code,Plain=true});
  string setting=demo?L.AutoSetting:L.ParseSetting(UpdateSettings.Language);
  language.SelectedIndex=0;
  for(int i=1;i<language.Items.Count;i++)if((string)language.Items[i].Tag==setting)language.SelectedIndex=i;
  AddRow(general,L.T("Sprache"),L.T("Automatisch richtet sich nach der Anzeigesprache von Windows. Nach dem Speichern öffnet sich das Fenster in der neuen Sprache."),language,false);

  // ---------- Fenster ----------
  var window=NewCard(L.T("Fenster"));
  position=new ToggleSwitch{BackColor=Ui.Surface,Checked=!demo&&UpdateSettings.WindowRememberPosition};
  AddRow(window,L.T("Fensterposition merken"),L.T("Aus: Das Fenster öffnet mittig auf dem Bildschirm, auf dem es zuletzt war. Ein: Es öffnet genau dort, wo es zuletzt war."),position,true);
  var reset=new ModernButton(L.T("Wiederherstellen"),ButtonKind.Secondary,"\uE7A7"){RowSize=true,Margin=Padding.Empty};
  reset.Click+=(s,e)=>{if(ResetSize!=null)ResetSize();};
  AddRow(window,L.T("Standardgröße"),L.T("Setzt das Fenster auf die Standardgröße zurück, mittig auf dem aktuellen Bildschirm."),reset,false);

  // ---------- Updates ----------
  var updates=NewCard(L.T("Updates"));
  check=new ToggleSwitch{BackColor=Ui.Surface,Checked=demo||UpdateSettings.Auto};
  AddRow(updates,L.T("Automatisch prüfen"),L.T("Kurz nach jedem Start still auf GitHub nach einer neuen Version suchen."),check,true);
  autoInstall=new ToggleSwitch{BackColor=Ui.Surface,Checked=!demo&&UpdateSettings.Auto&&UpdateSettings.AutoInstall};
  AddRow(updates,L.T("Automatisch aktualisieren"),L.F("Eine neue Version ohne Rückfrage installieren, sobald {0} nicht beschäftigt ist. {0} startet danach von selbst neu.",AppInfo.FullName),autoInstall,true);
  // "Automatisch aktualisieren" nur zusammen mit "Automatisch prüfen" (sonst gesperrt und grau)
  check.CheckedChanged+=(s,e)=>{if(!check.Checked)autoInstall.Checked=false;autoInstall.Enabled=check.Checked;};
  autoInstall.Enabled=check.Checked;

  // ---------- Knöpfe: "Abbrechen" links, "Speichern" ganz rechts ----------
  cancel=new ModernButton(L.T("Abbrechen"),ButtonKind.Secondary,null){Margin=Padding.Empty};
  save=new ModernButton(L.T("Speichern"),ButtonKind.Primary,"\uE74E"){Margin=Padding.Empty};
  ModernButton.SameWidth(cancel,save);
  cancel.Click+=(s,e)=>Cancel();
  save.Click+=(s,e)=>Save();
  Controls.Add(cancel);Controls.Add(save);

  baseline=State();
  Disposed+=(s,e)=>{titleFont.Dispose();smallFont.Dispose();};
 }

 Card NewCard(string title) {
  var card=new Card{BackColor=Ui.Surface}; // Kinder (Schalter, Auswahl, Knöpfe) malen ihre Ecken in der Kartenfarbe
  var head=new Label{Text=title,Font=titleFont,ForeColor=Ui.TextColor,BackColor=Ui.Surface,AutoSize=true,UseMnemonic=false};
  card.Controls.Add(head);
  cardTitles[card]=head;
  cards.Add(card);
  Controls.Add(card);
  return card;
 }

 void AddRow(Card card,string title,string desc,Control right,bool toggle) {
  var t=new Label{Text=title,ForeColor=Ui.TextColor,BackColor=Ui.Surface,AutoSize=true,UseMnemonic=false};
  var d=new Label{Text=desc,ForeColor=Ui.Muted,BackColor=Ui.Surface,AutoSize=false,UseMnemonic=false,Font=smallFont,Tag="muted"};
  // Klick auf den Titel schaltet den Schalter um; gesperrt: Titel grau
  if(toggle) {
   var sw=(ToggleSwitch)right;
   t.Cursor=Cursors.Hand;
   t.Click+=(s,e)=>{if(sw.Enabled)sw.Checked=!sw.Checked;};
  }
  right.EnabledChanged+=(s,e)=>{t.ForeColor=right.Enabled?Ui.TextColor:Ui.Muted;t.Tag=right.Enabled?null:"muted";t.Cursor=right.Enabled&&toggle?Cursors.Hand:Cursors.Default;};
  if(!right.Enabled)t.Tag="muted";
  right.AccessibleName=title;
  card.Controls.Add(t);card.Controls.Add(d);card.Controls.Add(right);
  rows.Add(new Row{Card=card,Title=t,Desc=d,Right=right});
 }

 int TextHeight(Label l,int width) {
  if(String.IsNullOrEmpty(l.Text))return 0;
  return TextRenderer.MeasureText(l.Text,l.Font,new Size(Math.Max(10,width),0),
   TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix).Height+Ui.Px(2);
 }

 // Karten in Spalten: schmal eine, ab 900 × Skalierung Inhaltsbreite zwei (jede Karte der Reihe nach in die kürzere
 // Spalte), ohne Höchstbreite (Karten wachsen mit der Fensterbreite). Zeilen mit Titel bei y + 10, Erklärung bei y + 31, rechts das
 // Bedienelement senkrecht mittig (Maße wie Wake on LAN, SettingsForm.LayoutRows). Darunter rechts die Knöpfe.
 // Erst anordnen, wenn die Seite im Fenster sitzt (Globale Richtlinien › Selbst angeordnete Bildlauf-Seiten).
 bool arranging;
 void Arrange() {
  if(arranging||!IsHandleCreated||!Visible||ClientSize.Width<Ui.Px(400))return;
  var form=FindForm();
  if(form!=null&&form.WindowState==FormWindowState.Minimized)return;
  arranging=true;
  try {
   SuspendLayout();
   int scrollY=-AutoScrollPosition.Y;
   AutoScrollPosition=Point.Empty;
   int gap=Ui.Px(16);
   // volle Breite bis zur rechten Kante wie Kopf, Karten und Fußzeile der Verbindungsansicht (ab 1.80; 1.79 hielt
   // rechts die Breite einer Bildlaufleiste frei); erscheint die Leiste, wird ClientSize schmaler und OnResize ordnet neu
   int full=ClientSize.Width;
   int columns=full>=Ui.Px(900)?2:1;
   int W=columns==2?(full-gap)/2:full;
   var bottom=new int[columns];
   foreach(var card in cards) {
    cardTitles[card].Location=new Point(Ui.Px(20),Ui.Px(16));
    int ry=Ui.Px(52);
    foreach(var r in rows) {
     if(r.Card!=card)continue;
     int dw=Math.Max(Ui.Px(10),W-Ui.Px(20)-r.Right.Width-Ui.Px(32));
     int dh=Math.Max(Ui.Px(20),TextHeight(r.Desc,dw));
     int h=Math.Max(Ui.Px(64),Ui.Px(31)+dh+Ui.Px(10));
     r.Right.SetBounds(W-Ui.Px(20)-r.Right.Width,ry+(h-r.Right.Height)/2,r.Right.Width,r.Right.Height);
     r.Title.Location=new Point(Ui.Px(20),ry+Ui.Px(10));
     r.Desc.SetBounds(Ui.Px(20),ry+Ui.Px(31),dw,dh);
     ry+=h;
    }
    int c=columns==2&&bottom[1]<bottom[0]?1:0;
    card.SetBounds(c*(W+gap),bottom[c],W,ry+Ui.Px(8));
    bottom[c]+=card.Height+gap;
   }
   int by=Math.Max(bottom[0],bottom[columns-1])-gap+Ui.Px(20);
   int right=columns==2?2*W+gap:W;
   save.Location=new Point(right-save.Width,by);
   cancel.Location=new Point(save.Left-Ui.Px(10)-cancel.Width,by);
   AutoScrollMinSize=new Size(0,by+save.Height+Ui.Px(4));
   AutoScrollPosition=new Point(0,scrollY);
  } finally {ResumeLayout();arranging=false;}
 }
 protected override void OnResize(EventArgs e){base.OnResize(e);Arrange();}
 protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);Arrange();}
 protected override void OnHandleCreated(EventArgs e) {
  base.OnHandleCreated(e);
  Native.DarkScroll(this); // dunkle Bildlaufleiste im dunklen Modus
  Arrange();
  PerformLayout();
 }

 // Beim Anzeigen: Bildlauf nach oben, Fokus auf "Speichern"
 public void Activated() {
  AutoScrollPosition=Point.Empty;
  Arrange();
  save.Focus();
 }

 // Nach einem Wechsel hell/dunkel: Farben, die MainForm.ApplyTheme nicht kennt
 public void ApplyTheme() {
  if(IsHandleCreated)Native.DarkScroll(this);
  Invalidate(true);
 }

 string SelectedLanguage {
  get {
   var item=language.SelectedItem;
   return item!=null&&item.Tag is string?(string)item.Tag:L.AutoSetting;
  }
 }

 // Zustand der Bedienelemente für "ungespeicherte Änderungen"
 string State() {
  return SelectedLanguage+"|"+position.Checked+"|"+check.Checked+"|"+autoInstall.Checked;
 }
 public bool HasChanges{get{return baseline!=null&&State()!=baseline;}}

 // "Abbrechen" bzw. Esc: verwirft ohne Rückfrage und führt zur Verbindungsansicht zurück
 public void Cancel(){if(Back!=null)Back();}

 // "Speichern" bzw. Enter
 public void Save() {
  UpdateSettings.Load();
  L.Language before=L.Current;
  string oldLanguage=UpdateSettings.Language;
  bool oldPosition=UpdateSettings.WindowRememberPosition,oldAuto=UpdateSettings.Auto,oldInstall=UpdateSettings.AutoInstall;
  UpdateSettings.Language=SelectedLanguage;
  UpdateSettings.WindowRememberPosition=position.Checked;
  UpdateSettings.Auto=check.Checked;
  UpdateSettings.AutoInstall=check.Checked&&autoInstall.Checked;
  string problem=UpdateSettings.Save();
  if(problem!=null) {
   // nicht gespeichert: bisherige Werte behalten, damit "Abbrechen" wirklich alles verwirft
   UpdateSettings.Language=oldLanguage;
   UpdateSettings.WindowRememberPosition=oldPosition;
   UpdateSettings.Auto=oldAuto;
   UpdateSettings.AutoInstall=oldInstall;
   if(SaveFailed!=null)SaveFailed(problem);
   return;
  }
  L.Set(UpdateSettings.Language);
  baseline=State();
  if(Saved!=null)Saved();
  if(L.Current!=before) {
   // andere Sprache: das Hauptfenster öffnet sich in der neuen Sprache neu (Verbindungsansicht)
   if(LanguageChanged!=null)LanguageChanged();
   return;
  }
  // gleiche Sprache (z. B. "Automatisch" statt "Deutsch" auf deutschem Windows): zurück zur Verbindungsansicht
  if(Back!=null)Back();
 }
}

}
