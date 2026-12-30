// RevoScope - Storage page: physical drive health, SMART wear/temps/hours/TBW, proportional partition map, and mounted volumes.
// Strictly read-only on partition tables so it can never risk data loss; delegates destructive edits to Windows Disk Management.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

class PartItem
{
    public string Label, DriveLetter, Kind;
    public long Offset, SizeBytes;
    public long? FreeBytes;
}

class DriveItem
{
    public int Index;
    public string Key, Name, Bus, Media, Firmware, Health, PartitionStyle;
    public long SizeBytes;
    public double? TempC, LifePct, WrittenGb, ReadGb, SparePct;
    public long? PowerOnHours, PowerOnCount;
    public List<PartItem> Parts = new List<PartItem>();
}

class VolItem
{
    public string Letter, Label, Format;
    public long TotalBytes, FreeBytes;
}

class StorageSnap
{
    public List<DriveItem> Drives = new List<DriveItem>();
    public List<VolItem> Volumes = new List<VolItem>();
}

static class StorageInfo
{
    public static string FmtBytes(long b)
    {
        if (b <= 0) return "-";
        if (b >= 1000000000000L) return (b / 1000000000000.0).ToString("0.00") + " TB";
        if (b >= 1000000000L) return (b / 1000000000.0).ToString("0.#") + " GB";
        return Math.Max(1, Math.Round(b / 1000000.0)) + " MB";
    }
    public static string FmtDataGb(double gb)
    {
        if (gb >= 1000.0) return (gb / 1000.0).ToString("0.0") + " TB";
        return Math.Round(gb).ToString("0") + " GB";
    }
    static string Norm(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), @"[^a-z0-9]+", ""); }
    static long ToLong(ManagementBaseObject o, string name) { try { object v = o[name]; return v == null ? 0 : Convert.ToInt64(v); } catch (Exception) { return 0; } }
    static int ToInt(ManagementBaseObject o, string name) { try { object v = o[name]; return v == null ? -1 : Convert.ToInt32(v); } catch (Exception) { return -1; } }

    public static StorageSnap Collect(List<Hw> liveStorage)
    {
        StorageSnap snap = new StorageSnap();
        Dictionary<string, VolItem> volMap = new Dictionary<string, VolItem>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (DriveInfo d in DriveInfo.GetDrives().Where(x => x.IsReady && (x.DriveType == DriveType.Fixed || x.DriveType == DriveType.Removable)))
            {
                string letter = d.Name.Substring(0, 1).ToUpperInvariant();
                VolItem v = new VolItem
                {
                    Letter = letter,
                    Label = (d.VolumeLabel ?? "").Trim(),
                    Format = (d.DriveFormat ?? "").Trim(),
                    TotalBytes = d.TotalSize,
                    FreeBytes = d.TotalFreeSpace
                };
                snap.Volumes.Add(v);
                volMap[letter] = v;
            }
        }
        catch (Exception) { }

        Dictionary<int, int> wmiHealth = new Dictionary<int, int>();
        try
        {
            Dictionary<string, string> busMap = new Dictionary<string, string> { { "3", "ATA" }, { "7", "USB" }, { "8", "RAID" }, { "11", "SATA" }, { "12", "SD" }, { "17", "NVMe" } };
            foreach (ManagementBaseObject d in Specs.Wmi("SELECT DeviceId, FriendlyName, MediaType, BusType, Size, HealthStatus, FirmwareVersion FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
            {
                int idx = ToInt(d, "DeviceId");
                string bus = ""; busMap.TryGetValue(Specs.Str(d, "BusType"), out bus);
                string mt = Specs.Str(d, "MediaType");
                string media = mt == "4" ? "SSD" : mt == "3" ? "HDD" : "";
                string fw = Specs.Str(d, "FirmwareVersion").Trim();
                int hs = ToInt(d, "HealthStatus");
                if (idx >= 0) wmiHealth[idx] = hs;
                snap.Drives.Add(new DriveItem
                {
                    Index = idx,
                    Key = "disk|" + idx + "|" + Specs.Str(d, "FriendlyName"),
                    Name = Specs.Str(d, "FriendlyName").Trim(),
                    Bus = bus ?? "",
                    Media = media,
                    Firmware = fw == "" || fw == "0" ? "-" : fw,
                    Health = hs == 2 ? "Unhealthy" : hs == 1 ? "Warning" : "Healthy",
                    PartitionStyle = "Unknown",
                    SizeBytes = ToLong(d, "Size")
                });
            }
        }
        catch (Exception) { }

        if (snap.Drives.Count == 0)
        {
            try
            {
                foreach (ManagementBaseObject d in Specs.Wmi("SELECT Index, Model, InterfaceType, Size, Status FROM Win32_DiskDrive"))
                {
                    int idx = ToInt(d, "Index");
                    string st = Specs.Str(d, "Status");
                    snap.Drives.Add(new DriveItem
                    {
                        Index = idx,
                        Key = "disk|" + idx + "|" + Specs.Str(d, "Model"),
                        Name = Specs.Str(d, "Model").Trim(),
                        Bus = Specs.Str(d, "InterfaceType").Trim(),
                        Media = "",
                        Firmware = "-",
                        Health = string.Equals(st, "OK", StringComparison.OrdinalIgnoreCase) || st == "" ? "Healthy" : "Warning",
                        PartitionStyle = "Unknown",
                        SizeBytes = ToLong(d, "Size")
                    });
                }
            }
            catch (Exception) { }
        }

        Dictionary<int, DriveItem> byIndex = new Dictionary<int, DriveItem>();
        foreach (DriveItem d in snap.Drives) if (d.Index >= 0 && !byIndex.ContainsKey(d.Index)) byIndex[d.Index] = d;

        try
        {
            foreach (ManagementBaseObject d in Specs.Wmi("SELECT Number, PartitionStyle FROM MSFT_Disk", @"root\Microsoft\Windows\Storage"))
            {
                int idx = ToInt(d, "Number"), ps = ToInt(d, "PartitionStyle");
                DriveItem di;
                if (byIndex.TryGetValue(idx, out di))
                    di.PartitionStyle = ps == 2 ? "GPT" : ps == 1 ? "MBR" : ps == 0 ? "RAW" : "Unknown";
            }
        }
        catch (Exception) { }

        try
        {
            foreach (ManagementBaseObject p in Specs.Wmi("SELECT DiskNumber, DriveLetter, GptType, MbrType, Size, Offset FROM MSFT_Partition", @"root\Microsoft\Windows\Storage"))
            {
                int idx = ToInt(p, "DiskNumber");
                DriveItem di;
                if (!byIndex.TryGetValue(idx, out di)) continue;
                object dlObj = p["DriveLetter"];
                string dl = dlObj == null ? "" : Convert.ToString(dlObj).Trim('\0', ' ');
                if (dl == "\0" || dl == "0") dl = "";
                if (dl.Length == 1 && !char.IsLetter(dl[0])) dl = "";
                string gpt = Specs.Str(p, "GptType").Trim().ToLowerInvariant();
                int mbr = ToInt(p, "MbrType");
                string kind = "Partition";
                if (gpt == "{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}" || mbr == 239) kind = "EFI";
                else if (gpt == "{e3c9e316-0b5c-4db8-817d-f92df00215ae}") kind = "MSR";
                else if (gpt == "{de94bba4-06d1-4d40-a16a-bfd50179d6ac}" || mbr == 39) kind = "Recovery";
                else if (gpt == "{ebd0a0a2-b9e5-4433-87c0-68b6b72699c7}" || mbr == 7 || mbr == 11 || mbr == 12 || mbr == 14) kind = "Basic";
                else if (gpt == "{af9b60a0-1431-4f62-bc68-3311714a69ad}") kind = "Dynamic";
                else if (gpt == "{5808c8aa-7e8f-42e0-85d2-e1e90434cfb3}") kind = "LDM Meta";
                long size = ToLong(p, "Size"), offset = ToLong(p, "Offset");
                VolItem vol = null;
                if (dl != "") volMap.TryGetValue(dl, out vol);
                string label = dl != "" ? (dl + ":" + (vol != null && vol.Label != "" ? " " + vol.Label : "")) : kind;
                di.Parts.Add(new PartItem
                {
                    Label = label,
                    DriveLetter = dl,
                    Kind = kind,
                    Offset = offset,
                    SizeBytes = size,
                    FreeBytes = vol == null ? (long?)null : vol.FreeBytes
                });
            }
            foreach (DriveItem d in snap.Drives) d.Parts = d.Parts.OrderBy(x => x.Offset).ToList();
        }
        catch (Exception) { }

        // Merge live SMART telemetry from RevoScope.Service.exe, consuming each Hw once so identical drives keep distinct readings
        List<Hw> pool = liveStorage == null ? new List<Hw>() : new List<Hw>(liveStorage);
        foreach (DriveItem d in snap.Drives.OrderBy(x => x.Index))
        {
            string dn = Norm(d.Name);
            Hw match = null;
            // First try matching exact trailing index when names agree
            foreach (Hw h in pool)
            {
                Match m = Regex.Match(h.Id ?? "", @"/(\d+)$");
                int hid;
                if (m.Success && int.TryParse(m.Groups[1].Value, out hid) && hid == d.Index && (Norm(h.Name) == dn || Norm(h.Name).Contains(dn) || dn.Contains(Norm(h.Name))))
                {
                    match = h; break;
                }
            }
            if (match == null)
                match = pool.FirstOrDefault(h => { string hn = Norm(h.Name); return hn != "" && dn != "" && (hn == dn || hn.Contains(dn) || dn.Contains(hn)); });
            if (match == null) continue;
            pool.Remove(match);

            double? pctUsed = null;
            foreach (Reading r in match.Readings)
            {
                if (!r.Value.HasValue) continue;
                string lbl = (r.Label ?? "").ToLowerInvariant();
                if (r.Type == "Temperature" && (lbl.Contains("composite") || lbl == "temperature" || d.TempC == null && !lbl.Contains("warning") && !lbl.Contains("critical") && !lbl.Contains("#2")))
                {
                    if (lbl.Contains("composite") || lbl == "temperature" || d.TempC == null) d.TempC = r.Value.Value;
                }
                else if (r.Type == "Level" && (lbl == "life" || lbl.Contains("remaining life"))) d.LifePct = r.Value.Value;
                else if (r.Type == "Level" && lbl.Contains("percentage used")) pctUsed = r.Value.Value;
                else if (r.Type == "Level" && lbl == "available spare") d.SparePct = r.Value.Value;
                else if (r.Type == "Data" && lbl == "data written") d.WrittenGb = r.Value.Value;
                else if (r.Type == "Data" && lbl == "data read") d.ReadGb = r.Value.Value;
                else if (r.Type == "Factor" && lbl == "power on hours") d.PowerOnHours = (long)Math.Round(r.Value.Value);
                else if (r.Type == "Factor" && lbl == "power on count") d.PowerOnCount = (long)Math.Round(r.Value.Value);
            }
            if (d.LifePct == null && pctUsed.HasValue) d.LifePct = Math.Max(0, Math.Min(100, 100.0 - pctUsed.Value));

            int hs; wmiHealth.TryGetValue(d.Index, out hs);
            if (hs == 2 || (d.LifePct.HasValue && d.LifePct.Value <= 10) || (d.SparePct.HasValue && d.SparePct.Value <= 10)) d.Health = "Unhealthy";
            else if (hs == 1 || (d.LifePct.HasValue && d.LifePct.Value <= 25) || (d.TempC.HasValue && d.TempC.Value >= 70)) d.Health = "Warning";
            else d.Health = "Healthy";
        }

        snap.Drives = snap.Drives.OrderBy(x => x.Index).ToList();
        snap.Volumes = snap.Volumes.OrderBy(x => x.Letter, StringComparer.OrdinalIgnoreCase).ToList();
        return snap;
    }

    public static string ToText(StorageSnap s)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("STORAGE & DRIVE HEALTH");
        sb.AppendLine();
        foreach (DriveItem d in s.Drives)
        {
            sb.AppendLine("Disk " + d.Index + ": " + d.Name + "  (" + (d.Bus + " " + d.Media).Trim() + ", " + FmtBytes(d.SizeBytes) + ", " + d.PartitionStyle + ", FW " + d.Firmware + ")");
            sb.AppendLine("  Health: " + d.Health + (d.LifePct.HasValue ? "  |  Life: " + Math.Round(d.LifePct.Value) + "%" : "") + (d.TempC.HasValue ? "  |  Temp: " + Math.Round(d.TempC.Value) + " C" : "") + (d.PowerOnHours.HasValue ? "  |  Power-On: " + d.PowerOnHours.Value.ToString("N0") + " h" : "") + (d.WrittenGb.HasValue ? "  |  Written: " + FmtDataGb(d.WrittenGb.Value) : ""));
        }
        sb.AppendLine();
        sb.AppendLine("VOLUMES");
        foreach (VolItem v in s.Volumes)
        {
            long used = Math.Max(0, v.TotalBytes - v.FreeBytes);
            double pct = v.TotalBytes > 0 ? used * 100.0 / v.TotalBytes : 0;
            sb.AppendLine("  " + v.Letter + ":\\ " + (v.Label != "" ? v.Label + " " : "") + "[" + v.Format + "]  " + FmtBytes(used) + " used / " + FmtBytes(v.FreeBytes) + " free of " + FmtBytes(v.TotalBytes) + " (" + pct.ToString("0") + "%)");
        }
        return sb.ToString().TrimEnd();
    }
}

