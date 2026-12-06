// RDP Pilot – RDP-Sitzungen auf den richtigen Monitor lenken
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace RDPilot {

// Einstellungsfenster (ab 1.68): Karten Allgemein (Sprache), Fenster (Fensterposition merken, Standardgröße) und
// Updates (Automatisch prüfen, Automatisch aktualisieren) in der festen Reihenfolge der Globalen Richtlinien
// (Einstellungsseiten › Einheitliche Anordnung, Referenz Wake on LAN 1.113). Jede Zeile: Titel, darunter grau die
// Erklärung, rechts Schalter, Auswahl oder Knopf. Schalter und Auswahl gelten erst mit "Speichern"; "Abbrechen"
// verwirft alles. "Standardgröße › Wiederherstellen" ist eine Aktion und wirkt sofort. Nach dem Speichern bleibt
// das Fenster offen und zeigt kurz "Gespeichert."; ändert sich die Sprache, schließt es sich und das Hauptfenster
// öffnet sich in der neuen Sprache neu (mit wieder offenen Einstellungen).
public class SettingsDialog:Form {
 static SettingsDialog open;

 // Aktion "Standardgröße wiederherstellen" (Hauptfenster) und Rückmeldung nach dem Speichern
 public Action ResetSize;
 public Action Saved;
 bool languageChanged;

 readonly ModernSelect language;
 readonly ToggleSwitch position,check,autoInstall;
 readonly ModernButton save,cancel;
 readonly Label status;
 readonly List<Row> rows=new List<Row>();
 readonly List<Card> cards=new List<Card>();
 readonly Dictionary<Card,Label> cardTitles=new Dictionary<Card,Label>();
 readonly Font titleFont,smallFont;
 string baseline;
 bool closingByButton;
 System.Windows.Forms.Timer statusTimer;

 class Row {
  public Card Card;
  public Label Title,Desc;
  public Control Right;
 }

 // Rückgabe true: Die Sprache wurde umgestellt (das Hauptfenster öffnet sich dann neu in der neuen Sprache)
 public static bool ShowFor(Form owner,Action resetSize,Action saved) {
  if(open!=null){open.Activate();return false;}
  using(var d=new SettingsDialog{ResetSize=resetSize,Saved=saved}) {
   open=d;
   try {d.ShowDialog(owner);}
   finally {open=null;}
   return d.languageChanged;
  }
 }

 // Bei den Demo-Screenshots (Demo.Active) die Vorgaben statt der gespeicherten Einstellungen zeigen
 internal SettingsDialog() {
  bool demo=Demo.Active;
  if(!demo)UpdateSettings.Load();
  Text=Texte.Get(TextId.Settings);
  try {Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);} catch {}
  // Normaler Rahmen wie alle Fenster, feste Größe (Globale Richtlinien › Fensterrahmen)
  FormBorderStyle=FormBorderStyle.Sizable;
  SizeGripStyle=SizeGripStyle.Hide;
  MaximizeBox=false;MinimizeBox=false;
  ShowInTaskbar=false;
  StartPosition=FormStartPosition.CenterParent;
  AutoScaleMode=AutoScaleMode.None;
  BackColor=Ui.Bg;ForeColor=Ui.TextColor;Font=Ui.UiFont;
  titleFont=new Font("Segoe UI Semibold",11.5f);
  smallFont=new Font("Segoe UI",8.75f);

  // ---------- Allgemein ----------
  var general=NewCard(Texte.Get(TextId.CardGeneral));
  language=new ModernSelect{ShowIcon=false,Width=Ui.Px(210),Height=Ui.Px(36),BackColor=Ui.Surface};
  foreach(var value in new[]{UiLanguage.Auto,UiLanguage.DE,UiLanguage.EN})
   language.Items.Add(new ModernSelect.Item{Title=Texte.LanguageChoice(value),Tag=value,Plain=true});
  language.SelectedIndex=demo?0:UpdateSettings.Language==UiLanguage.DE?1:UpdateSettings.Language==UiLanguage.EN?2:0;
  AddRow(general,Texte.Get(TextId.LanguageTitle),Texte.Get(TextId.LanguageHint),language,false);

  // ---------- Fenster ----------
  var window=NewCard(Texte.Get(TextId.CardWindow));
  position=new ToggleSwitch{BackColor=Ui.Surface,Checked=!demo&&UpdateSettings.WindowRememberPosition};
  AddRow(window,Texte.Get(TextId.RememberPosition),Texte.Get(TextId.RememberPositionHint),position,true);
  var reset=new ModernButton(Texte.Get(TextId.RestoreButton),ButtonKind.Secondary,null){Height=Ui.Px(32),Margin=Padding.Empty};
  reset.Click+=(s,e)=>{if(ResetSize!=null)ResetSize();};
  AddRow(window,Texte.Get(TextId.DefaultSize),Texte.Get(TextId.DefaultSizeHint),reset,false);

  // ---------- Updates ----------
  var updates=NewCard(Texte.Get(TextId.Updates));
  check=new ToggleSwitch{BackColor=Ui.Surface,Checked=demo||UpdateSettings.Auto};
  AddRow(updates,Texte.Get(TextId.AutoCheck),Texte.Get(TextId.AutoCheckHint),check,true);
  autoInstall=new ToggleSwitch{BackColor=Ui.Surface,Checked=!demo&&UpdateSettings.Auto&&UpdateSettings.AutoInstall};
  AddRow(updates,Texte.Get(TextId.AutoInstall),Texte.Get(TextId.AutoInstallHint,AppInfo.FullName),autoInstall,true);
  // "Automatisch aktualisieren" nur zusammen mit "Automatisch prüfen" (sonst gesperrt und grau)
  check.CheckedChanged+=(s,e)=>{if(!check.Checked)autoInstall.Checked=false;autoInstall.Enabled=check.Checked;};
  autoInstall.Enabled=check.Checked;

  // ---------- Knöpfe: "Abbrechen" links, "Speichern" ganz rechts, links daneben die Meldung ----------
  cancel=new ModernButton(Texte.Get(TextId.Cancel),ButtonKind.Secondary,null){Margin=Padding.Empty};
  save=new ModernButton(Texte.Get(TextId.Save),ButtonKind.Primary,null){Margin=Padding.Empty};
  cancel.Click+=(s,e)=>{closingByButton=true;Close();};
  save.Click+=(s,e)=>Save();
  status=new Label{ForeColor=Ui.SuccessColor,BackColor=Ui.Bg,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
  Controls.Add(status);Controls.Add(cancel);Controls.Add(save);
  AcceptButton=save;CancelButton=cancel;

  Arrange();
  baseline=State();
  Shown+=(s,e)=>save.Focus();
  Disposed+=(s,e)=>{titleFont.Dispose();smallFont.Dispose();if(statusTimer!=null)statusTimer.Dispose();};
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
  var d=new Label{Text=desc,ForeColor=Ui.Muted,BackColor=Ui.Surface,AutoSize=false,UseMnemonic=false,Font=smallFont};
  // Klick auf den Titel schaltet den Schalter um; gesperrt: Titel grau
  if(toggle) {
   var sw=(ToggleSwitch)right;
   t.Cursor=Cursors.Hand;
   t.Click+=(s,e)=>{if(sw.Enabled)sw.Checked=!sw.Checked;};
  }
  right.EnabledChanged+=(s,e)=>{t.ForeColor=right.Enabled?Ui.TextColor:Ui.Muted;t.Cursor=right.Enabled&&toggle?Cursors.Hand:Cursors.Default;};
  right.AccessibleName=title;
  card.Controls.Add(t);card.Controls.Add(d);card.Controls.Add(right);
  rows.Add(new Row{Card=card,Title=t,Desc=d,Right=right});
 }

 int TextHeight(Label l,int width) {
  if(String.IsNullOrEmpty(l.Text))return 0;
  return TextRenderer.MeasureText(l.Text,l.Font,new Size(Math.Max(10,width),0),
   TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix).Height+Ui.Px(2);
 }

 // Eine Spalte (das Fenster ist schmal): Karten untereinander, Zeilen mit Titel bei y + 10, Erklärung bei y + 31,
 // rechts das Bedienelement senkrecht mittig (Maße wie Wake on LAN, SettingsForm.LayoutRows)
 void Arrange() {
  int pad=Ui.Px(24),gap=Ui.Px(16),W=Ui.Px(560);
  int y=pad;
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
   card.SetBounds(pad,y,W,ry+Ui.Px(8));
   y+=card.Height+gap;
  }
  int by=y-gap+Ui.Px(20);
  save.Location=new Point(pad+W-save.Width,by);
  cancel.Location=new Point(save.Left-Ui.Px(10)-cancel.Width,by);
  status.SetBounds(pad,by,Math.Max(Ui.Px(40),cancel.Left-pad-Ui.Px(12)),save.Height);
  ClientSize=new Size(W+2*pad,by+save.Height+pad);
 }

 UiLanguage SelectedLanguage {
  get {
   var item=language.SelectedItem;
   return item!=null&&item.Tag is UiLanguage?(UiLanguage)item.Tag:UiLanguage.Auto;
  }
 }

 // Zustand der Bedienelemente für "ungespeicherte Änderungen"
 string State() {
  return Texte.LanguageKey(SelectedLanguage)+"|"+position.Checked+"|"+check.Checked+"|"+autoInstall.Checked;
 }
 bool HasChanges{get{return baseline!=null&&State()!=baseline;}}

 void Save() {
  UpdateSettings.Load();
  UiLanguage before=Texte.Language;
  UpdateSettings.Language=SelectedLanguage;
  UpdateSettings.WindowRememberPosition=position.Checked;
  UpdateSettings.Auto=check.Checked;
  UpdateSettings.AutoInstall=check.Checked&&autoInstall.Checked;
  UpdateSettings.Save();
  Texte.Language=UpdateSettings.Language;
  baseline=State();
  if(Saved!=null)Saved();
  if(Texte.Language!=before) {
   // andere Sprache: Fenster schließen, das Hauptfenster öffnet sich in der neuen Sprache neu
   languageChanged=true;
   closingByButton=true;
   Close();
   return;
  }
  // gleiche Sprache (z. B. "Automatisch" statt "Deutsch" auf deutschem Windows): Seite bleibt offen
  status.ForeColor=Ui.SuccessColor;
  status.Text=Texte.Get(TextId.SettingsSaved);
  if(statusTimer!=null)statusTimer.Dispose();
  statusTimer=new System.Windows.Forms.Timer{Interval=6000};
  statusTimer.Tick+=(s,e)=>{statusTimer.Stop();if(!IsDisposed)status.Text="";};
  statusTimer.Start();
 }

 // Rückfrage nur beim Schließen über das X; "Abbrechen" bzw. Esc verwerfen ohne Rückfrage
 protected override void OnFormClosing(FormClosingEventArgs e) {
  if(!closingByButton&&e.CloseReason==CloseReason.UserClosing&&HasChanges) {
   if(MessageBox.Show(this,Texte.Get(TextId.DiscardChanges),AppInfo.FullName,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) {
    e.Cancel=true;
   }
  }
  closingByButton=false;
  base.OnFormClosing(e);
 }

 protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Native.DarkTitle(Handle);}

 // Fensterrahmen nach Globalen Richtlinien: normaler Rahmen, feste Größe
 protected override void OnLoad(EventArgs e) {
  base.OnLoad(e);
  MinimumSize=Size;
  MaximumSize=Size;
 }

 // Keine Größenänderungs-Pfeile am Rand: Randbereiche (HTLEFT..HTBOTTOMRIGHT) als HTCLIENT melden
 const int WM_NCHITTEST=0x0084,HTCLIENT=1,HTLEFT=10,HTBOTTOMRIGHT=17;
 protected override void WndProc(ref Message m) {
  base.WndProc(ref m);
  if(m.Msg==WM_NCHITTEST) {
   int hit=m.Result.ToInt32();
   if(hit>=HTLEFT&&hit<=HTBOTTOMRIGHT)m.Result=(IntPtr)HTCLIENT;
  }
 }
}

}
