// RDP Pilot – RDP-Sitzungen auf den richtigen Monitor lenken
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later
//
// Texte der Oberfläche nach „Sprachen › Texte und weitere Sprachen“ (Referenz KeePass Fluent Theme, L.cs;
// Technik wie Dock Pilot ab 1.103). Die Texte stehen im Code auf Deutsch: L.T("deutscher Text"), mit Platzhaltern
// L.F("… {0} …", wert). Je Sprache eine Tabelle „deutscher Text → Übersetzung“ in einer eigenen Datei L.<Code>.cs
// (partial class L mit einer Methode, die das Wörterbuch liefert); diese Datei enthält nur die Technik.
// Rückfall: Zielsprache → Englisch → deutscher Text. Fehlerprotokoll, Details, Skripte und INI-Schlüssel bleiben
// deutsch. Ausnahmen tragen den deutschen Text als Message (Fehlerprotokoll); L.Message zeigt sie in der
// eingestellten Sprache.
// Bis 1.74 Texte.cs mit TextId/Translation; umgewandelt per Skript (216 Texte, keine Doppelungen).
// Namen nach „Sprachen › Einheitliche Technik in L.cs“ (21.12.2026): Language (Code, Name, Table), AutoSetting, Find,
// Resolve, Set, ParseSetting, Current, German, T, T mit Kontext, K, F, FC, Date, De, Shown, Quote; Tabellen je Sprache
// als Methode En(), Sk(), PtBR() …; gleiche deutsche Texte mit verschiedener Bedeutung über einen Kontext (Schlüssel
// Kontext + U+0004 + Text, wie gettext; Tabelleneintrag { K("Text","Kontext"), "…" }).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace RDPilot {

internal static partial class L {
 // Eine Sprache: Code (z. B. "en", "pt-BR"), Name in der Sprache selbst (für die Auswahl) und Tabelle
 // (null für Deutsch, die Sprache der Texte im Code)
 public sealed class Language {
  public readonly string Code,Name;
  public readonly Dictionary<string,string> Table;
  public Language(string code,string name,Dictionary<string,string> table){Code=code;Name=name;Table=table;}
 }

 // Fester deutscher Text als Platzhalterwert, der in derselben Sprache eingesetzt wird wie der Satz
 // (z. B. "Update" in "{0} abgebrochen …"); für das Fehlerprotokoll deutsch, für die Anzeige übersetzt
 public sealed class Text {
  public readonly string De;
  public Text(string de){De=de;}
  public override string ToString(){return T(De);}
 }
 public static Text Of(string de){return new Text(de);}

 // Wert der Einstellung "Sprache" für "Automatisch" (gespeichert wird sonst der Code)
 public const string AutoSetting="Auto";

 static readonly Dictionary<string,string> en;
 static readonly Language[] languages;
 static volatile Language current;
 static readonly CultureInfo GermanCulture=CultureInfo.GetCultureInfo("de-DE");
 static readonly CultureInfo EnglishCulture=CultureInfo.GetCultureInfo("en-GB");

 static L() {
  en=En();
  // Feste Reihenfolge in der Auswahl: de, en, fr, es, pt-BR, pt-PT, it, ru, pl, sk, nl, zh-Hans, ja, tr –
  // nur die vorhandenen. Eine neue Sprache (L.<Code>.cs) kommt hier an ihren festen Platz.
  languages=new[]{
   new Language("de","Deutsch",null),
   new Language("en","English",en)
  };
  current=languages[0]; // Deutsch, bis Program die Einstellung setzt
 }

 // Alle Sprachen in der festen Reihenfolge (für die Auswahl)
 public static Language[] Languages{get{return (Language[])languages.Clone();}}

 // Aktuelle Sprache der Oberfläche
 public static Language Current{get{return current;}}

 // Die Oberfläche ist deutsch (z. B. für Liesmich.txt und das Datumsformat)
 public static bool German{get{return current.Table==null;}}

 // Unterstützte Sprache zu einem Code oder einer Einstellung, sonst null. Vergleicht den ganzen Code und den Teil vor
 // dem Bindestrich ("en-US" → "en"); bis 1.74 wurde "DE" bzw. "EN" gespeichert. Meldet das System nur "pt", gilt
 // Portugiesisch (Brasilien), solange es nur eine Fassung gibt.
 public static Language Find(string code) {
  if(String.IsNullOrEmpty(code))return null;
  string c=code.Trim().Replace('_','-');
  foreach(var l in languages)if(String.Equals(l.Code,c,StringComparison.OrdinalIgnoreCase))return l;
  int dash=c.IndexOf('-');
  string head=dash>0?c.Substring(0,dash):c;
  foreach(var l in languages)if(String.Equals(l.Code,head,StringComparison.OrdinalIgnoreCase))return l;
  foreach(var l in languages)if(l.Code.StartsWith(head+"-",StringComparison.OrdinalIgnoreCase))return l; // "pt" → "pt-BR"
  return null;
 }

