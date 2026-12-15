using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Etichette
{
    // Installazione per l'utente corrente (nessun permesso di amministratore):
    // copia in %LOCALAPPDATA%\Programs\Etichette, menu Start, avvio con Windows,
    // menu del tasto destro e voce in Impostazioni > App per disinstallare.
    static class Installer
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Etichette";

        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Etichette"); }
        }
        public static string InstalledExe { get { return Path.Combine(InstallDir, "Etichette.exe"); } }
        static string Shortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Etichette.lnk"); }
        }

        public static bool RunningInstalled
        {
            get { return string.Equals(Path.GetFullPath(Application.ExecutablePath), InstalledExe, StringComparison.OrdinalIgnoreCase); }
        }

        public static bool IsInstalled { get { return File.Exists(InstalledExe); } }

        public static void Install()
        {
            // chiude un'eventuale copia installata in esecuzione, per poterla sostituire
            foreach (var p in Process.GetProcessesByName("Etichette"))
            {
                try
                {
                    if (p.Id != Process.GetCurrentProcess().Id &&
                        string.Equals(p.MainModule.FileName, InstalledExe, StringComparison.OrdinalIgnoreCase))
                    { p.Kill(); p.WaitForExit(5000); }
                }
                catch { }
            }
            Directory.CreateDirectory(InstallDir);
            bool update = IsInstalled;
            CopyContent(Application.ExecutablePath, InstalledExe);

            // menu del tasto destro: Esplora file blocca la dll gia' caricata, quindi ogni versione ha un nome nuovo
            string srcDll = ShellMenu.FindDll(Path.GetDirectoryName(Application.ExecutablePath));
            if (srcDll != null && !string.Equals(Path.GetDirectoryName(srcDll), InstallDir, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var old in Directory.GetFiles(InstallDir, "Etichette.Shell*.dll"))
                    try { File.Delete(old); } catch { }
                string dst = Path.Combine(InstallDir, "Etichette.Shell." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".dll");
                CopyContent(srcDll, dst);
                File.SetLastWriteTimeUtc(dst, DateTime.UtcNow);
            }

            CreateShortcut(Shortcut, InstalledExe, "Etichette colorate per file e cartelle");
            if (!update) SetStartup(true, InstalledExe);   // aggiornando rispetta la scelta dell'utente
            RunInstalled("--install");   // menu del tasto destro puntato alla copia installata

            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "Etichette");
                k.SetValue("DisplayIcon", InstalledExe);
                k.SetValue("Publisher", "Etichette");
                k.SetValue("DisplayVersion", Application.ProductVersion);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + InstalledExe + "\" --uninstall-app");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
            }
        }

        // Copia solo il contenuto: File.Copy porterebbe con se' anche il segno "scaricato da internet"
        // dello zip, e .NET rifiuterebbe di caricare la dll del menu dentro Esplora file.
        static void CopyContent(string from, string to)
        {
            if (File.Exists(to)) File.Delete(to);
            File.WriteAllBytes(to, File.ReadAllBytes(from));
        }

        static void RunInstalled(string args)
        {
            var p = Process.Start(new ProcessStartInfo(InstalledExe, args) { UseShellExecute = false });
            p.WaitForExit(15000);
        }

        public static void Uninstall()
        {
            var answer = MessageBox.Show(
                "Vuoi disinstallare Etichette?\n\nSì: disinstalla e riporta le cartelle al colore normale.\n" +
                "No: disinstalla ma lascia le cartelle colorate.\nAnnulla: non fare nulla.",
                "Disinstalla Etichette", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel) return;

            if (answer == DialogResult.Yes)
            {
                var dirs = TagIndex.Load().Keys.Where(Directory.Exists).ToList();
                try { Tagger.Clear(dirs); } catch { }
            }
            try { ShellMenu.Uninstall(); } catch { }
            SetStartup(false, null);
            try { File.Delete(Shortcut); } catch { }
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);

            foreach (var p in Process.GetProcessesByName("Etichette"))
                if (p.Id != Process.GetCurrentProcess().Id) try { p.Kill(); } catch { }

            // l'eseguibile in uso non puo' cancellarsi da solo: lo fa cmd dopo un paio di secondi
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + InstallDir + "\"")
            { CreateNoWindow = true, UseShellExecute = false });
            MessageBox.Show("Etichette è stata disinstallata.", "Etichette", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        public static bool StartsWithWindows
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue("Etichette") != null;
            }
        }

        public static void SetStartup(bool on, string exe)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue("Etichette", "\"" + (exe ?? Application.ExecutablePath) + "\" --tray");
                else k.DeleteValue("Etichette", false);
            }
        }

        static void CreateShortcut(string lnk, string target, string description)
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(type);
            object sc = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            var st = sc.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }
    }

    // Una sola finestra: se l'app e' gia' aperta (anche nascosta vicino all'orologio), la riporta in primo piano.
    static class SingleInstance
    {
        static Mutex mutex;
        const string ShowEvent = @"Local\Etichette.Show";

        public static bool TryBecomeFirst()
        {
            bool created;
            mutex = new Mutex(true, @"Local\Etichette.Gui", out created);
            return created;
        }

        public static void SignalFirst()
        {
            try { using (var e = EventWaitHandle.OpenExisting(ShowEvent)) e.Set(); } catch { }
        }

        public static void Listen(Action onShow)
        {
            var ev = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);
            new Thread(() => { while (true) { ev.WaitOne(); onShow(); } }) { IsBackground = true }.Start();
        }
    }
}
