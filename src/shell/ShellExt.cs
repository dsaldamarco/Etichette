// Menu del tasto destro "intelligente" per Esplora file: legge le etichette degli elementi
// selezionati e mette la spunta su quelle attive. Clic su un'etichetta spuntata = la toglie.
// Gira dentro Esplora file: ogni errore viene intercettato, le modifiche le fa Etichette.exe.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using ComTypes = System.Runtime.InteropServices.ComTypes;

[assembly: AssemblyVersion("1.2.*")]
[assembly: AssemblyTitle("Etichette - menu tasto destro")]

namespace Etichette
{
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E8-0000-0000-C000-000000000046")]
    public interface IShellExtInit
    {
        [PreserveSig] int Initialize(IntPtr pidlFolder, IntPtr pDataObj, IntPtr hKeyProgID);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214E4-0000-0000-C000-000000000046")]
    public interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint iMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(IntPtr pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uFlags, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [ComVisible(true), Guid("6C3E8F52-9B1D-4E7A-A2C4-E7A1B5D0F914"), ClassInterface(ClassInterfaceType.None)]
    public class ShellMenuHandler : IShellExtInit, IContextMenu
    {
        const int S_OK = 0, E_FAIL = unchecked((int)0x80004005);
        const uint CMF_DEFAULTONLY = 0x1;
        const uint MIIM_STATE = 0x1, MIIM_ID = 0x2, MIIM_SUBMENU = 0x4, MIIM_FTYPE = 0x100, MIIM_STRING = 0x40, MIIM_BITMAP = 0x80;
        const uint MFT_SEPARATOR = 0x800, MFS_CHECKED = 0x8;

        // id comandi: 0..6 colori, 7 rimuovi tutte, 8 apri app, 9 voce principale
        const int CmdClear = 7, CmdOpen = 8, CmdCount = 10;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MENUITEMINFO
        {
            public uint cbSize, fMask, fType, fState, wID;
            public IntPtr hSubMenu, hbmpChecked, hbmpUnchecked, dwItemData;
            public string dwTypeData;
            public uint cch;
            public IntPtr hbmpItem;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct CMINVOKECOMMANDINFO
        {
            public uint cbSize, fMask;
            public IntPtr hwnd, lpVerb, lpParameters, lpDirectory;
            public int nShow;
            public uint dwHotKey;
            public IntPtr hIcon;
        }

        [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool InsertMenuItem(IntPtr hMenu, uint item, bool byPosition, ref MENUITEMINFO mii);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFile(IntPtr hDrop, uint i, StringBuilder file, uint cch);
        [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref ComTypes.STGMEDIUM medium);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
        }

        readonly List<string> paths = new List<string>();
        bool[] allHave = new bool[Palette.Keys.Length];
        bool anyTag;

        static readonly Dictionary<string, IntPtr> bitmaps = new Dictionary<string, IntPtr>();

        public int Initialize(IntPtr pidlFolder, IntPtr pDataObj, IntPtr hKeyProgID)
        {
            try
            {
                paths.Clear();
                if (pDataObj == IntPtr.Zero) return E_FAIL;
                var data = (ComTypes.IDataObject)Marshal.GetObjectForIUnknown(pDataObj);
                var fmt = new ComTypes.FORMATETC
                {
                    cfFormat = 15, // CF_HDROP
                    dwAspect = ComTypes.DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = ComTypes.TYMED.TYMED_HGLOBAL
                };
                ComTypes.STGMEDIUM medium;
                data.GetData(ref fmt, out medium);
                try
                {
                    uint n = DragQueryFile(medium.unionmember, 0xFFFFFFFF, null, 0);
                    for (uint i = 0; i < n; i++)
                    {
                        var sb = new StringBuilder(32768);
                        if (DragQueryFile(medium.unionmember, i, sb, (uint)sb.Capacity) > 0) paths.Add(sb.ToString());
                    }
                }
                finally { ReleaseStgMedium(ref medium); }
                return paths.Count > 0 ? S_OK : E_FAIL;
            }
            catch { return E_FAIL; }
        }

        // Legge le etichette senza bloccare Esplora file: stream sul file, altrimenti l'indice.
        void ReadTags()
        {
            Dictionary<string, List<string>> index = null;
            var counts = new int[Palette.Keys.Length];
            foreach (var raw in paths.Take(500))
            {
                List<string> tags = null;
                string p = raw.Length > 3 ? raw.TrimEnd('\\') : raw;
                try
                {
                    string ads = Ads.Read(p);
                    if (ads != null) tags = Tagger.Parse(ads);
                }
                catch { }
                if (tags == null)
                {
                    if (index == null) index = TagIndex.Load();
                    List<string> t;
                    tags = index.TryGetValue(p, out t) ? t : new List<string>();
                }
                if (tags.Count > 0) anyTag = true;
                foreach (var k in tags) { int i = Palette.IndexOf(k); if (i >= 0) counts[i]++; }
            }
            int total = Math.Min(paths.Count, 500);
            for (int i = 0; i < counts.Length; i++) allHave[i] = counts[i] == total;
        }

        public int QueryContextMenu(IntPtr hMenu, uint iMenu, uint idCmdFirst, uint idCmdLast, uint uFlags)
        {
            try
            {
                if ((uFlags & CMF_DEFAULTONLY) != 0 || paths.Count == 0) return 0;
                if (idCmdLast - idCmdFirst + 1 < CmdCount) return 0;
                ReadTags();

                IntPtr sub = CreatePopupMenu();
                var names = Palette.Names();
                uint pos = 0;
                for (int i = 0; i < Palette.Keys.Length; i++)
                {
                    // etichetta attiva = spunta bianca dentro il pallino (come sul Mac), niente spunta a parte
                    var mii = Item(MIIM_ID | MIIM_STRING | MIIM_BITMAP, idCmdFirst + (uint)i, names[i]);
                    mii.hbmpItem = DotBitmap(Palette.Keys[i], allHave[i]);
                    InsertMenuItem(sub, pos++, true, ref mii);
                }
                var sep = Item(MIIM_FTYPE, 0, null);
                sep.fType = MFT_SEPARATOR;
                InsertMenuItem(sub, pos++, true, ref sep);
                if (anyTag)
                {
                    var clear = Item(MIIM_ID | MIIM_STRING, idCmdFirst + CmdClear, "Rimuovi tutte le etichette");
                    InsertMenuItem(sub, pos++, true, ref clear);
                }
                var open = Item(MIIM_ID | MIIM_STRING, idCmdFirst + CmdOpen, "Apri Etichette…");
                InsertMenuItem(sub, pos++, true, ref open);

                var root = Item(MIIM_ID | MIIM_STRING | MIIM_SUBMENU | MIIM_BITMAP, idCmdFirst + 9, "Etichette");
                root.hSubMenu = sub;
                root.hbmpItem = AppBitmap();
                InsertMenuItem(hMenu, iMenu, true, ref root);
                return CmdCount;
            }
            catch { return 0; }
        }

        static MENUITEMINFO Item(uint mask, uint id, string text)
        {
            var mii = new MENUITEMINFO();
            mii.cbSize = (uint)Marshal.SizeOf(typeof(MENUITEMINFO));
            mii.fMask = mask;
            mii.wID = id;
            mii.dwTypeData = text;
            return mii;
        }

        public int InvokeCommand(IntPtr pici)
        {
            try
            {
                var info = (CMINVOKECOMMANDINFO)Marshal.PtrToStructure(pici, typeof(CMINVOKECOMMANDINFO));
                long verb = info.lpVerb.ToInt64();
                if ((verb >> 16) != 0) return E_FAIL; // comando per nome: non gestito
                int id = (int)(verb & 0xFFFF);
                string exe = Path.Combine(Path.GetDirectoryName(typeof(ShellMenuHandler).Assembly.Location), "Etichette.exe");
                string args;
                if (id < Palette.Keys.Length)
                    args = (allHave[id] ? "--remove " : "--add ") + Palette.Keys[id] + " " + ListFile();
                else if (id == CmdClear) args = "--clear " + ListFile();
                else if (id == CmdOpen) args = "";
                else return E_FAIL;
                Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
                return S_OK;
            }
            catch { return E_FAIL; }
        }

        // Elenco dei percorsi in un file temporaneo: niente limiti di lunghezza della riga di comando.
        string ListFile()
        {
            string f = Path.Combine(Path.GetTempPath(), "etichette-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllLines(f, paths, Encoding.UTF8);
            return "\"@" + f + "\"";
        }

        public int GetCommandString(UIntPtr idCmd, uint uFlags, IntPtr pReserved, IntPtr pszName, uint cchMax)
        {
            return E_FAIL;
        }

        // ---- immagini del menu (bitmap 32 bit premoltiplicate) ----

        static IntPtr DotBitmap(string key, bool check)
        {
            int s = GetSystemMetrics(49); // SM_CXSMICON
            return Cached("dot-" + key + s + check, s, g => DrawDot(g, s, Palette.ColorOf(key), check));
        }

        public static void DrawDot(Graphics g, float s, Color c, bool check)
        {
            float pad = s * 0.06f;
            using (var b = new SolidBrush(c)) g.FillEllipse(b, pad, pad, s - 2 * pad, s - 2 * pad);
            if (!check) return;
            // su giallo la spunta bianca si vede poco: usa il grigio scuro
            bool light = c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 186;
            using (var p = new Pen(light ? Color.FromArgb(60, 60, 60) : Color.White, Math.Max(1.6f, s * 0.13f)))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new[] { new PointF(s * 0.29f, s * 0.52f), new PointF(s * 0.44f, s * 0.67f), new PointF(s * 0.72f, s * 0.35f) });
            }
        }

        // anteprima per i test: --preview
        public static Bitmap Preview(int s)
        {
            var bmp = new Bitmap(s * Palette.Keys.Length + 8 * (Palette.Keys.Length - 1), s * 2 + 8);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.White);
                for (int i = 0; i < Palette.Keys.Length; i++)
                    for (int row = 0; row < 2; row++)
                    {
                        g.TranslateTransform(i * (s + 8), row * (s + 8));
                        DrawDot(g, s, Palette.Colors[i], row == 1);
                        g.ResetTransform();
                    }
            }
            return bmp;
        }

