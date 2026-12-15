using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Etichette")]
[assembly: System.Reflection.AssemblyProduct("Etichette")]
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.2.0")]

namespace Etichette
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

        [STAThread]
        static int Main(string[] args)
        {
            bool tray = args.Length == 1 && args[0].ToLowerInvariant() == "--tray";
            if (args.Length > 0 && !tray)
            {
                try { return RunCommand(args); }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "Etichette", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (!Installer.RunningInstalled && OfferInstall()) return 0;

            if (!SingleInstance.TryBecomeFirst())
            {
                if (!tray) SingleInstance.SignalFirst();
                return 0;
            }
            Application.Run(new MainForm(tray));
            return 0;
        }

        // Avviata da fuori della cartella di installazione: propone di installarla (o aggiornarla).
        static bool OfferInstall()
        {
            string text = Installer.IsInstalled
                ? "Etichette è già installata. Vuoi aggiornarla con questa versione?"
                : "Vuoi installare Etichette su questo PC?\n\n" +
                  "• si avvia da sola all'accensione, ridotta a icona vicino all'orologio\n" +
                  "• aggiunge “Etichette” al menu del tasto destro di Esplora file\n" +
                  "• la trovi nel menu Start e la disinstalli da Impostazioni › App\n\n" +
                  "Scegli No per usarla solo questa volta senza installarla.";
            if (MessageBox.Show(text, "Installa Etichette", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return false;
            try
            {
                Installer.Install();
                System.Diagnostics.Process.Start(Installer.InstalledExe);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Installazione non riuscita: " + ex.Message, "Etichette", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        // Uso da riga di comando / menu contestuale:
        //   --toggle <colore> <percorso>...   aggiunge o toglie un'etichetta
        //   --add <colore> <percorso>...       --remove <colore> <percorso>...
        //   --clear <percorso>...              toglie tutte le etichette
        //   --get <percorso>                   stampa le etichette
        //   --install / --uninstall            menu del tasto destro
        //   --make-icon <file.ico>             icona dell'app (usata in compilazione)
        static int RunCommand(string[] args)
        {
            string cmd = args[0].ToLowerInvariant();
            var rest = new List<string>();
            foreach (var a in args.Skip(1))
            {
                // "@file.txt": elenco di percorsi scritto dal menu del tasto destro
                if (a.StartsWith("@") && System.IO.File.Exists(a.Substring(1)))
                {
                    rest.AddRange(System.IO.File.ReadAllLines(a.Substring(1), System.Text.Encoding.UTF8).Where(l => l.Trim().Length > 0));
                    try { System.IO.File.Delete(a.Substring(1)); } catch { }
                }
                else rest.Add(a);
            }
            switch (cmd)
            {
                case "--toggle": Tagger.Toggle(rest.Skip(1), Color(rest)); return 0;
                case "--add": Tagger.Add(rest.Skip(1), Color(rest)); return 0;
                case "--remove": Tagger.Remove(rest.Skip(1), Color(rest)); return 0;
                case "--clear": Tagger.Clear(rest); return 0;
                case "--get":
                    if (!Console.IsOutputRedirected) AttachConsole(-1);
                    foreach (var p in rest) Console.WriteLine(p + "\t" + string.Join(",", Tagger.Get(p)));
                    return 0;
                case "--install": ShellMenu.Install(); return 0;
                case "--uninstall-app": Installer.Uninstall(); return 0;
                case "--setup": Installer.Install(); return 0;   // installazione senza domande
                case "--uninstall": ShellMenu.Uninstall(); return 0;
                case "--make-icon": Icons.SaveIco(rest[0], Icons.DrawApp, new[] { 16, 20, 24, 32, 48, 64, 256 }); return 0;
                default: throw new ArgumentException("Comando sconosciuto: " + args[0]);
            }
        }

        static string Color(List<string> rest)
        {
            if (rest.Count == 0 || Palette.IndexOf(rest[0].ToLowerInvariant()) < 0)
                throw new ArgumentException("Colore non valido. Usa: " + string.Join(", ", Palette.Keys));
            return rest[0].ToLowerInvariant();
        }
    }
}