 // Sprache, die "Automatisch" ergibt: die Anzeigesprache von Windows; gibt es sie nicht, Englisch
 public static Language AutoLanguage {
  get {
   Language l=null;
   try {l=Find(Thread.CurrentThread.CurrentUICulture.Name);} catch {}
   return l??Find("en");
  }
 }

 // Sprache zu einer Einstellung: Code einer vorhandenen Sprache, sonst automatisch
 public static Language Resolve(string setting) {
  if(String.Equals((setting??"").Trim(),AutoSetting,StringComparison.OrdinalIgnoreCase))return AutoLanguage;
  return Find(setting)??AutoLanguage;
 }

 // Sprache der Oberfläche festlegen (Code oder "Auto")
 public static void Set(string setting){current=Resolve(setting);}

 // Wert aus der INI und für die INI: Code einer vorhandenen Sprache (auch "DE"/"EN" bis 1.74, gespeichert wird dann
 // "de"/"en"; ältere Versionen lesen beides), sonst "Auto"
 public static string ParseSetting(string value) {
  var l=Find(value);
  return l!=null?l.Code:AutoSetting;
 }

 // Text in der aktuellen Sprache (fehlt er, englisch, sonst deutsch). Auch für feste deutsche Texte aus Gründen und
 // Kurzmeldungen; unbekannte Texte (z. B. Meldungen von Windows) bleiben unverändert.
 public static string T(string de) {
  var cur=current;
  if(de==null||cur.Table==null)return de;
  string s;
  if(cur.Table.TryGetValue(de,out s))return s;
  if(cur.Table!=en&&en.TryGetValue(de,out s))return s;
  return de;
 }

 // Gleicher deutscher Text mit anderer Bedeutung: Kontext trennt nur die Tabelleneinträge und wird nicht angezeigt.
 // Rückfall Zielsprache → Englisch (beide mit Kontext) → deutscher Text
 public static string T(string de,string kontext) {
  var cur=current;
  if(de==null||cur.Table==null)return de;
  string key=K(de,kontext),s;
  if(cur.Table.TryGetValue(key,out s))return s;
  if(cur.Table!=en&&en.TryGetValue(key,out s))return s;
  return de;
 }

 // Tabellenschlüssel für einen Text mit Kontext
 public static string K(string de,string kontext){return kontext+"\u0004"+de;}

 // Deutsch gespeicherter Text (z. B. Kurzmeldung oder Grund) in der Oberflächensprache; unbekannte Texte bleiben
 public static string Shown(string german){return T(german);}

 // Text mit Platzhaltern {0}, {1} … in der aktuellen Sprache
 public static string F(string de,params object[] args){return String.Format(CultureInfo.InvariantCulture,T(de),Values(args,false));}

 // Text mit Kontext und Platzhaltern
 public static string FC(string de,string kontext,params object[] args){return String.Format(CultureInfo.InvariantCulture,T(de,kontext),Values(args,false));}

 // Derselbe Text auf Deutsch (Fehlerprotokoll)
 public static string De(string de,params object[] args){return String.Format(CultureInfo.InvariantCulture,de,Values(args,true));}

 static object[] Values(object[] args,bool german) {
  var list=new object[args!=null?args.Length:0];
  for(int i=0;i<list.Length;i++) {
   var t=args[i] as Text;
   list[i]=t==null?args[i]:german?t.De:T(t.De);
  }
  return list;
 }

 // Ausnahme mit deutschem Text (Message, für das Fehlerprotokoll); L.Message zeigt sie in der eingestellten Sprache
 public static Exception Error(string de,params object[] args){return Mark(new Exception(De(de,args)),de,args);}
 public static System.IO.InvalidDataException DataError(string de,params object[] args) {
  return Mark(new System.IO.InvalidDataException(De(de,args)),de,args);
 }
 static T Mark<T>(T ex,string de,object[] args) where T:Exception {
  ex.Data["L"]=de;
  if(args!=null&&args.Length>0)ex.Data["LArgs"]=args;
  return ex;
 }

 // Meldung einer Ausnahme für die Oberfläche
 public static string Message(Exception ex) {
  if(ex==null)return "";
  try {
   var de=ex.Data["L"] as string;
   if(de!=null)return F(de,(ex.Data["LArgs"] as object[])??new object[0]);
  } catch {}
  return Shown(ex.Message);
 }

 public static string Date(DateTime value) {
  return German?value.ToString("dd.MM.yyyy",GermanCulture):value.ToString("d MMM yyyy",EnglishCulture);
 }

 // Text in Anführungszeichen der Sprache: „x“ bzw. “x”
 public static string Quote(string text) {
  return German?"„"+text+"“":"“"+text+"”";
 }
}

}