        static IntPtr AppBitmap()
        {
            int s = GetSystemMetrics(49);
            return Cached("app" + s, s, g =>
            {
                using (var bmp = Icons.DrawApp(s)) g.DrawImage(bmp, 0, 0, s, s);
            });
        }

        static IntPtr Cached(string key, int s, Action<Graphics> draw)
        {
            IntPtr h;
            lock (bitmaps)
            {
                if (bitmaps.TryGetValue(key, out h)) return h;
                using (var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.Clear(Color.Transparent);
                        draw(g);
                    }
                    h = ToHBitmap(bmp);
                }
                bitmaps[key] = h;
                return h;
            }
        }

        static IntPtr ToHBitmap(Bitmap bmp)
        {
            var bi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                biWidth = bmp.Width, biHeight = -bmp.Height, biPlanes = 1, biBitCount = 32
            };
            IntPtr bits;
            IntPtr h = CreateDIBSection(IntPtr.Zero, ref bi, 0, out bits, IntPtr.Zero, 0);
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var buf = new byte[bmp.Width * 4];
                for (int y = 0; y < bmp.Height; y++)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, buf, 0, buf.Length);
                    Marshal.Copy(buf, 0, bits + y * bmp.Width * 4, buf.Length);
                }
            }
            finally { bmp.UnlockBits(data); }
            return h;
        }
    }
}