class PartitionMap : Control
{
    DriveItem drive;
    static readonly Font TitleFont = new Font("Segoe UI Semibold", 9.5f), LabelFont = new Font("Segoe UI Semibold", 8.5f), SmallFont = new Font("Segoe UI", 8f);
    public PartitionMap() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
    public void Put(DriveItem d) { drive = d; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Skin.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int pad = Skin.S(8);
        Rectangle card = new Rectangle(pad, Skin.S(6), Width - 2 * pad, Height - Skin.S(12));
        if (card.Width < 40 || card.Height < 30) return;

        using (GraphicsPath p = Button.Shape(card))
        {
            using (SolidBrush b = new SolidBrush(Skin.Panel)) g.FillPath(b, p);
            using (Pen q = new Pen(Skin.Line, 1f)) g.DrawPath(q, p);
        }

        if (drive == null)
        {
            TextRenderer.DrawText(g, "Pick a drive above to view its partition layout.", SmallFont, new Rectangle(card.X + Skin.S(12), card.Y, card.Width - Skin.S(24), card.Height), Skin.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            return;
        }

        string type = (drive.Bus + " " + drive.Media).Trim();
        string head = "Disk " + drive.Index + " — " + drive.Name + "  (" + drive.PartitionStyle + ", " + StorageInfo.FmtBytes(drive.SizeBytes) + (type != "" ? ", " + type : "") + ")";
        TextRenderer.DrawText(g, head, TitleFont, new Rectangle(card.X + Skin.S(12), card.Y + Skin.S(8), card.Width - Skin.S(24), Skin.S(20)), Skin.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        Rectangle bar = new Rectangle(card.X + Skin.S(12), card.Y + Skin.S(34), card.Width - Skin.S(24), card.Height - Skin.S(46));
        if (drive.Parts.Count == 0)
        {
            using (SolidBrush b = new SolidBrush(Skin.Back)) g.FillRectangle(b, bar);
            using (Pen q = new Pen(Skin.Line, 1f)) g.DrawRectangle(q, bar);
            TextRenderer.DrawText(g, "Pooled, dynamic, or unpartitioned disk — see mounted Volumes below", SmallFont, bar, Skin.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            return;
        }

        List<PartItem> segs = new List<PartItem>(drive.Parts);
        long usedSpan = segs.Sum(x => x.SizeBytes);
        long unalloc = drive.SizeBytes - usedSpan;
        if (unalloc > 100000000L) segs.Add(new PartItem { Label = "Unallocated", Kind = "Unallocated", SizeBytes = unalloc });

        long total = Math.Max(1L, segs.Sum(x => Math.Max(0L, x.SizeBytes)));
        int gap = Skin.S(2), minW = Skin.S(58);
        int availW = Math.Max(segs.Count * minW, bar.Width - gap * (segs.Count - 1));
        int[] ws = new int[segs.Count];
        int assigned = 0;
        for (int i = 0; i < segs.Count; i++)
        {
            int raw = (int)Math.Round(segs[i].SizeBytes / (double)total * availW);
            ws[i] = Math.Max(minW, raw);
            assigned += ws[i];
        }
        // Trim excess from the widest segments so everything stays inside bar.Width
        while (assigned > bar.Width - gap * (segs.Count - 1))
        {
            int maxIdx = 0;
            for (int i = 1; i < ws.Length; i++) if (ws[i] > ws[maxIdx]) maxIdx = i;
            if (ws[maxIdx] <= minW) break;
            ws[maxIdx]--; assigned--;
        }

        int cx = bar.X;
        for (int i = 0; i < segs.Count; i++)
        {
            PartItem pt = segs[i];
            int w = i == segs.Count - 1 ? Math.Max(12, bar.Right - cx) : ws[i];
            Rectangle r = new Rectangle(cx, bar.Y, w, bar.Height);
            bool isVol = pt.DriveLetter != "" && pt.FreeBytes.HasValue;
            using (SolidBrush b = new SolidBrush(Skin.Back)) g.FillRectangle(b, r);
            if (isVol && pt.SizeBytes > 0)
            {
                double pctUsed = Math.Max(0, Math.Min(1.0, (pt.SizeBytes - pt.FreeBytes.Value) / (double)pt.SizeBytes));
                int fw = (int)Math.Round(r.Width * pctUsed);
                if (fw > 0) using (SolidBrush fb = new SolidBrush(Color.FromArgb(65, Skin.Accent))) g.FillRectangle(fb, r.X, r.Y, fw, r.Height);
            }
            using (Pen q = new Pen(isVol ? Skin.Accent : Skin.Line, 1f)) g.DrawRectangle(q, r);

            if (r.Width >= Skin.S(76))
            {
                Rectangle topR = new Rectangle(r.X + 3, r.Y + Skin.S(5), r.Width - 6, r.Height / 2 - Skin.S(3));
                Rectangle botR = new Rectangle(r.X + 3, r.Y + r.Height / 2, r.Width - 6, r.Height / 2 - Skin.S(4));
                TextRenderer.DrawText(g, pt.Label, LabelFont, topR, isVol ? Skin.Text : Skin.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, StorageInfo.FmtBytes(pt.SizeBytes), SmallFont, botR, Skin.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(g, pt.Kind, SmallFont, new Rectangle(r.X + 2, r.Y, r.Width - 4, r.Height), Skin.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            cx += w + gap;
        }
    }
}

partial class Form1
{
    readonly Panel storagePanel = new Panel(), storVolBar = new Panel();
    readonly Grid storGrid = new Grid(), volGrid = new Grid();
    readonly PartitionMap storMap = new PartitionMap();
    readonly Label storVolTitle = new Label();
    readonly Button storRefresh = new Button(), storDiskMgmt = new Button(), storOptimize = new Button(), storCleanup = new Button(), storCopy = new Button();
    readonly ContextMenuStrip storMenu = new ContextMenuStrip(), volMenu = new ContextMenuStrip();
    StorageSnap storData;
    string storPicked, volPicked;
    bool storBusy;

    void BuildStorage()
    {
        storRefresh.Text = "Refresh"; storDiskMgmt.Text = "Disk Management"; storOptimize.Text = "Optimize Drives"; storCleanup.Text = "Disk Cleanup"; storCopy.Text = "Copy";
        foreach (Button b in new[] { storRefresh, storDiskMgmt, storOptimize, storCleanup, storCopy }) { b.AutoSize = true; Flat(b); b.Visible = false; }
        storRefresh.Click += delegate { LoadStorage(); };
        storDiskMgmt.Click += delegate { try { Process.Start("diskmgmt.msc"); } catch (Exception) { } };
        storOptimize.Click += delegate { try { Process.Start("dfrgui.exe"); } catch (Exception) { } };
        storCleanup.Click += delegate { SetView(14); };
        storCopy.Click += delegate
        {
            if (storData == null) return;
            try { Clipboard.SetText(StorageInfo.ToText(storData)); storCopy.Text = "Copied"; } catch (Exception) { }
        };

        Sheet(storGrid, "Physical drives", new[] { "Drive", "Type", "Size", "Health", "Life", "Temp", "Power-On", "Written", "Firmware" }, new[] { 24, 11, 9, 10, 8, 8, 11, 9, 10 }, delegate(int i) { }, delegate(string k) { storPicked = k; UpdateStorSelection(); }, storMenu);
        storMenu.Items.Add("Open Disk Management", null, delegate { try { Process.Start("diskmgmt.msc"); } catch (Exception) { } });
        storMenu.Items.Add("Copy Drive Report", null, delegate { if (storData != null) try { Clipboard.SetText(StorageInfo.ToText(storData)); } catch (Exception) { } });
        Dress(storMenu);

        Sheet(volGrid, "Mounted volumes", new[] { "Volume", "Format", "Used", "Free", "Total", "Usage" }, new[] { 22, 10, 14, 14, 12, 28 }, delegate(int i) { }, delegate(string k) { volPicked = k; ShowStorage(); }, volMenu);
        volGrid.CellDoubleClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0 && !string.IsNullOrEmpty(volPicked)) try { Process.Start(volPicked + ":\\"); } catch (Exception) { } };
        volMenu.Items.Add("Open in Explorer", null, delegate { if (!string.IsNullOrEmpty(volPicked)) try { Process.Start(volPicked + ":\\"); } catch (Exception) { } });
        volMenu.Items.Add("Disk Cleanup", null, delegate { SetView(14); });
        Dress(volMenu);

        storVolTitle.Text = "Volumes"; storVolTitle.Font = new Font("Segoe UI Semibold", 10f); storVolTitle.ForeColor = Skin.Text; storVolTitle.BackColor = Skin.Back; storVolTitle.AutoSize = true; storVolTitle.Location = new Point(Skin.S(8), Skin.S(7));
        storVolBar.Dock = DockStyle.Top; storVolBar.Height = Skin.S(32); storVolBar.BackColor = Skin.Back; storVolBar.Controls.Add(storVolTitle);

        storMap.Dock = DockStyle.Top; storMap.Height = Skin.S(98);

        Panel topPanel = new Panel { Dock = DockStyle.Top, Height = Skin.S(172), BackColor = Skin.Back };
        storGrid.Dock = DockStyle.Fill; storGrid.Visible = true; topPanel.Controls.Add(storGrid);
        volGrid.Dock = DockStyle.Fill; volGrid.Visible = true;

        storagePanel.Dock = DockStyle.Fill; storagePanel.Visible = false; storagePanel.BackColor = Skin.Back;
        storagePanel.Controls.Add(volGrid);
        storagePanel.Controls.Add(storVolBar);
        storagePanel.Controls.Add(storMap);
        storagePanel.Controls.Add(topPanel);
        Inset(storGrid); Inset(volGrid);
    }

    void StorageView(int v)
    {
        bool on = v == 27;
        storagePanel.Visible = storRefresh.Visible = storDiskMgmt.Visible = storOptimize.Visible = storCleanup.Visible = storCopy.Visible = on;
        storCopy.Text = "Copy";
        if (on) LoadStorage();
    }

    void LoadStorage()
    {
        if (storBusy) return;
        storBusy = true;
        List<Hw> live = snap == null ? new List<Hw>() : snap.Hardware.Where(h => h.Type == "Storage").ToList();
        ThreadPool.QueueUserWorkItem(delegate
        {
            StorageSnap s = StorageInfo.Collect(live);
            try { BeginInvoke((Action)delegate { storBusy = false; storData = s; if (storPicked == null || !s.Drives.Any(d => d.Key == storPicked)) storPicked = s.Drives.Count > 0 ? s.Drives[0].Key : null; ShowStorage(); }); }
            catch (InvalidOperationException) { storBusy = false; }
        });
    }

    void UpdateStorSelection()
    {
        if (storData == null) return;
        DriveItem sel = storData.Drives.FirstOrDefault(d => d.Key == storPicked) ?? storData.Drives.FirstOrDefault();
        storMap.Put(sel);
        ShowStorage();
    }

    void ShowStorage()
    {
        if (storData == null) return;
        Fill(storGrid,
            storData.Drives.Select(d => d.Key).ToList(),
            storData.Drives.Select(d => new[]
            {
                d.Name,
                (d.Bus + " " + d.Media).Trim() == "" ? "-" : (d.Bus + " " + d.Media).Trim(),
                StorageInfo.FmtBytes(d.SizeBytes),
                d.Health,
                d.LifePct.HasValue ? Math.Round(d.LifePct.Value) + " %" : "-",
                d.TempC.HasValue ? Math.Round(d.TempC.Value) + " \u00B0C" : "-",
                d.PowerOnHours.HasValue ? d.PowerOnHours.Value.ToString("N0") + " h" : "-",
                d.WrittenGb.HasValue ? StorageInfo.FmtDataGb(d.WrittenGb.Value) : "-",
                d.Firmware
            }).ToList(),
            storData.Drives.Select(d => d.Health != "Healthy").ToList(),
            storData.Drives.Select(d => "Disk " + d.Index + ": " + d.Name + "\nStyle: " + d.PartitionStyle + (d.PowerOnCount.HasValue ? "\nPower-On Count: " + d.PowerOnCount.Value.ToString("N0") : "") + (d.ReadGb.HasValue ? "\nData Read: " + StorageInfo.FmtDataGb(d.ReadGb.Value) : "") + (d.SparePct.HasValue ? "\nAvailable Spare: " + Math.Round(d.SparePct.Value) + " %" : "")).ToArray(),
            -1, storPicked);

        DriveItem sel = storData.Drives.FirstOrDefault(d => d.Key == storPicked) ?? storData.Drives.FirstOrDefault();
        storMap.Put(sel);

        Fill(volGrid,
            storData.Volumes.Select(v => v.Letter).ToList(),
            storData.Volumes.Select(v =>
            {
                long used = Math.Max(0, v.TotalBytes - v.FreeBytes);
                double pct = v.TotalBytes > 0 ? used * 100.0 / v.TotalBytes : 0;
                int bars = Math.Max(0, Math.Min(16, (int)Math.Round(pct / 100.0 * 16)));
                string gauge = new string('\u2588', bars) + new string('\u2591', 16 - bars) + "  " + pct.ToString("0") + " %";
                return new[]
                {
                    v.Letter + ":\\" + (v.Label != "" ? "  " + v.Label : ""),
                    v.Format == "" ? "-" : v.Format,
                    StorageInfo.FmtBytes(used),
                    StorageInfo.FmtBytes(v.FreeBytes),
                    StorageInfo.FmtBytes(v.TotalBytes),
                    gauge
                };
            }).ToList(),
            storData.Volumes.Select(v => v.TotalBytes > 0 && v.FreeBytes < v.TotalBytes * 0.08).ToList(),
            storData.Volumes.Select(v => v.Letter + ":\\ — double-click to open in File Explorer").ToArray(),
            -1, volPicked);
    }
}
