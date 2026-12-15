// Etichette - etichette colorate per file e cartelle, stile macOS Finder.
// Logica: archiviazione etichette (NTFS alternate data stream + indice), icone cartelle colorate,
// generazione icone e integrazione nel menu contestuale di Esplora file.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Etichette
{
    static class Palette
    {
        public static readonly string[] Keys = { "rosso", "arancione", "giallo", "verde", "blu", "viola", "grigio" };
        static readonly string[] DefaultNames = { "Rosso", "Arancione", "Giallo", "Verde", "Blu", "Viola", "Grigio" };
        public static readonly Color[] Colors = {
            Hex("#FF453A"), Hex("#FF9F0A"), Hex("#FFCC00"), Hex("#30C04F"),
            Hex("#0A84FF"), Hex("#BF5AF2"), Hex("#8E8E93") };

        static Color Hex(string h) { return ColorTranslator.FromHtml(h); }
        public static int IndexOf(string key) { return Array.IndexOf(Keys, key); }
        public static Color ColorOf(string key) { int i = IndexOf(key); return i < 0 ? Color.Gray : Colors[i]; }

        static string NamesFile { get { return Path.Combine(App.DataDir, "nomi.txt"); } }

        public static string[] Names()
        {
            var names = (string[])DefaultNames.Clone();
            try
            {
                if (File.Exists(NamesFile))
                    foreach (var line in File.ReadAllLines(NamesFile, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        int i = IndexOf(line.Substring(0, eq).Trim());
                        string v = line.Substring(eq + 1).Trim();
                        if (i >= 0 && v.Length > 0) names[i] = v;
                    }
            }
            catch { }
            return names;
        }

        public static string NameOf(string key) { int i = IndexOf(key); return i < 0 ? key : Names()[i]; }

        public static void Rename(string key, string name)
        {
            var names = Names();
            int i = IndexOf(key);
            if (i < 0) return;
            names[i] = string.IsNullOrWhiteSpace(name) ? DefaultNames[i] : name.Trim();
            var lines = new List<string>();
            for (int j = 0; j < Keys.Length; j++) lines.Add(Keys[j] + "=" + names[j]);
            Directory.CreateDirectory(App.DataDir);
            File.WriteAllLines(NamesFile, lines, Encoding.UTF8);
        }
    }

    static class App
    {
        public static string DataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Etichette"); }
        }

        static readonly Mutex mutex = new Mutex(false, @"Local\Etichette.Lock");

        sealed class Releaser : IDisposable
        {
            public void Dispose() { mutex.ReleaseMutex(); }
        }

        // Serializza le modifiche: con selezione multipla Esplora file avvia un processo per elemento.
        public static IDisposable Lock()
        {
            try { mutex.WaitOne(15000); }
            catch (AbandonedMutexException) { }
            return new Releaser();
        }

        public static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.AppendAllText(Path.Combine(DataDir, "errori.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public static string Norm(string path)
        {
            string p = Path.GetFullPath(path.Trim().Trim('"'));
            if (p.Length > 3) p = p.TrimEnd('\\');
            return p;
        }
    }

    static class Native
    {
        [DllImport("shell32.dll")]
        public static extern void SHChangeNotify(int eventId, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string item1, IntPtr item2);

        public const int SHCNE_UPDATEDIR = 0x1000, SHCNE_UPDATEITEM = 0x2000, SHCNE_ASSOCCHANGED = 0x08000000;
        public const uint SHCNF_PATHW = 0x0005, SHCNF_FLUSHNOWAIT = 0x3000, SHCNF_FLUSH = 0x1000;

        public static void Refresh(string path)
        {
            try
            {
                SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSH, path, IntPtr.Zero);
                string parent = Path.GetDirectoryName(path);
                if (parent != null) SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSH, parent, IntPtr.Zero);
            }
            catch { }
        }
    }

    // Etichette salvate in un alternate data stream NTFS: viaggiano col file quando lo sposti o rinomini.
    static class Ads
    {
        public const string Stream = "Etichette.Tags";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool DeleteFileW(string name);

        const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        const uint SHARE_ALL = 7, OPEN_EXISTING = 3, CREATE_ALWAYS = 2;

        static string StreamPath(string path)
        {
            string p = path;
            if (p.Length > 240 && !p.StartsWith(@"\\?\"))
                p = p.StartsWith(@"\\") ? @"\\?\UNC\" + p.Substring(2) : @"\\?\" + p;
            return p + ":" + Stream;
        }

        public static string Read(string path)
        {
            using (var h = CreateFileW(StreamPath(path), GENERIC_READ, SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                using (var fs = new FileStream(h, FileAccess.Read))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                    return sr.ReadToEnd();
            }
        }

        // content == null elimina lo stream. Preserva data di modifica e attributo sola lettura.
        public static void Write(string path, string content)
        {
            bool isDir = Directory.Exists(path);
            var attr = File.GetAttributes(path);
            // anche le cartelle colorate hanno "sola lettura", che impedirebbe di cancellare lo stream
            bool ro = (attr & FileAttributes.ReadOnly) != 0;
            DateTime mtime = isDir ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path);
            if (ro) File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
            try
            {
                if (content == null && !DeleteFileW(StreamPath(path)) && Marshal.GetLastWin32Error() != 2 /* non esiste */)
                    content = "";   // se non si riesce a cancellarlo, lo svuota: vuoto = nessuna etichetta
                if (content != null)
                {
                    using (var h = CreateFileW(StreamPath(path), GENERIC_WRITE, 0, IntPtr.Zero, CREATE_ALWAYS, 0, IntPtr.Zero))
                    {
                        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                        var bytes = Encoding.UTF8.GetBytes(content);
                        using (var fs = new FileStream(h, FileAccess.Write)) fs.Write(bytes, 0, bytes.Length);
                    }
                }
                try
                {
                    if (isDir) Directory.SetLastWriteTimeUtc(path, mtime);
                    else File.SetLastWriteTimeUtc(path, mtime);
                }
                catch { }
            }
            finally
            {
                if (ro) File.SetAttributes(path, attr);
            }
        }
    }

    // Indice locale di tutti gli elementi etichettati (per la finestra e per i dischi non NTFS).
    static class TagIndex
    {
        static string FilePath { get { return Path.Combine(App.DataDir, "indice.tsv"); } }

        public static Dictionary<string, List<string>> Load()
        {
            var d = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(FilePath)) return d;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    var tags = Tagger.Parse(line.Substring(tab + 1));
                    if (tags.Count > 0) d[line.Substring(0, tab)] = tags;
                }
            }
            catch { }
            return d;
        }

        public static void Save(Dictionary<string, List<string>> d)
        {
            Directory.CreateDirectory(App.DataDir);
            var lines = d.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                         .Select(kv => kv.Key + "\t" + string.Join(",", kv.Value));
            string tmp = FilePath + ".tmp";
            File.WriteAllLines(tmp, lines, Encoding.UTF8);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
    }

    static class Tagger
    {
        public static List<string> Parse(string s)
        {
            var list = new List<string>();
            if (s == null) return list;
            foreach (var part in s.Split(new[] { ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string k = part.Trim().ToLowerInvariant();
                if (Palette.IndexOf(k) >= 0 && !list.Contains(k)) list.Add(k);
            }
            return list;
        }

        // Da chiamare dentro App.Lock().
        public static List<string> Get(string path, Dictionary<string, List<string>> index)
        {
            string ads = null;
            try { ads = Ads.Read(path); } catch { }
            if (ads != null) return Parse(ads);
            List<string> t;
            return index.TryGetValue(path, out t) ? new List<string>(t) : new List<string>();
        }

        public static List<string> Get(string path)
        {
            path = App.Norm(path);
            using (App.Lock()) return Get(path, TagIndex.Load());
        }

        static void Apply(IEnumerable<string> paths, Func<List<string>, List<string>> change)
        {
            using (App.Lock())
            {
                var index = TagIndex.Load();
                foreach (var raw in paths)
                {
                    string path = App.Norm(raw);
                    bool isDir = Directory.Exists(path);
                    if (!isDir && !File.Exists(path)) continue;
                    var before = Get(path, index);
                    var after = change(new List<string>(before));
                    try { Ads.Write(path, after.Count == 0 ? null : string.Join(",", after)); }
                    catch { /* disco senza stream NTFS (FAT, alcune reti): resta solo l'indice */ }
                    if (after.Count == 0) index.Remove(path); else index[path] = after;
                    if (isDir)
                    {
                        var color = after.Count == 0 ? null : after;
                        try { FolderIcon.Apply(path, color); }
                        catch
                        {
                            // desktop.ini a volte e' occupato da Esplora file per un attimo: riprova
                            Thread.Sleep(400);
                            try { FolderIcon.Apply(path, color); }
                            catch (Exception ex) { App.Log("Colore cartella non applicato a " + path + ": " + ex.Message); }
                        }
                    }
                    else Native.Refresh(path);
                }
                TagIndex.Save(index);
            }
        }

        public static void Add(IEnumerable<string> paths, string key)
        {
            Apply(paths, t => { t.Remove(key); t.Add(key); return t; });
        }

        public static void Remove(IEnumerable<string> paths, string key)
        {
            Apply(paths, t => { t.Remove(key); return t; });
        }

        public static void Toggle(IEnumerable<string> paths, string key)
        {
            Apply(paths, t => { if (!t.Remove(key)) t.Add(key); return t; });
        }

        public static void Clear(IEnumerable<string> paths)
        {
            Apply(paths, t => new List<string>());
        }

        // Rilegge l'indice: toglie elementi spariti, riallinea con gli stream sui file.
        public static Dictionary<string, List<string>> Refresh()
        {
            using (App.Lock())
            {
                var index = TagIndex.Load();
                var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                bool changed = false;
                foreach (var kv in index)
                {
                    if (!File.Exists(kv.Key) && !Directory.Exists(kv.Key)) { changed = true; continue; }
                    var tags = Get(kv.Key, index);
                    if (tags.Count == 0) { changed = true; continue; }
                    if (!tags.SequenceEqual(kv.Value)) changed = true;
                    result[kv.Key] = tags;
                }
                if (changed) TagIndex.Save(result);
                return result;
            }
        }

        // Cerca etichette nei file di una cartella (es. dopo averli spostati o copiati da un altro PC).
        public static int Scan(string root, Action<int, string> progress, Func<bool> cancelled)
        {
            var found = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<string>();
            stack.Push(App.Norm(root));
            int visited = 0;
            while (stack.Count > 0 && !cancelled())
            {
                string dir = stack.Pop();
                Check(dir, found);
                IEnumerable<string> entries;
                try { entries = Directory.EnumerateFileSystemEntries(dir).ToList(); }
                catch { continue; }
                foreach (var e in entries)
                {
                    FileAttributes a;
                    try { a = File.GetAttributes(e); } catch { continue; }
                    if ((a & FileAttributes.ReparsePoint) != 0) continue;
                    if ((a & FileAttributes.Directory) != 0) stack.Push(e);
                    else Check(e, found);
                    if (++visited % 500 == 0) progress(visited, dir);
                }
            }
            using (App.Lock())
            {
                var index = TagIndex.Load();
                foreach (var kv in found) index[kv.Key] = kv.Value;
                TagIndex.Save(index);
            }
            return found.Count;
        }

        static void Check(string path, Dictionary<string, List<string>> found)
        {
            try
            {
                var tags = Parse(Ads.Read(path));
                if (tags.Count > 0) found[path] = tags;
            }
            catch { }
        }
    }

    // Cartelle colorate tramite desktop.ini (IconResource). Lo stato originale e' salvato
    // in una sezione [Etichette] dello stesso desktop.ini, cosi' segue la cartella se la sposti.
    static class FolderIcon
    {
        const string Shell = ".ShellClassInfo", Own = "Etichette";

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFOLDERCUSTOMSETTINGS
        {
            public uint dwSize, dwMask; public IntPtr pvid;
            public string pszWebViewTemplate; public uint cchWebViewTemplate; public string pszWebViewTemplateVersion;
            public string pszInfoTip; public uint cchInfoTip; public IntPtr pclsid; public uint dwFlags;
            public string pszIconFile; public uint cchIconFile; public int iIconIndex;
            public string pszLogo; public uint cchLogo;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetSetFolderCustomSettings(ref SHFOLDERCUSTOMSETTINGS s, string path, uint mode);

        // Scrivere desktop.ini non basta: Esplora file tiene in cache l'icona della cartella.
        // Questa funzione di Windows imposta l'icona e avvisa Esplora file di ridisegnarla.
        static void ShellSetIcon(string dir, string iconResource)
        {
            var s = new SHFOLDERCUSTOMSETTINGS();
            s.dwSize = (uint)Marshal.SizeOf(typeof(SHFOLDERCUSTOMSETTINGS));
            s.dwMask = 0x10; // FCSM_ICONFILE
            if (!string.IsNullOrEmpty(iconResource))
            {
                int comma = iconResource.LastIndexOf(',');
                int index = 0;
                if (comma > 0 && int.TryParse(iconResource.Substring(comma + 1).Trim(), out index))
                    iconResource = iconResource.Substring(0, comma);
                s.pszIconFile = iconResource.Trim();
                s.iIconIndex = index;
            }
            try { SHGetSetFolderCustomSettings(ref s, dir, 2 /* FCS_FORCEWRITE */); } catch { }
        }

        // tags == null: toglie il colore e ripristina la cartella com'era.
        public static void Apply(string dir, List<string> tags)
        {
            string key = tags == null || tags.Count == 0 ? null : "x";
            string ini = Path.Combine(dir, "desktop.ini");
            var lines = File.Exists(ini) ? ReadLines(ini) : new List<string>();
            bool ours = FindSection(lines, Own) >= 0;
            DateTime mtime = Directory.GetLastWriteTimeUtc(dir);

            if (key == null)
            {
                if (!ours) return;
                string existed = GetKey(lines, Own, "Esisteva"), ro = GetKey(lines, Own, "SolaLettura"), orig = GetKey(lines, Own, "IconaOriginale");
                ShellSetIcon(dir, orig);
                lines = File.Exists(ini) ? ReadLines(ini) : new List<string>();
                RemoveSection(lines, Own);
                if (!string.IsNullOrEmpty(orig)) SetKey(lines, Shell, "IconResource", orig);
                else RemoveKey(lines, Shell, "IconResource");
                bool meaningful = lines.Any(l => { var t = l.Trim(); return t.Length > 0 && !t.StartsWith(";") && !t.Equals("[" + Shell + "]", StringComparison.OrdinalIgnoreCase); });
                if (existed == "0" && !meaningful)
                {
                    if (File.Exists(ini))
                    {
                        File.SetAttributes(ini, FileAttributes.Normal);
                        File.Delete(ini);
                    }
                }
                else WriteLines(ini, lines);
                if (ro == "0")
                {
                    var a = File.GetAttributes(dir);
                    File.SetAttributes(dir, a & ~FileAttributes.ReadOnly);
                }
            }
            else
            {
                if (!ours)
                {
                    bool existed = File.Exists(ini);
                    bool ro = (File.GetAttributes(dir) & FileAttributes.ReadOnly) != 0;
                    string orig = GetKey(lines, Shell, "IconResource") ?? "";
                    SetKey(lines, Own, "Esisteva", existed ? "1" : "0");
                    SetKey(lines, Own, "SolaLettura", ro ? "1" : "0");
                    SetKey(lines, Own, "IconaOriginale", orig);
                }
                SetKey(lines, Shell, "IconResource", Icons.Folder(tags) + ",0");
                WriteLines(ini, lines);
                // Esplora file legge desktop.ini solo se la cartella ha l'attributo sola lettura o sistema.
                File.SetAttributes(dir, File.GetAttributes(dir) | FileAttributes.ReadOnly);
                ShellSetIcon(dir, Icons.Folder(tags) + ",0");
            }
            try { Directory.SetLastWriteTimeUtc(dir, mtime); } catch { }
            Native.Refresh(dir);
        }

        static List<string> ReadLines(string path)
        {
            var bytes = File.ReadAllBytes(path);
            Encoding enc = Encoding.Default;
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) enc = Encoding.Unicode;
            else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) enc = Encoding.UTF8;
            string text = enc.GetString(bytes).TrimStart('\uFEFF');
            return text.Replace("\r\n", "\n").Split('\n').ToList();
        }

        static void WriteLines(string path, List<string> lines)
        {
            while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
            File.WriteAllText(path, string.Join("\r\n", lines) + "\r\n", Encoding.Unicode);
            File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.System);
        }

        static int FindSection(List<string> lines, string name)
        {
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].Trim().Equals("[" + name + "]", StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        static int SectionEnd(List<string> lines, int start)
        {
            int i = start + 1;
            while (i < lines.Count && !lines[i].TrimStart().StartsWith("[")) i++;
            return i;
        }

        static int FindKey(List<string> lines, string section, string key)
        {
            int s = FindSection(lines, section);
            if (s < 0) return -1;
            int end = SectionEnd(lines, s);
            for (int i = s + 1; i < end; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq > 0 && lines[i].Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        static string GetKey(List<string> lines, string section, string key)
        {
            int i = FindKey(lines, section, key);
            return i < 0 ? null : lines[i].Substring(lines[i].IndexOf('=') + 1).Trim();
        }

        static void SetKey(List<string> lines, string section, string key, string value)
        {
            int i = FindKey(lines, section, key);
            if (i >= 0) { lines[i] = key + "=" + value; return; }
            int s = FindSection(lines, section);
            if (s < 0)
            {
                while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                lines.Add("[" + section + "]");
                s = lines.Count - 1;
            }
            lines.Insert(SectionEnd(lines, s), key + "=" + value);
        }

        static void RemoveKey(List<string> lines, string section, string key)
        {
            int i = FindKey(lines, section, key);
            if (i >= 0) lines.RemoveAt(i);
        }

        static void RemoveSection(List<string> lines, string section)
        {
            int s = FindSection(lines, section);
            if (s < 0) return;
            lines.RemoveRange(s, SectionEnd(lines, s) - s);
        }
    }

    // Icone generate al volo: cartelle colorate, pallini per il menu, icona dell'app.
    static class Icons
    {
        static string Dir { get { return Path.Combine(App.DataDir, "icone"); } }
        const int Version = 2;

        // Cartella del colore dell'ultima etichetta, con i pallini di tutte le etichette nell'angolo (come sul Mac).
        public static string Folder(List<string> tags)
        {
            EnsureAll();
            string file = Path.Combine(Dir, "cartella-v" + Version + "-" + string.Join("-", tags) + ".ico");
            if (!File.Exists(file))
            {
                var colors = tags.Select(Palette.ColorOf).ToArray();
                string tmp = file + ".tmp";
                SaveIco(tmp, s => DrawTaggedFolder(s, colors), new[] { 16, 20, 24, 32, 40, 48, 64, 96, 256 });
                try { File.Move(tmp, file); } catch { File.Delete(tmp); }   // un altro processo l'ha gia' creata
            }
            return file;
        }

        public static Bitmap DrawTaggedFolder(int s, Color[] colors)
        {
            var bmp = DrawFolder(s, colors[colors.Length - 1]);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(s / 256f, s / 256f);
                // pallini piu' grandi sulle icone piccole, altrimenti non si vedono
                float d = s <= 20 ? 120 : s <= 32 ? 96 : s <= 48 ? 84 : 72;
                float step = d * 0.55f, ring = s <= 32 ? 22 : 14;
                float right = 252, bottom = 252;
                int n = colors.Length;
                for (int i = 0; i < n; i++)
                {
                    float x = right - d - (n - 1 - i) * step, y = bottom - d;
                    var r = new RectangleF(x, y, d, d);
                    using (var w = new SolidBrush(Color.White)) g.FillEllipse(w, RectangleF.Inflate(r, ring / 2, ring / 2));
                    using (var b = new SolidBrush(colors[i])) g.FillEllipse(b, r);
                }
            }
            return bmp;
        }
        public static string Dot(string key) { EnsureAll(); return Path.Combine(Dir, "etichetta-" + key + ".ico"); }
        public static string AppIcon { get { EnsureAll(); return Path.Combine(Dir, "app.ico"); } }

        public static void EnsureAll()
        {
            string stamp = Path.Combine(Dir, "versione-" + Version);
            if (File.Exists(stamp)) return;
            Directory.CreateDirectory(Dir);
            foreach (var key in Palette.Keys)
            {
                var c = Palette.ColorOf(key);
                SaveIco(Path.Combine(Dir, "cartella-" + key + ".ico"), s => DrawFolder(s, c), new[] { 16, 20, 24, 32, 40, 48, 64, 96, 256 });
                SaveIco(Path.Combine(Dir, "etichetta-" + key + ".ico"), s => DrawDot(s, c), new[] { 16, 20, 24, 32, 48 });
            }
            SaveIco(Path.Combine(Dir, "app.ico"), DrawApp, new[] { 16, 20, 24, 32, 48, 64, 256 });
            File.WriteAllText(stamp, "");
        }

        public static Color Blend(Color a, Color b, float t)
        {
            return Color.FromArgb(255, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static Bitmap Canvas(int s, out Graphics g)
        {
            var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
            g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.ScaleTransform(s / 256f, s / 256f);
            return bmp;
        }

        public static Bitmap DrawFolder(int s, Color c)
        {
            Graphics g;
            var bmp = Canvas(s, out g);
            using (g)
            {
                var back = Blend(c, Color.Black, 0.22f);
                using (var b = new SolidBrush(back))
                {
                    using (var tab = Round(new RectangleF(16, 34, 100, 48), 16)) g.FillPath(b, tab);
                    using (var body = Round(new RectangleF(16, 52, 224, 172), 20)) g.FillPath(b, body);
                }
                var front = new RectangleF(16, 84, 224, 140);
                using (var path = Round(front, 20))
                using (var lg = new LinearGradientBrush(front, Blend(c, Color.White, 0.28f), c, 90f))
                    g.FillPath(lg, path);
                using (var hl = new Pen(Color.FromArgb(110, 255, 255, 255), 5))
                    g.DrawLine(hl, 34, 88, 222, 88);
            }
            return bmp;
        }

        public static Bitmap DrawDot(int s, Color c)
        {
            Graphics g;
            var bmp = Canvas(s, out g);
            using (g)
            {
                var r = new RectangleF(40, 40, 176, 176);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
                using (var p = new Pen(Blend(c, Color.Black, 0.25f), 12)) g.DrawEllipse(p, r);
            }
            return bmp;
        }

        public static Bitmap DrawApp(int s)
        {
            Graphics g;
            var bmp = Canvas(s, out g);
            using (g)
            {
                var cols = new[] { Palette.Colors[0], Palette.Colors[2], Palette.Colors[4] };
                float[] xs = { 20, 70, 120 };
                for (int i = 0; i < 3; i++)
                {
                    var r = new RectangleF(xs[i], 62, 116, 116);
                    using (var w = new SolidBrush(Color.White)) g.FillEllipse(w, RectangleF.Inflate(r, 10, 10));
                    using (var b = new SolidBrush(cols[i])) g.FillEllipse(b, r);
                }
            }
            return bmp;
        }

        public static void SaveIco(string path, Func<int, Bitmap> draw, int[] sizes)
        {
            var pngs = new List<byte[]>();
            foreach (var s in sizes)
                using (var bmp = draw(s))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    pngs.Add(ms.ToArray());
                }
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
        }
    }

    // Voce "Etichette" nel menu del tasto destro (per l'utente corrente, nessun permesso admin).
    // Preferisce il menu "intelligente" (Etichette.Shell*.dll) che mette la spunta sulle etichette attive;
    // se la dll manca usa un menu fisso che aggiunge/toglie.
    static class ShellMenu
    {
        public const string Clsid = "{6C3E8F52-9B1D-4E7A-A2C4-E7A1B5D0F914}";
        static readonly string[] StaticRoots = { @"Software\Classes\*\shell\Etichette", @"Software\Classes\Directory\shell\Etichette" };
        static readonly string[] HandlerKeys = {
            @"Software\Classes\*\shellex\ContextMenuHandlers\Etichette",
            @"Software\Classes\Directory\shellex\ContextMenuHandlers\Etichette" };

        public static bool Installed
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(HandlerKeys[0])) if (k != null) return true;
                using (var k = Registry.CurrentUser.OpenSubKey(StaticRoots[0])) return k != null;
            }
        }

        // La dll piu' recente accanto all'eseguibile (ogni aggiornamento usa un nome nuovo,
        // perche' Esplora file tiene bloccata quella che ha gia' caricato).
        public static string FindDll(string dir)
        {
            return Directory.GetFiles(dir, "Etichette.Shell*.dll")
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }

        public static void Install()
        {
            Uninstall();
            // senza installazione usa il menu fisso: la dll appena scaricata verrebbe bloccata da Windows
            string dll = Installer.RunningInstalled ? FindDll(Path.GetDirectoryName(Application.ExecutablePath)) : null;
            if (dll != null) InstallHandler(dll);
            else InstallStatic();
            Native.SHChangeNotify(Native.SHCNE_ASSOCCHANGED, 0, null, IntPtr.Zero);
        }

        static void InstallHandler(string dll)
        {
            var name = System.Reflection.AssemblyName.GetAssemblyName(dll);
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\CLSID\" + Clsid))
            {
                k.SetValue("", "Etichette");
                using (var s = k.CreateSubKey("InprocServer32"))
                {
                    s.SetValue("", "mscoree.dll");
                    s.SetValue("ThreadingModel", "Apartment");
                    s.SetValue("Class", "Etichette.ShellMenuHandler");
                    s.SetValue("Assembly", name.FullName);
                    s.SetValue("RuntimeVersion", "v4.0.30319");
                    s.SetValue("CodeBase", new Uri(dll).AbsoluteUri);
                }
            }
            foreach (var h in HandlerKeys)
                using (var k = Registry.CurrentUser.CreateSubKey(h)) k.SetValue("", Clsid);
        }

        static void InstallStatic()
        {
            string exe = Application.ExecutablePath;
            var names = Palette.Names();
            foreach (var root in StaticRoots)
            {
                using (var k = Registry.CurrentUser.CreateSubKey(root))
                {
                    k.SetValue("MUIVerb", "Etichette");
                    k.SetValue("Icon", Icons.AppIcon);
                    k.SetValue("SubCommands", "");
                }
                for (int i = 0; i < Palette.Keys.Length; i++)
                {
                    string key = Palette.Keys[i];
                    Verb(root + @"\shell\" + (i + 1).ToString("00") + key, names[i], Icons.Dot(key),
                         Q(exe) + " --toggle " + key + " \"%1\"", false);
                }
                Verb(root + @"\shell\90rimuovi", "Rimuovi etichette", null, Q(exe) + " --clear \"%1\"", true);
                Verb(root + @"\shell\99apri", "Apri Etichette…", Icons.AppIcon, Q(exe), true);
            }
        }

        static string Q(string s) { return "\"" + s + "\""; }

        static void Verb(string path, string label, string icon, string command, bool separatorBefore)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(path))
            {
                k.SetValue("MUIVerb", label);
                if (icon != null) k.SetValue("Icon", icon);
                if (separatorBefore) k.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord);
                using (var c = k.CreateSubKey("command")) c.SetValue("", command);
            }
        }

        public static void Uninstall()
        {
            foreach (var root in StaticRoots) Registry.CurrentUser.DeleteSubKeyTree(root, false);
            foreach (var h in HandlerKeys) Registry.CurrentUser.DeleteSubKeyTree(h, false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\" + Clsid, false);
            Native.SHChangeNotify(Native.SHCNE_ASSOCCHANGED, 0, null, IntPtr.Zero);
        }
    }
}
