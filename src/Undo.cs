// RevoScope - a list of everything changed through RevoScope, and a way back.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class Change { public string When { get; set; } public string Kind { get; set; } public string Id { get; set; } public string Name { get; set; } public string What { get; set; } public string Old { get; set; } public bool Undone { get; set; } public string More { get; set; } public string Key { get { return When + "|" + Id; } } }   // Old: how to put it back, null when that isn't possible

static class Changes
{
    public static List<Change> All = new List<Change>(); static bool loaded;
    static string FileName { get { return Path.Combine(Path.GetDirectoryName(Session.Folder), "Changes.json"); } }
    public static void Load() { if (loaded) return; loaded = true; try { if (File.Exists(FileName)) All = new JavaScriptSerializer { MaxJsonLength = 20000000 }.Deserialize<List<Change>>(File.ReadAllText(FileName)) ?? All; All.RemoveAll(c => c == null || c.When == null || c.Name == null); } catch (Exception) { try { File.Copy(FileName, FileName + ".damaged", true); } catch (Exception) { } } }
    public static void Save() { if (Form1.TestMode != 0) return; try { Directory.CreateDirectory(Path.GetDirectoryName(FileName)); string t = FileName + ".new"; File.WriteAllText(t, new JavaScriptSerializer { MaxJsonLength = 20000000 }.Serialize(All), Encoding.UTF8); if (File.Exists(FileName)) File.Replace(t, FileName, null); else File.Move(t, FileName); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    public static void Add(string kind, string id, string name, string what, string old) { Load(); All.Insert(0, new Change { When = DateTime.Now.ToString("s") + "." + DateTime.Now.Millisecond.ToString("000"), Kind = kind, Id = id, Name = name, What = what, Old = old }); if (All.Count > 1000) All.RemoveRange(1000, All.Count - 1000); Save(); }
}

partial class Form1
{
    readonly Grid undoGrid = new Grid(); readonly Button undoButton = new Button(), pointButton = new Button(), restoreButton = new Button(); readonly System.Windows.Forms.Label undoNote = new System.Windows.Forms.Label(); readonly ContextMenuStrip undoMenu = new ContextMenuStrip(); string undoPicked;
    void BuildUndo()
    {
        Sheet(undoGrid, "Changes made with RevoScope", new[] { "When", "Kind", "Name", "Change", "Undo" }, new[] { 16, 12, 30, 28, 14 }, delegate(int i) { }, delegate(string k) { undoPicked = k; ShowUndo(); }, undoMenu); undoMenu.Items.Add("Undo", null, delegate { UndoPicked(); }); undoMenu.Items.Add("Find Leftovers", null, delegate { Change c = Changes.All.FirstOrDefault(x => x.Key == undoPicked); if (c != null) LookAgain(c); }); Dress(undoMenu); undoMenu.Opening += delegate { Change c = Changes.All.FirstOrDefault(x => x.Key == undoPicked); undoMenu.Items[0].Visible = c != null && c.Old != null; undoMenu.Items[1].Visible = c != null && c.Kind == "Uninstall"; };
        undoButton.Text = "Undo"; pointButton.Text = "Create Restore Point"; restoreButton.Text = "Windows System Restore"; foreach (Button b in new[] { undoButton, pointButton, restoreButton }) { b.AutoSize = true; Flat(b); b.Visible = false; } undoNote.AutoSize = true; undoNote.Visible = false; undoNote.Margin = new Padding(Skin.S(10), Skin.S(10), 0, 0);
        undoButton.Click += delegate { UndoPicked(); }; pointButton.Click += delegate { if (running != null) { RunJob(); return; } jobPicked = "point"; SetView(15); RunJob(); }; restoreButton.Click += delegate { try { Process.Start(Path.Combine(Environment.SystemDirectory, "rstrui.exe")); } catch (Exception) { } };
    }
    void UndoView(int v) { undoGrid.Visible = undoButton.Visible = pointButton.Visible = restoreButton.Visible = undoNote.Visible = v == 18; if (v == 18) { Changes.Load(); ShowUndo(); } }
    void Note(string kind, string id, string name, string what, string old) { Changes.Add(kind, id, name, what, old); if (view == 18) ShowUndo(); }
    static bool Can(Change c) { return c.Old != null && !c.Undone; }
    void ShowUndo()
    {
        List<Change> l = Changes.All; DateTime t; Fill(undoGrid, l.Select(c => c.Key).ToList(), l.Select(c => new[] { DateTime.TryParse(c.When, out t) ? t.ToString("g") : c.When, c.Kind, c.Name, c.What, c.Undone ? "Undone" : c.Old == null ? "Not possible" : "Possible" }).ToList(), l.Select(c => !Can(c)).ToList(), l.Select(c => c.Name + ": " + c.What).ToArray(), -1, undoPicked);
        Change p = l.FirstOrDefault(c => c.Key == undoPicked); undoButton.ForeColor = p != null && Can(p) && !changing ? Skin.Text : Skin.Muted; undoNote.ForeColor = Skin.Muted; undoNote.Text = l.Count == 0 ? "Nothing changed yet. Changes you make from now on show up here" : "";
    }
    void UndoPicked()
    {
        if (changing) return; Change c = Changes.All.FirstOrDefault(x => x.Key == undoPicked); if (c == null) { Message("Undo Changes", "Pick a change first", "Click a change in the list, then Undo."); return; } if (c.Undone) { Message("Undo Changes", "Already undone", c.Name + " is back to how it was."); return; } if (c.Old == null) { Message("Undo Changes", c.Kind == "Stale Entry" ? "It's in the Recycle Bin" : "This can't be undone here", c.Kind == "Stale Entry" ? "Restore it from there if you want it back." : c.Kind == "Uninstall" ? "Install the app again to get it back. To look for what it left behind, right-click it and choose Find Leftovers." : "Windows System Restore may help if you made a restore point before it."); return; }
        bool later = Changes.All.TakeWhile(x => x != c).Any(x => x.Kind == c.Kind && x.Id == c.Id && !x.Undone); using (AskDialog d = new AskDialog("Undo Changes", "Undo " + c.Name + "?", (c.Kind == "Leftovers" ? "Puts the registry keys back from the copy RevoScope kept. Folders are in the Recycle Bin, restore them from there." : "Puts it back to how it was before: " + c.What + ".") + (later ? " You changed it again later, and that change is replaced too." : ""), "Undo")) if (d.ShowDialog(this) != DialogResult.Yes) return;
        Action done = delegate { c.Undone = true; Changes.Save(); if (view == 18) ShowUndo(); }; string bad = c.Name + " wasn't changed back"; int rc; string[] p = (c.Id ?? "").Split(new[] { '|' }, 3);
        try
        {
            switch (c.Kind)
            {
                case "Tweak": if (c.Id == "hags") { Admin("Undo Changes", "--tweak hags " + (c.Old == "2" ? "on" : c.Old == "1" ? "off" : "default"), bad, done); return; } rc = Tweaks.Restore(c.Id, c.Old); if (rc == 0 && view == 16) LoadTweaks(); break;
                case "App Graphics": rc = AppGpu.Restore(c.Id, c.Old); if (rc == 0 && view == 16) LoadTweaks(); break;
                case "Power Plan": rc = Plans.Use(new Guid(c.Old)); break;
                case "Startup App": if (p.Length < 3) { rc = 87; break; } if (p[0] == "M") { Admin("Undo Changes", "--startup " + p[1] + " " + (c.Old == "on" ? "on" : "off") + " \"" + p[2] + "\"", bad, done); return; } rc = Boots.Set(false, p[1], p[2], c.Old == "on"); break;
                case "Service": Admin("Undo Changes", "--service " + c.Old + " \"" + c.Id + "\"", bad, done); return;
                case "Cores": UndoCores(c, bad, done); return;
                case "Cool and Quiet": if (Radeon.Card == null) { rc = 2; break; } try { Radeon.Card.Put(c.Old); rc = 0; } catch (Exception) { rc = 31; } break;
                case "FPS Limit": Admin("Undo Changes", Rtss.Line(c.Id, c.Old), bad, delegate { done(); ShowLimits(); }); return;
                case "Sound": rc = SoundUndo(c); break; case "Display": rc = MonUndo(c); break; case "Mouse": rc = MouseUndo(c); break; case "Keyboard": rc = KeyboardUndo(c); break; case "Wall": rc = UndoWall(c); break; case "Leftovers": rc = Leftovers.PutBack(c.Old); break; case "Stale Entry": rc = Stale.PutBack(c.Old); if (rc == 2) { Message("Undo Changes", bad, "The saved copy isn't there anymore. Copies of old drivers are kept for 30 days."); return; } break;
                default: rc = 87; break;
            }
        }
        catch (Win32Exception e) { rc = e.NativeErrorCode; } catch (Exception e) { Message("Undo Changes", bad, e.Message); return; }
        if (rc == 0) done(); else Message("Undo Changes", bad, rc == 1223 ? "Windows wasn't given permission, so nothing was changed." : new Win32Exception(rc).Message);
    }
    static string Verb(Svc s) { return s.Startup == "Automatic" ? "auto" : s.Startup == "Automatic (Delayed)" ? "delayed" : s.Startup == "Manual" ? "manual" : s.Startup == "Disabled" ? "disabled" : null; }
    void NoteSvc(Svc s, string verb, string startup, string old)
    {
        if (verb == "restart") return; bool run = verb == "start" || verb == "stop"; string now = verb == "auto" ? "Automatic" : verb == "delayed" ? "Automatic (Delayed)" : verb == "manual" ? "Manual" : "Disabled"; Note("Service", s.Name, s.Title, run ? verb == "start" ? "Started" : "Stopped" : startup + " to " + now, run ? verb == "start" ? "stop" : "start" : old);
    }
}
