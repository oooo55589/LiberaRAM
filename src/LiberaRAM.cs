using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Libera RAM")]
[assembly: AssemblyProduct("Libera RAM")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace LiberaRam
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, "LiberaRAM_instancia_unica", out first))
            {
                if (!first)
                {
                    MessageBox.Show("Libera RAM ya está abierta. Búscala junto al reloj.", "Libera RAM");
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }

    public struct MemInfo
    {
        public ulong Total, Available;
        public int UsedPercent { get { return Total == 0 ? 0 : (int)Math.Round(100.0 * (Total - Available) / Total); } }
    }

    public class ProcSample
    {
        public int Pid;
        public string Name;
        public long Bytes;
    }

    public static class Memory
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("psapi.dll", SetLastError = true)] static extern bool EmptyWorkingSet(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

        const uint PROCESS_SET_QUOTA = 0x0100, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        const long MinWorkingSet = 50L * 1024 * 1024;

        // Juegos con anticheat: no se tocan nunca.
        static readonly string[] Protected = { "valorant", "riotclient", "vgc", "vgtray", "roblox", "cs2", "easyanticheat", "beservice", "fivem", "fortnite" };

        public static bool IsProtected(string name)
        {
            return Protected.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        }

        public static MemInfo Read()
        {
            var m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            GlobalMemoryStatusEx(ref m);
            return new MemInfo { Total = m.ullTotalPhys, Available = m.ullAvailPhys };
        }

        // Recorta la memoria en reposo de las apps en segundo plano. Devuelve los bytes ganados.
        public static long Free(out int apps)
        {
            apps = 0;
            int foreground;
            GetWindowThreadProcessId(GetForegroundWindow(), out foreground);
            ulong before = Read().Available;
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try
                    {
                        if (p.Id <= 4 || p.Id == foreground || IsProtected(p.ProcessName) || p.WorkingSet64 < MinWorkingSet) continue;
                        IntPtr h = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                        if (h == IntPtr.Zero) continue; // procesos del sistema: sin permiso, se dejan
                        try { if (EmptyWorkingSet(h)) apps++; }
                        finally { CloseHandle(h); }
                    }
                    catch (InvalidOperationException) { } // se cerró entretanto
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
            Thread.Sleep(1500); // Windows tarda un momento en actualizar la cifra
            return Math.Max(0, (long)Read().Available - (long)before);
        }

        public static List<ProcSample> Sample()
        {
            var list = new List<ProcSample>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try { if (p.Id > 4) list.Add(new ProcSample { Pid = p.Id, Name = p.ProcessName, Bytes = p.PrivateMemorySize64 }); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
            return list;
        }
    }

    public class AppUsage
    {
        public string Name;
        public long Bytes, Growth;
        public bool Leak;
    }

    // Guarda 10 minutos de historial por proceso y marca los que crecen sin parar.
    public class LeakWatcher
    {
        public const int Window = 21; // 21 muestras cada 30 s = 10 minutos
        const long MinGrowth = 200L * 1024 * 1024;
        readonly Dictionary<string, List<long>> history = new Dictionary<string, List<long>>();

        static string Key(ProcSample s) { return s.Pid + "|" + s.Name; }

        public void Add(List<ProcSample> samples)
        {
            var alive = new HashSet<string>(samples.Select(Key));
            foreach (var dead in history.Keys.Where(k => !alive.Contains(k)).ToList()) history.Remove(dead);
            foreach (var s in samples)
            {
                List<long> h;
                if (!history.TryGetValue(Key(s), out h)) history[Key(s)] = h = new List<long>();
                h.Add(s.Bytes);
                if (h.Count > Window) h.RemoveAt(0);
            }
        }

        public static bool IsLeak(List<long> h)
        {
            if (h.Count < Window) return false;
            long growth = h[h.Count - 1] - h[0];
            if (growth < MinGrowth || growth < h[0] / 5) return false;
            int rises = 0;
            for (int i = 1; i < h.Count; i++) if (h[i] > h[i - 1]) rises++;
            return rises >= (h.Count - 1) * 7 / 10; // sube casi siempre, no de un solo salto
        }

        public List<AppUsage> Top(List<ProcSample> samples, int count)
        {
            var all = samples.GroupBy(s => s.Name).Select(g =>
            {
                var u = new AppUsage { Name = g.Key };
                foreach (var s in g)
                {
                    u.Bytes += s.Bytes;
                    List<long> h;
                    if (!history.TryGetValue(Key(s), out h) || h.Count == 0) continue;
                    u.Growth += s.Bytes - h[0];
                    if (IsLeak(h)) u.Leak = true;
                }
                return u;
            }).ToList();
            return all.OrderByDescending(u => u.Leak).ThenByDescending(u => u.Bytes).Take(count).ToList();
        }
    }

    public class Settings
    {
        public bool Auto = false, OnlyHigh = true;
        public int Minutes = 15;
        static string FilePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LiberaRAM.ini"); } }

        public static Settings Load(string path = null)
        {
            var s = new Settings();
            try
            {
                foreach (var line in File.ReadAllLines(path ?? FilePath))
                {
                    var kv = line.Split(new[] { '=' }, 2);
                    if (kv.Length != 2) continue;
                    bool b; int n;
                    if (kv[0] == "auto" && bool.TryParse(kv[1], out b)) s.Auto = b;
                    if (kv[0] == "soloAlta" && bool.TryParse(kv[1], out b)) s.OnlyHigh = b;
                    if (kv[0] == "minutos" && int.TryParse(kv[1], out n)) s.Minutes = Math.Min(1440, Math.Max(1, n));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return s;
        }

        public void Save(string path = null)
        {
            try { File.WriteAllLines(path ?? FilePath, new[] { "auto=" + Auto, "soloAlta=" + OnlyHigh, "minutos=" + Minutes }); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    class Bar : Control
    {
        int value;
        public int Value { get { return value; } set { if (this.value != value) { this.value = value; Invalidate(); } } }
        public Bar() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Panel);
            using (var b = new SolidBrush(Theme.ForLoad(value)))
                e.Graphics.FillRectangle(b, 0, 0, Width * value / 100, Height);
        }
    }

    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(24, 26, 31), Panel = Color.FromArgb(40, 44, 52), Text = Color.FromArgb(236, 238, 242),
            Muted = Color.FromArgb(160, 166, 178), Accent = Color.FromArgb(46, 125, 90), Warn = Color.FromArgb(240, 150, 90);
        public static Color ForLoad(int p) { return p >= 85 ? Color.FromArgb(214, 84, 84) : p >= 70 ? Color.FromArgb(220, 160, 70) : Color.FromArgb(76, 175, 125); }
    }

    class SmoothList : ListView { public SmoothList() { DoubleBuffered = true; } }

    public class MainForm : Form
    {
        const int HighLoad = 80;
        readonly Settings cfg = Settings.Load();
        readonly LeakWatcher watcher = new LeakWatcher();
        readonly HashSet<string> warned = new HashSet<string>();
        readonly Label percent, detail, status;
        readonly Bar bar;
        readonly Button freeButton, closeButton;
        readonly CheckBox auto, onlyHigh;
        readonly NumericUpDown minutes;
        readonly ListView list;
        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer timer;
        DateTime nextFree, nextSample = DateTime.MinValue;
        int samples;
        bool freeing, sampling, exiting, hintShown;
        string lastResult = "";

        public MainForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Libera RAM";
            ClientSize = new Size(400, 530);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 10f);

            percent = MakeLabel("", 20, 12, 130, 52, Theme.Text); percent.Font = new Font("Segoe UI Semibold", 26f);
            detail = MakeLabel("", 152, 18, 228, 44, Theme.Muted); detail.TextAlign = ContentAlignment.MiddleRight;
            bar = new Bar { Bounds = new Rectangle(20, 70, 360, 10) };

            freeButton = MakeButton("Liberar ahora", 20, 96, 360, 46, Theme.Accent);
            freeButton.Font = new Font("Segoe UI Semibold", 12f);
            freeButton.Click += delegate { StartFree(false); };

            auto = new CheckBox { Text = "Liberar automáticamente cada", Bounds = new Rectangle(20, 158, 222, 28), Checked = cfg.Auto };
            minutes = new NumericUpDown { Bounds = new Rectangle(246, 159, 70, 28), Minimum = 1, Maximum = 1440, Value = cfg.Minutes, BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Minutos entre liberaciones" };
            var min = MakeLabel("min", 322, 158, 50, 28, Theme.Text);
            onlyHigh = new CheckBox { Text = "Solo si la RAM pasa del " + HighLoad + " %", Bounds = new Rectangle(20, 188, 360, 28), Checked = cfg.OnlyHigh };
            auto.CheckedChanged += delegate { SettingsChanged(); };
            onlyHigh.CheckedChanged += delegate { SettingsChanged(); };
            minutes.ValueChanged += delegate { SettingsChanged(); };

            status = MakeLabel("", 20, 220, 360, 44, Theme.Muted);

            var title = MakeLabel("Apps que más memoria usan", 20, 272, 360, 24, Theme.Text); title.Font = new Font("Segoe UI Semibold", 10f);
            list = new SmoothList { Bounds = new Rectangle(20, 300, 360, 168), View = View.Details, HeaderStyle = ColumnHeaderStyle.None, FullRowSelect = true, MultiSelect = false, HideSelection = false, BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Scrollable = false, AccessibleName = "Apps que más memoria usan" };
            list.Columns.Add("App", 120); list.Columns.Add("Memoria", 72, HorizontalAlignment.Right); list.Columns.Add("Cambio", 168, HorizontalAlignment.Right);
            list.SelectedIndexChanged += delegate { closeButton.Visible = list.SelectedItems.Count > 0; };

            closeButton = MakeButton("Cerrar la app seleccionada", 20, 480, 360, 34, Theme.Panel);
            closeButton.Visible = false;
            closeButton.Click += delegate { CloseSelected(); };

            Controls.AddRange(new Control[] { percent, detail, bar, freeButton, auto, minutes, min, onlyHigh, status, title, list, closeButton });
            ResumeLayout(false);
            PerformAutoScale();
            float k = CurrentAutoScaleDimensions.Width / 96f;
            foreach (ColumnHeader c in list.Columns) c.Width = (int)(c.Width * k);

            Icon = MakeIcon();
            var menu = new ContextMenuStrip();
            menu.Items.Add("Abrir", null, delegate { ShowWindow(); });
            menu.Items.Add("Liberar ahora", null, delegate { StartFree(false); });
            menu.Items.Add("Salir", null, delegate { exiting = true; Close(); });
            tray = new NotifyIcon { Icon = Icon, Text = "Libera RAM", Visible = true, ContextMenuStrip = menu };
            tray.DoubleClick += delegate { ShowWindow(); };

            ResetCountdown();
            timer = new System.Windows.Forms.Timer { Interval = 1000 };
            timer.Tick += delegate { Tick(); };
            timer.Start();
            Tick();
        }

        static Label MakeLabel(string t, int x, int y, int w, int h, Color c)
        {
            return new Label { Text = t, Bounds = new Rectangle(x, y, w, h), ForeColor = c, TextAlign = ContentAlignment.MiddleLeft };
        }

        static Button MakeButton(string t, int x, int y, int w, int h, Color c)
        {
            var b = new Button { Text = t, Bounds = new Rectangle(x, y, w, h), BackColor = c, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        static Icon MakeIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            using (var body = new SolidBrush(Color.FromArgb(76, 175, 125)))
            using (var pen = new Pen(Color.White, 3))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillEllipse(body, 1, 1, 30, 30);
                g.DrawLines(pen, new[] { new Point(9, 15), new Point(16, 22), new Point(23, 15) });
                g.DrawLine(pen, 16, 8, 16, 21);
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        public static string FormatBytes(long bytes)
        {
            double mb = bytes / 1048576.0;
            return Math.Abs(mb) >= 1024 ? (mb / 1024).ToString("0.0") + " GB" : mb.ToString("0") + " MB";
        }

        void SettingsChanged()
        {
            cfg.Auto = auto.Checked; cfg.OnlyHigh = onlyHigh.Checked; cfg.Minutes = (int)minutes.Value;
            cfg.Save();
            ResetCountdown();
            UpdateStatus();
        }

        void ResetCountdown() { nextFree = DateTime.Now.AddMinutes(cfg.Minutes); }

        void Tick()
        {
            var m = Memory.Read();
            percent.Text = m.UsedPercent + " %";
            detail.Text = "en uso\n" + FormatBytes((long)m.Available) + " libres de " + FormatBytes((long)m.Total);
            bar.Value = m.UsedPercent;
            tray.Text = "Libera RAM: " + m.UsedPercent + " % en uso";
            if (cfg.Auto && !freeing && DateTime.Now >= nextFree)
            {
                ResetCountdown();
                if (!cfg.OnlyHigh || m.UsedPercent > HighLoad) StartFree(true);
                else lastResult = DateTime.Now.ToString("HH:mm") + ": no hizo falta (" + m.UsedPercent + " %).";
            }
            if (!sampling && DateTime.Now >= nextSample) StartSample();
            UpdateStatus();
        }

        void UpdateStatus()
        {
            string next = "Automático desactivado.";
            if (cfg.Auto)
            {
                var left = nextFree - DateTime.Now;
                if (left < TimeSpan.Zero) left = TimeSpan.Zero;
                next = "Próxima revisión en " + (left.TotalHours >= 1 ? (int)left.TotalHours + " h " : "") + left.Minutes + " min " + left.Seconds.ToString("00") + " s.";
            }
            status.Text = next + (lastResult == "" ? "" : "\n" + lastResult);
        }

        async void StartFree(bool automatic)
        {
            if (freeing) return;
            freeing = true;
            freeButton.Enabled = false; freeButton.Text = "Liberando...";
            int apps = 0;
            long freed = await Task.Run(() => Memory.Free(out apps));
            if (IsDisposed) return;
            lastResult = DateTime.Now.ToString("HH:mm") + ": " + FormatBytes(freed) + " liberados de " + apps + " procesos.";
            freeButton.Text = "Liberar ahora"; freeButton.Enabled = true;
            freeing = false;
            if (cfg.Auto) ResetCountdown();
            UpdateStatus();
        }

        async void StartSample()
        {
            sampling = true;
            nextSample = DateTime.Now.AddSeconds(30);
            var s = await Task.Run(() => Memory.Sample());
            sampling = false;
            if (IsDisposed) return;
            watcher.Add(s);
            samples++;
            ShowApps(watcher.Top(s, 7));
        }

        void ShowApps(List<AppUsage> apps)
        {
            string selected = list.SelectedItems.Count > 0 ? list.SelectedItems[0].Text : null;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var a in apps)
            {
                string change = a.Leak ? "posible fuga +" + FormatBytes(a.Growth) : samples < 3 ? "midiendo..." : Math.Abs(a.Growth) < 10L * 1048576 ? "estable" : (a.Growth > 0 ? "+" : "") + FormatBytes(a.Growth);
                var item = new ListViewItem(new[] { a.Name, FormatBytes(a.Bytes), change });
                if (a.Leak) item.ForeColor = Theme.Warn;
                item.Selected = a.Name == selected;
                list.Items.Add(item);
                if (a.Leak && warned.Add(a.Name))
                    tray.ShowBalloonTip(8000, "Posible fuga de memoria", a.Name + " ha crecido " + FormatBytes(a.Growth) + " en 10 minutos. Reiniciarla es lo que la arregla.", ToolTipIcon.Warning);
            }
            list.EndUpdate();
            closeButton.Visible = list.SelectedItems.Count > 0;
        }

        void CloseSelected()
        {
            if (list.SelectedItems.Count == 0) return;
            string name = list.SelectedItems[0].Text;
            if (MessageBox.Show(this, "¿Cerrar " + name + "? Guarda antes lo que tengas abierto en esa app.", "Libera RAM", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            bool asked = false;
            foreach (var p in Process.GetProcessesByName(name))
                using (p)
                {
                    try { asked |= p.CloseMainWindow(); }
                    catch (InvalidOperationException) { }
                }
            warned.Remove(name);
            lastResult = asked ? "Se ha pedido a " + name + " que se cierre." : name + " no tiene ventana: ciérrala desde su icono.";
            UpdateStatus();
        }

        void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing && cfg.Auto)
            {
                e.Cancel = true;
                Hide();
                if (!hintShown) tray.ShowBalloonTip(5000, "Libera RAM sigue activa", "Para cerrarla del todo: clic derecho en el icono y Salir.", ToolTipIcon.Info);
                hintShown = true;
                return;
            }
            timer.Stop();
            tray.Visible = false;
            tray.Dispose();
            base.OnFormClosing(e);
        }
    }
}
