using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Etichette
{
    class MainForm : Form
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon; public int iIcon; public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);

        static readonly Color SideBack = Color.FromArgb(243, 243, 245);
        static readonly Color Muted = Color.FromArgb(110, 110, 118);

        readonly float sc;
        readonly ListBox side = new ListBox();
        readonly ListView list = new ListView();
        readonly ToolStrip bar = new ToolStrip();
        readonly ToolStripTextBox search = new ToolStripTextBox();
        readonly ToolStripButton menuButton = new ToolStripButton();
        readonly ToolStripStatusLabel status = new ToolStripStatusLabel();
        readonly ImageList images = new ImageList();
        readonly Dictionary<string, int> iconCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> typeCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, List<string>> items = new Dictionary<string, List<string>>();
        bool scanning;

        int S(float v) { return (int)Math.Round(v * sc); }

        readonly NotifyIcon tray = new NotifyIcon();
        bool startHidden, exiting;

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden)
            {
                startHidden = false;
                if (!IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        public void ShowWindow()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            Reload();
        }

        void BuildTray()
        {
            tray.Icon = Icon;
            tray.Text = "Etichette";
            var m = new ContextMenuStrip();
            m.Items.Add(new ToolStripMenuItem("Apri Etichette", null, (s, e) => ShowWindow()) { Font = new Font(m.Font, FontStyle.Bold) });
            var startup = new ToolStripMenuItem("Avvia con Windows") { Checked = Installer.StartsWithWindows };
            startup.Click += (s, e) =>
            {
                Installer.SetStartup(!Installer.StartsWithWindows, null);
                startup.Checked = Installer.StartsWithWindows;
            };
            m.Items.Add(startup);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Esci", null, (s, e) => { exiting = true; tray.Visible = false; Application.Exit(); });
            tray.ContextMenuStrip = m;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
            tray.Visible = true;

            // chiudere o ridurre a icona la finestra la nasconde vicino all'orologio
            FormClosing += (s, e) =>
            {
                bool systemClose = e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing;
                if (!exiting && !systemClose) { e.Cancel = true; Hide(); }
            };
            Resize += (s, e) => { if (WindowState == FormWindowState.Minimized) Hide(); };
            FormClosed += (s, e) => tray.Visible = false;
            SingleInstance.Listen(() => BeginInvoke((Action)ShowWindow));
        }

        public MainForm(bool hidden)
        {
            startHidden = hidden;
            using (var g = CreateGraphics()) sc = g.DpiX / 96f;
            Text = "Etichette";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Color.White;
            Size = new Size(S(1000), S(640));
            MinimumSize = new Size(S(640), S(400));
            StartPosition = FormStartPosition.CenterScreen;
            using (var bmp = Icons.DrawApp(S(32))) Icon = Icon.FromHandle(bmp.GetHicon());
            KeyPreview = true;

            BuildList();
            BuildSide();
            BuildBar();
            var strip = new StatusStrip { SizingGrip = false, BackColor = SideBack };
            strip.Items.Add(status);
            Controls.Add(strip);

            BuildTray();
            Shown += (s, e) => Reload();
            Activated += (s, e) => Reload();
            KeyDown += OnKey;
        }

        // ---------- costruzione interfaccia ----------

        void BuildList()
        {
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.BorderStyle = BorderStyle.None;
            list.HeaderStyle = ColumnHeaderStyle.Clickable;
            list.OwnerDraw = true;
            list.AllowDrop = true;
            images.ColorDepth = ColorDepth.Depth32Bit;
            images.ImageSize = SystemInformation.SmallIconSize;
            list.SmallImageList = images;
            list.Columns.Add("Nome", S(300));
            list.Columns.Add("Etichette", S(190));
            list.Columns.Add("Tipo", S(150));
            list.Columns.Add("Posizione", S(400));
            list.DrawColumnHeader += (s, e) => e.DrawDefault = true;
            list.DrawItem += (s, e) => { };
            list.DrawSubItem += DrawSubItem;
            list.ItemActivate += (s, e) => OpenSelected();
            list.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right && list.SelectedItems.Count > 0) ItemMenu().Show(list, e.Location); };
            list.DragEnter += DragEnterFiles;
            list.DragDrop += (s, e) => DropFiles(e, side.SelectedIndex > 0 ? Palette.Keys[side.SelectedIndex - 1] : null);
            list.ItemDrag += (s, e) =>
            {
                var paths = Selected().ToArray();
                if (paths.Length > 0) list.DoDragDrop(new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy | DragDropEffects.Link);
            };
            list.HandleCreated += (s, e) => SetWindowTheme(list.Handle, "Explorer", null);
            Controls.Add(list);
        }

        void BuildSide()
        {
            var panel = new Panel { Dock = DockStyle.Left, Width = S(220), BackColor = SideBack, Padding = new Padding(S(8), 0, S(8), 0) };
            side.Dock = DockStyle.Fill;
            side.BorderStyle = BorderStyle.None;
            side.BackColor = SideBack;
            side.DrawMode = DrawMode.OwnerDrawFixed;
            side.ItemHeight = S(32);
            side.IntegralHeight = false;
            side.AllowDrop = true;
            side.Items.Add("all");
            foreach (var k in Palette.Keys) side.Items.Add(k);
            side.SelectedIndex = 0;
            side.DrawItem += DrawSide;
            side.SelectedIndexChanged += (s, e) => Populate();
            side.MouseUp += (s, e) =>
            {
                int i = side.IndexFromPoint(e.Location);
                if (e.Button != MouseButtons.Right || i <= 0) return;
                side.SelectedIndex = i;
                var m = new ContextMenuStrip();
                m.Items.Add("Rinomina etichetta…", null, (a, b) => RenameColor(Palette.Keys[i - 1]));
                m.Show(side, e.Location);
            };
            side.DragEnter += DragEnterFiles;
            side.DragOver += (s, e) =>
            {
                int i = side.IndexFromPoint(side.PointToClient(new Point(e.X, e.Y)));
                e.Effect = i > 0 ? DragDropEffects.Link : DragDropEffects.None;
                if (i > 0 && side.SelectedIndex != i) side.SelectedIndex = i;
            };
            side.DragDrop += (s, e) =>
            {
                int i = side.IndexFromPoint(side.PointToClient(new Point(e.X, e.Y)));
                if (i > 0) DropFiles(e, Palette.Keys[i - 1]);
            };
            var title = new Label
            {
                Text = "ETICHETTE", Dock = DockStyle.Top, Height = S(40), ForeColor = Muted,
                Font = new Font("Segoe UI Semibold", 8f), TextAlign = ContentAlignment.BottomLeft,
                Padding = new Padding(S(8), 0, 0, S(6))
            };
            panel.Controls.Add(side);
            panel.Controls.Add(title);
            Controls.Add(panel);
        }

        void BuildBar()
        {
            bar.GripStyle = ToolStripGripStyle.Hidden;
            bar.RenderMode = ToolStripRenderMode.System;
            bar.BackColor = Color.White;
            bar.Padding = new Padding(S(8), S(6), S(8), S(6));
            bar.ImageScalingSize = new Size(S(16), S(16));

            var tag = new ToolStripDropDownButton("Etichetta file…");
            tag.ToolTipText = "Scegli dei file o una cartella e assegna un'etichetta";
            for (int i = 0; i < Palette.Keys.Length; i++)
            {
                string key = Palette.Keys[i];
                tag.DropDownItems.Add(Palette.NameOf(key), DotImage(key), (s, e) => PickAndTag(key));
            }
            bar.Items.Add(tag);
            bar.Items.Add(new ToolStripButton("Cerca etichette in una cartella…", null, (s, e) => ScanFolder())
            {
                ToolTipText = "Ritrova le etichette di file spostati o copiati da un altro PC"
            });
            bar.Items.Add(new ToolStripSeparator());
            menuButton.Click += (s, e) => ToggleShellMenu();
            bar.Items.Add(menuButton);
            UpdateMenuButton();

            search.Alignment = ToolStripItemAlignment.Right;
            search.AutoSize = false;
            search.Width = S(220);
            search.BorderStyle = BorderStyle.FixedSingle;
            search.TextChanged += (s, e) => Populate();
            search.TextBox.HandleCreated += (s, e) => SendMessage(search.TextBox.Handle, 0x1501, (IntPtr)1, "Cerca per nome…");
            bar.Items.Add(search);
            Controls.Add(bar);
        }

        Bitmap DotImage(string key)
        {
            int s = S(16);
            var bmp = new Bitmap(s, s);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(Palette.ColorOf(key))) g.FillEllipse(b, S(2), S(2), s - S(4) - 1, s - S(4) - 1);
            }
            return bmp;
        }

        // ---------- dati ----------

        void Reload()
        {
            if (scanning) return;
            try { items = Tagger.Refresh(); }
            catch (Exception ex) { status.Text = "Errore: " + ex.Message; }
            Populate();
        }

        void Populate()
        {
            var keep = new HashSet<string>(Selected(), StringComparer.OrdinalIgnoreCase);
            string filter = search.Text.Trim();
            string color = side.SelectedIndex > 0 ? Palette.Keys[side.SelectedIndex - 1] : null;
            var rows = items
                .Where(kv => color == null || kv.Value.Contains(color))
                .Where(kv => filter.Length == 0 || DisplayName(kv.Key).IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .OrderBy(kv => DisplayName(kv.Key), StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            list.BeginUpdate();
            list.Items.Clear();
            foreach (var kv in rows)
            {
                var it = new ListViewItem(DisplayName(kv.Key), IconFor(kv.Key)) { Tag = kv.Key };
                it.SubItems.Add(string.Join(", ", kv.Value.Select(Palette.NameOf)));
                it.SubItems.Add(TypeFor(kv.Key));
                it.SubItems.Add(Path.GetDirectoryName(kv.Key) ?? kv.Key);
                it.Selected = keep.Contains(kv.Key);
                list.Items.Add(it);
            }
            list.EndUpdate();
            side.Invalidate();

            string where = color == null ? "con etichetta" : "con etichetta " + Palette.NameOf(color);
            status.Text = rows.Count == 1 ? "1 elemento " + where : rows.Count + " elementi " + where;
            if (items.Count == 0)
                status.Text = "Nessun elemento: trascina qui file o cartelle, oppure usa il tasto destro in Esplora file.";
        }

        static string DisplayName(string path)
        {
            string n = Path.GetFileName(path);
            return string.IsNullOrEmpty(n) ? path : n;
        }

        IEnumerable<string> Selected()
        {
            return list.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag);
        }

        int IconFor(string path)
        {
            bool isDir = Directory.Exists(path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            bool perFile = isDir || ext == ".exe" || ext == ".lnk" || ext == ".ico" || ext == ".url";
            string key = perFile ? path : ext;
            int idx;
            if (iconCache.TryGetValue(key, out idx)) return idx;
            var info = new SHFILEINFO();
            SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), 0x100 | 0x1 | 0x400);
            idx = -1;
            if (info.hIcon != IntPtr.Zero)
            {
                using (var ico = Icon.FromHandle(info.hIcon)) images.Images.Add(ico.ToBitmap());
                DestroyIcon(info.hIcon);
                idx = images.Images.Count - 1;
            }
            iconCache[key] = idx;
            typeCache[key] = info.szTypeName ?? "";
            return idx;
        }

        string TypeFor(string path)
        {
            string t;
            if (typeCache.TryGetValue(path, out t) && t.Length > 0) return t;
            if (typeCache.TryGetValue(Path.GetExtension(path).ToLowerInvariant(), out t) && t.Length > 0) return t;
            return Directory.Exists(path) ? "Cartella di file" : Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        }

        // ---------- disegno ----------

        void DrawSide(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new SolidBrush(SideBack)) g.FillRectangle(bg, e.Bounds);
            var r = new Rectangle(e.Bounds.X, e.Bounds.Y + S(2), e.Bounds.Width - 1, e.Bounds.Height - S(4));
            if ((e.State & DrawItemState.Selected) != 0)
                using (var p = Icons.Round(r, S(6)))
                using (var b = new SolidBrush(Color.FromArgb(222, 222, 228))) g.FillPath(b, p);

            int d = S(12), cx = r.X + S(10), cy = r.Y + (r.Height - d) / 2;
            string label; int count;
            if (e.Index == 0)
            {
                label = "Tutti gli elementi";
                count = items.Count;
                for (int i = 2; i >= 0; i--)
                    DrawDot(g, new Rectangle(cx + i * S(4), cy, d, d), Palette.Colors[new[] { 0, 2, 4 }[i]]);
            }
            else
            {
                string key = Palette.Keys[e.Index - 1];
                label = Palette.NameOf(key);
                count = items.Values.Count(t => t.Contains(key));
                DrawDot(g, new Rectangle(cx, cy, d, d), Palette.ColorOf(key));
            }
            var textRect = new Rectangle(cx + S(26), r.Y, r.Width - S(70), r.Height);
            TextRenderer.DrawText(g, label, Font, textRect, Color.FromArgb(30, 30, 34),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            if (count > 0)
                TextRenderer.DrawText(g, count.ToString(), Font, new Rectangle(r.Right - S(44), r.Y, S(36), r.Height), Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        void DrawDot(Graphics g, Rectangle r, Color c)
        {
            using (var w = new SolidBrush(Color.White)) g.FillEllipse(w, Rectangle.Inflate(r, S(1.5f), S(1.5f)));
            using (var b = new SolidBrush(c)) g.FillEllipse(b, r);
        }

        void DrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            if (e.ColumnIndex != 1) { e.DrawDefault = true; return; }
            var g = e.Graphics;
            bool sel = e.Item.Selected;
            if (sel)
                using (var b = new SolidBrush(list.Focused ? Color.FromArgb(204, 232, 255) : Color.FromArgb(217, 217, 217))) g.FillRectangle(b, e.Bounds);
            else
                using (var b = new SolidBrush(list.BackColor)) g.FillRectangle(b, e.Bounds);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            List<string> tags;
            if (!items.TryGetValue((string)e.Item.Tag, out tags)) return;
            int d = S(11), x = e.Bounds.X + S(6), y = e.Bounds.Y + (e.Bounds.Height - d) / 2;
            for (int i = tags.Count - 1; i >= 0; i--) DrawDot(g, new Rectangle(x + i * S(7), y, d, d), Palette.ColorOf(tags[i]));
            int tx = x + (tags.Count - 1) * S(7) + d + S(8);
            TextRenderer.DrawText(g, e.SubItem.Text, list.Font, new Rectangle(tx, e.Bounds.Y, e.Bounds.Right - tx, e.Bounds.Height), Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        // ---------- azioni ----------

        ContextMenuStrip ItemMenu()
        {
            var paths = Selected().ToList();
            var m = new ContextMenuStrip();
            m.Items.Add("Apri", null, (s, e) => OpenSelected());
            m.Items.Add("Mostra in Esplora file", null, (s, e) => Reveal(paths[0]));
            m.Items.Add(new ToolStripSeparator());
            for (int i = 0; i < Palette.Keys.Length; i++)
            {
                string key = Palette.Keys[i];
                bool all = paths.All(p => items.ContainsKey(p) && items[p].Contains(key));
                var mi = new ToolStripMenuItem(Palette.NameOf(key), DotImage(key), (s, e) => { Run(() => { if (all) Tagger.Remove(paths, key); else Tagger.Add(paths, key); }); })
                {
                    Checked = all,
                    ShortcutKeyDisplayString = "Ctrl+" + (i + 1)
                };
                m.Items.Add(mi);
            }
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Rimuovi tutte le etichette", null, (s, e) => Run(() => Tagger.Clear(paths)));
            return m;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (!e.Control || !list.Focused) return;
            int n = e.KeyCode - Keys.D1;
            if (n < 0 || n >= Palette.Keys.Length) return;
            var paths = Selected().ToList();
            if (paths.Count == 0) return;
            string key = Palette.Keys[n];
            bool all = paths.All(p => items[p].Contains(key));
            Run(() => { if (all) Tagger.Remove(paths, key); else Tagger.Add(paths, key); });
            e.Handled = true;
        }

        void Run(Action a)
        {
            try { a(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Etichette", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            iconCache.Clear();
            images.Images.Clear();
            Reload();
        }

        void OpenSelected()
        {
            foreach (var p in Selected().Take(10))
                try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Etichette"); }
        }

        static void Reveal(string path)
        {
            Process.Start("explorer.exe", "/select,\"" + path + "\"");
        }

        void DragEnterFiles(object sender, DragEventArgs e)
        {
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
        }

        void DropFiles(DragEventArgs e, string key)
        {
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;
            if (key != null) { Run(() => Tagger.Add(paths, key)); return; }
            var m = new ContextMenuStrip();
            foreach (var k in Palette.Keys)
            {
                string kk = k;
                m.Items.Add(Palette.NameOf(k), DotImage(k), (s, a) => Run(() => Tagger.Add(paths, kk)));
            }
            m.Show(Cursor.Position);
        }

        void PickAndTag(string key)
        {
            using (var d = new OpenFileDialog { Multiselect = true, Title = "Scegli i file da etichettare: " + Palette.NameOf(key) })
                if (d.ShowDialog(this) == DialogResult.OK) Run(() => Tagger.Add(d.FileNames, key));
        }

        void ScanFolder()
        {
            string root;
            using (var d = new FolderBrowserDialog { Description = "Scegli la cartella in cui cercare file e cartelle con etichetta." })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                root = d.SelectedPath;
            }
            scanning = true;
            bar.Enabled = false;
            status.Text = "Ricerca in corso…";
            var t = new Thread(() =>
            {
                int found = 0; string error = null;
                try
                {
                    found = Tagger.Scan(root, (n, dir) => BeginInvoke((Action)(() => status.Text = "Ricerca in corso… " + n + " elementi controllati")), () => IsDisposed);
                }
                catch (Exception ex) { error = ex.Message; }
                BeginInvoke((Action)(() =>
                {
                    scanning = false;
                    bar.Enabled = true;
                    Reload();
                    status.Text = error ?? (found == 1 ? "Trovato 1 elemento con etichetta." : "Trovati " + found + " elementi con etichetta.");
                }));
            }) { IsBackground = true };
            t.Start();
        }

        void UpdateMenuButton()
        {
            bool on = ShellMenu.Installed;
            menuButton.Text = on ? "✓ Nel menu tasto destro" : "Aggiungi al menu tasto destro";
            menuButton.ToolTipText = on
                ? "La voce “Etichette” è nel menu del tasto destro di Esplora file. Clic per toglierla."
                : "Aggiunge la voce “Etichette” al menu del tasto destro di Esplora file.";
        }

        void ToggleShellMenu()
        {
            try
            {
                if (ShellMenu.Installed) ShellMenu.Uninstall();
                else
                {
                    ShellMenu.Install();
                    MessageBox.Show(this,
                        "Fatto. In Esplora file fai clic destro su un file o una cartella → “Mostra altre opzioni” → “Etichette”.\n\n" +
                        "Suggerimento: Maiusc + clic destro apre subito il menu completo.\n\n" +
                        "Se sposti Etichette.exe in un'altra cartella, premi di nuovo questo pulsante.",
                        "Etichette", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Etichette"); }
            UpdateMenuButton();
        }

        void RenameColor(string key)
        {
            string name = Prompt("Rinomina etichetta", "Nuovo nome per l'etichetta " + Palette.NameOf(key) + ":", Palette.NameOf(key));
            if (name == null) return;
            Palette.Rename(key, name);
            if (ShellMenu.Installed) try { ShellMenu.Install(); } catch { }
            Controls.Remove(bar);
            bar.Items.Clear();
            BuildBar();
            Populate();
        }

        string Prompt(string title, string text, string value)
        {
            using (var f = new Form
            {
                Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(S(360), S(130)), Font = Font, ShowInTaskbar = false
            })
            {
                var lbl = new Label { Text = text, Location = new Point(S(14), S(14)), AutoSize = true };
                var box = new TextBox { Text = value, Location = new Point(S(14), S(42)), Width = S(332) };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(S(184), S(86)), Size = new Size(S(78), S(28)) };
                var cancel = new Button { Text = "Annulla", DialogResult = DialogResult.Cancel, Location = new Point(S(268), S(86)), Size = new Size(S(78), S(28)) };
                f.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(this) == DialogResult.OK ? box.Text : null;
            }
        }
    }
}
