using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PygoraTray
{
    public class Config
    {
        public string serverUrl { get; set; }
        public string cloudId { get; set; }
        public string cloudName { get; set; }
        public string owner { get; set; }
        public string token { get; set; }
        public string folderPath { get; set; }
        public int syncStateVersion { get; set; }
        public int agentSetupVersion { get; set; }
        public Dictionary<string, State> state { get; set; }
    }
    public class State { public string local { get; set; } public string remote { get; set; } }
    public class RemoteFile { public string id { get; set; } public string name { get; set; } public long size { get; set; } public double createdAt { get; set; } public double modifiedAt { get; set; } public double uploadedAt { get; set; } }
    public class RemoteFolder { public string name { get; set; } }
    public class TransferInfo { public string id { get; set; } public string name { get; set; } public string source { get; set; } public string direction { get; set; } public string markedName { get; set; } public bool originSync { get; set; } public bool done { get; set; } public bool interrupted { get; set; } public bool retryRequested { get; set; } public bool deleteRequested { get; set; } public long received { get; set; } public long total { get; set; } }
    public class DeletedSignature { public long size { get; set; } public double modified { get; set; } }
    public class DeletedFile { public string name { get; set; } public long size { get; set; } public double modified { get; set; } public List<DeletedSignature> signatures { get; set; } }
    public class GitHubRelease { public string tag_name { get; set; } public GitHubReleaseAsset[] assets { get; set; } }
    public class GitHubReleaseAsset { public string name { get; set; } public string browser_download_url { get; set; } public string digest { get; set; } }
    public class LocalFile { public string name; public string path; public long size; public long modified; public long created; public string signature; }
    public enum Choice { Local, Cloud, Both }
    public sealed class TransferCancelledException : Exception { public TransferCancelledException() : base("Transferencia cancelada por el usuario.") { } }

    internal static class Program
    {
        internal const string AgentVersion = BuildInfo.Version;
        internal const string GitHubOwner = "franzeco333";
        internal const string GitHubRepository = "sincronizador-pygora-bebop";

        [STAThread] private static void Main(string[] args)
        {
            try
            {
                // The agent targets .NET Framework APIs whose default protocol can be TLS 1.0.
                // Force modern TLS while retaining normal certificate validation.
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                if (args.Length > 0 && args[0] == "--replace") ReplaceInstalled(args);
                else Run();
            }
            catch (Exception ex)
            {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Baskam", "PygoraSync");
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, "sync.log"), DateTime.Now.ToString("s") + " INICIO: " + ex + Environment.NewLine, Encoding.UTF8);
                }
                catch { }
                MessageBox.Show("Pygora no pudo iniciar el sincronizador.\n\n" + ex.Message + "\n\nSi vuelve a ocurrir, envía el archivo sync.log de %LOCALAPPDATA%\\Baskam\\PygoraSync.", "Sincronizador de Pygora Bebop", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void Run()
        {
            string installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Baskam", "PygoraSync");
            string installedExe = Path.Combine(installDir, "PygoraSyncAgent.exe");
            string currentExe = Process.GetCurrentProcess().MainModule.FileName;
            if (!String.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(installedExe), StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(installDir);
                bool replacing = File.Exists(installedExe);
                string staged = installedExe + ".new";
                File.Copy(currentExe, staged, true);
                Process old = FindInstalledProcess(installedExe);
                if (old != null)
                {
                    File.WriteAllText(Path.Combine(installDir, "update.request"), DateTime.UtcNow.ToString("o"));
                    Process.Start(new ProcessStartInfo(currentExe, "--replace \"" + installedExe + "\" " + old.Id) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
                    return;
                }
                File.Copy(staged, installedExe, true);
                File.Delete(staged);
                MessageBox.Show(replacing ? "Sustituido correctamente.\n\nLa versión anterior fue reemplazada y se conservó la configuración de la nube y la carpeta." : "Instalado correctamente.\n\nEl sincronizador de Pygora ya está instalado en este PC.", "Pygora Bebop", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Process.Start(new ProcessStartInfo { FileName = installedExe, WorkingDirectory = installDir, UseShellExecute = true });
                return;
            }
            bool created;
            using (Mutex mutex = new Mutex(true, "Local\\PygoraBebopSyncAgent", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }

        private static Process FindInstalledProcess(string installedExe)
        {
            foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(installedExe)))
            {
                try
                {
                    if (String.Equals(Path.GetFullPath(process.MainModule.FileName), Path.GetFullPath(installedExe), StringComparison.OrdinalIgnoreCase)) return process;
                }
                catch { }
                process.Dispose();
            }
            return null;
        }

        private static void ReplaceInstalled(string[] args)
        {
            if (args.Length < 3) throw new Exception("Faltan datos para actualizar el sincronizador.");
            string target = Path.GetFullPath(args[1]);
            int processId;
            if (!Int32.TryParse(args[2], out processId)) throw new Exception("No se pudo identificar la versión anterior.");
            Process old = null;
            try { old = Process.GetProcessById(processId); } catch { }
            if (old != null)
            {
                try { old.WaitForExit(45000); } catch { }
                try
                {
                    if (!old.HasExited) { old.Kill(); old.WaitForExit(10000); }
                }
                catch { }
                old.Dispose();
            }
            string source = Process.GetCurrentProcess().MainModule.FileName;
            File.Copy(source, target, true);
            string request = Path.Combine(Path.GetDirectoryName(target), "update.request");
            if (File.Exists(request)) File.Delete(request);
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            bool silent = args.Any(x => String.Equals(x, "--silent", StringComparison.OrdinalIgnoreCase));
            if (!silent) MessageBox.Show("Sustituido correctamente.\n\nLa versión anterior fue reemplazada y se conservó la configuración de la nube y la carpeta.", "Pygora Bebop", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    internal sealed class TransferToast : Form
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        private static readonly IntPtr HwndTopmost = new IntPtr(-1);
        private static readonly IntPtr HwndNoTopmost = new IntPtr(-2);
        private readonly Label heading = new Label();
        private readonly Label file = new Label();
        private readonly ProgressBar progress = new ProgressBar();
        private readonly Label percentage = new Label();
        public event Action Dismissed;
        public event Action OpenRequested;
        public string TargetName { get; private set; }
        public bool MessageClickable { get; private set; }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080; return cp; }
        }
        public void ShowBanner()
        {
            Show();
            // Briefly raise the banner above fullscreen app windows without focus,
            // then return it to the normal window order so it can be covered.
            SetWindowPos(Handle, HwndTopmost, Left, Top, Width, Height, 0x0010 | 0x0040);
            System.Windows.Forms.Timer lower = new System.Windows.Forms.Timer { Interval = 1800 };
            lower.Tick += delegate { lower.Stop(); lower.Dispose(); if (!IsDisposed) SetWindowPos(Handle, HwndNoTopmost, Left, Top, Width, Height, 0x0010 | 0x0040); };
            lower.Start();
        }
        public TransferToast(Icon icon)
        {
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false; TopMost = false; ClientSize = new Size(366, 112);
            BackColor = Color.FromArgb(25, 47, 61);
            PictureBox logo = new PictureBox { Left = 12, Top = 15, Width = 32, Height = 32, SizeMode = PictureBoxSizeMode.StretchImage, Image = icon.ToBitmap() };
            heading.SetBounds(54, 11, 275, 20); heading.ForeColor = Color.FromArgb(250, 180, 24); heading.Font = new Font("Segoe UI", 9, FontStyle.Bold);
            file.SetBounds(54, 33, 288, 24); file.ForeColor = Color.White; file.AutoEllipsis = true; file.Font = new Font("Segoe UI", 9);
            progress.SetBounds(54, 66, 245, 13); progress.Minimum = 0; progress.Maximum = 1000;
            percentage.SetBounds(54, 82, 290, 20); percentage.ForeColor = Color.FromArgb(190, 207, 214); percentage.Font = new Font("Segoe UI", 8);
            Label close = new Label { Text = "×", Left = 337, Top = 8, Width = 22, Height = 22, ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 12) };
            close.Click += delegate { if (Dismissed != null) Dismissed(); };
            Controls.AddRange(new Control[] { logo, heading, file, progress, percentage, close });
            foreach (Control control in new Control[] { this, logo, heading, file, progress, percentage })
                control.Click += delegate { if ((TargetName != null || MessageClickable) && OpenRequested != null) OpenRequested(); };
        }
        public void SetProgress(string title, string name, long amount, long total, bool done, bool retrying)
        {
            TargetName = name;
            MessageClickable = false;
            Cursor = Cursors.Hand;
            heading.Text = title; file.Text = Path.GetFileName(name.Replace('/', Path.DirectorySeparatorChar));
            if (done) { progress.Style = ProgressBarStyle.Continuous; progress.Value = 1000; percentage.Text = "Completado"; }
            else if (total > 0 && !retrying)
            {
                progress.Style = ProgressBarStyle.Continuous;
                progress.Value = (int)Math.Max(0, Math.Min(1000, amount * 1000d / total));
                percentage.Text = (progress.Value / 10).ToString() + "%";
            }
            else { progress.Style = ProgressBarStyle.Marquee; percentage.Text = retrying ? "Reintentando…" : "En curso…"; }
        }
        public void SetMessage(string title, string message, bool clickable = false)
        {
            TargetName = null;
            MessageClickable = clickable;
            Cursor = clickable ? Cursors.Hand : Cursors.Default;
            heading.Text = title;
            file.SetBounds(54, 34, 288, 65);
            file.AutoEllipsis = true;
            file.Text = message;
            foreach (Control control in new Control[] { this, heading, file, progress, percentage }) control.Cursor = clickable ? Cursors.Hand : Cursors.Default;
            progress.Visible = false;
            percentage.Visible = false;
        }
    }

    internal sealed class TrayApp : ApplicationContext
    {
        private readonly string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Baskam", "PygoraSync");
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
        private readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        private readonly Control ui = new Control();
        private readonly NotifyIcon icon;
        private readonly Icon trayIcon;
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly ToolStripMenuItem statusItem = new ToolStripMenuItem("Estado: iniciando") { Enabled = false };
        private readonly ToolStripMenuItem versionItem = new ToolStripMenuItem("Sincronizador instalado · v" + Program.AgentVersion) { Enabled = false };
        private readonly ToolStripMenuItem updateItem = new ToolStripMenuItem("Buscar actualización");
        private readonly ToolStripMenuItem pauseItem = new ToolStripMenuItem("Pausar sincronización");
        private readonly ToolStripMenuItem folderItem = new ToolStripMenuItem("Abrir carpeta de destino") { Enabled = false };
        private readonly ToolStripMenuItem setupItem = new ToolStripMenuItem("Configurar sincronización paso a paso");
        private readonly ToolStripMenuItem logItem = new ToolStripMenuItem("Ver detalles del problema") { Visible = false };
        private readonly Dictionary<string, TransferToast> transferToasts = new Dictionary<string, TransferToast>();
        private readonly HashSet<string> dismissedToasts = new HashSet<string>();
        private readonly HashSet<string> seenIncoming = new HashSet<string>();
        private readonly HashSet<string> completedIncoming = new HashSet<string>();
        private int incomingPollBusy;
        private string lastError = "";
        private DateTime lastErrorLogged = DateTime.MinValue;
        private int pendingTransfers;
        private Choice? applyToRemainingConflicts;
        private Config cfg;
        private volatile bool busy, paused, exiting;
        private volatile bool pendingWizard;
        private DateTime lastBeat = DateTime.MinValue;
        private DateTime nextUpdateCheck = DateTime.MinValue;
        private volatile bool updateCheckBusy;
        private volatile bool automaticUpdateCheckBusy;
        private volatile string pendingUpdatePath;
        private volatile bool pendingUpdateLaunchBlocked;
        private volatile bool pendingUpdateAutoInstall;
        private long pendingUpdateInstallAfterUtcTicks = Int64.MaxValue;
        private DateTime lastTransferReport = DateTime.MinValue;

        public TrayApp()
        {
            Directory.CreateDirectory(dir);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PygoraSyncAgent/" + Program.AgentVersion);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            IntPtr h = ui.Handle;
            menu.Items.Add("Abrir Pygora", null, delegate { OpenPage(); });
            folderItem.Click += delegate { OpenDestinationFolder(); };
            menu.Items.Add(folderItem);
            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());
            setupItem.Click += delegate { RunSyncWizard(); };
            menu.Items.Add(setupItem);
            updateItem.Click += delegate
            {
                if (!String.IsNullOrWhiteSpace(pendingUpdatePath)) { RequestPendingUpdateInstall(); return; }
                if (updateCheckBusy) return;
                CheckForUpdates(true);
            };
            menu.Items.Add(updateItem);
            menu.Items.Add(versionItem);
            logItem.Click += delegate { OpenLog(); };
            menu.Items.Add(logItem);
            menu.Items.Add(new ToolStripSeparator());
            pauseItem.Click += delegate { TogglePause(); };
            menu.Items.Add(pauseItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Salir", null, delegate { ExitThread(); });
            Icon embeddedIcon = Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);
            trayIcon = embeddedIcon == null ? (Icon)SystemIcons.Application.Clone() : (Icon)embeddedIcon.Clone();
            if (embeddedIcon != null) embeddedIcon.Dispose();
            icon = new NotifyIcon { Icon = trayIcon, Visible = true, ContextMenuStrip = menu, Text = "Pygora Bebop · iniciando" };
            icon.DoubleClick += delegate { OpenPage(); };
            timer.Interval = 5000;
            timer.Tick += delegate
            {
                PollIncomingTransfers();
                if (!busy && File.Exists(Path.Combine(dir, "update.request"))) { ExitThread(); return; }
                if (!busy && !updateCheckBusy && !pendingUpdateLaunchBlocked && pendingUpdateAutoInstall && !String.IsNullOrWhiteSpace(pendingUpdatePath) && DateTime.UtcNow.Ticks >= Interlocked.Read(ref pendingUpdateInstallAfterUtcTicks)) { StartPendingUpdate(); return; }
                if (!updateCheckBusy && String.IsNullOrWhiteSpace(pendingUpdatePath) && IsUpdateCheckWindow(DateTime.Now) && DateTime.UtcNow >= nextUpdateCheck) CheckForUpdates(false);
                StartSync();
            };
            timer.Start();
            string path = Path.Combine(dir, "config.json");
            if (File.Exists(path)) LoadConfig(path); else ImportConfig();
        }

        private void Status(string text, bool balloon)
        {
            if (exiting) return;
            Action action = delegate
            {
                statusItem.Text = text.Length > 130 ? text.Substring(0, 127) + "…" : text;
                if (text.StartsWith("Error", StringComparison.OrdinalIgnoreCase) || text.IndexOf("pendiente(s)", StringComparison.OrdinalIgnoreCase) >= 0) logItem.Visible = true;
                else if (text.StartsWith("Sincronización al día", StringComparison.OrdinalIgnoreCase)) logItem.Visible = false;
                string label = "Pygora Bebop · " + text;
                icon.Text = label.Length > 63 ? label.Substring(0, 63) : label;
                if (balloon)
                {
                    string key = "status-" + Guid.NewGuid().ToString("N");
                    ShowToast(key, "Pygora Bebop", text, 1, 1, true);
                }
            };
            if (ui.InvokeRequired) ui.BeginInvoke(action); else action();
        }

        private void ImportConfig()
        {
            string configPath = null;
            bool configAutoDetected = false;
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            try
            {
                string[] found = Directory.Exists(downloads) ? Directory.GetFiles(downloads, "pygora-*-config.json") : new string[0];
                if (found.Length == 1) { configPath = found[0]; configAutoDetected = true; }
            }
            catch { }
            if (String.IsNullOrWhiteSpace(configPath))
            {
                MessageBox.Show("Para iniciar, selecciona el archivo de configuración que descargaste desde la nube de Pygora. Después elegirás la carpeta local que se sincronizará.", "Configurar Pygora Bebop", MessageBoxButtons.OK, MessageBoxIcon.Information);
                using (OpenFileDialog picker = new OpenFileDialog { Title = "Elige el archivo de configuración descargado desde Pygora", Filter = "Configuración Pygora (*.json)|*.json", InitialDirectory = Directory.Exists(downloads) ? downloads : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) })
                {
                    if (picker.ShowDialog() != DialogResult.OK) { Status("configuración pendiente: usa el menú para configurarla", true); return; }
                    configPath = picker.FileName;
                }
            }
            try
            {
                cfg = json.Deserialize<Config>(File.ReadAllText(configPath, Encoding.UTF8));
                if (cfg == null || String.IsNullOrWhiteSpace(cfg.serverUrl) || String.IsNullOrWhiteSpace(cfg.cloudId) || String.IsNullOrWhiteSpace(cfg.token)) throw new Exception("El archivo no contiene una nube válida.");
                MigrateSyncState();
                if (configAutoDetected)
                    MessageBox.Show("Encontré y leí esta configuración en Descargas:\n\n" + Path.GetFileName(configPath) + "\n\nAhora elige la carpeta local que se sincronizará.", "Configurar Pygora Bebop", MessageBoxButtons.OK, MessageBoxIcon.Information);
                PickFolder();
                if (String.IsNullOrWhiteSpace(cfg.folderPath)) { Status("elige una carpeta para terminar la configuración", true); return; }
                RegisterAtLogon();
                MessageBox.Show("Configuración completada.\n\nNube: " + (cfg.cloudName ?? "Pygora") + "\nCarpeta local: " + cfg.folderPath + "\n\nEl sincronizador quedó activo y se iniciará al entrar a Windows. Puedes consultar su estado desde el icono junto al reloj.", "Pygora Bebop", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Status("configuración lista · iniciará con Windows", true);
            }
            catch (Exception ex) { Log(ex.ToString()); MessageBox.Show("No se pudo configurar Pygora: " + ex.Message, "Sincronizador de Pygora Bebop", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private void LoadConfig(string path)
        {
            try
            {
                cfg = json.Deserialize<Config>(File.ReadAllText(path, Encoding.UTF8));
                if (String.IsNullOrWhiteSpace(cfg.serverUrl) || String.IsNullOrWhiteSpace(cfg.cloudId) || String.IsNullOrWhiteSpace(cfg.token)) throw new Exception("La configuración guardada está incompleta.");
                MigrateSyncState();
                if (cfg.agentSetupVersion < 1)
                {
                    setupItem.Text = "Completar configuración de sincronización…";
                    ui.BeginInvoke(new Action(delegate { RunInitialSetup(); }));
                    return;
                }
                if (String.IsNullOrWhiteSpace(cfg.folderPath) || !Directory.Exists(cfg.folderPath)) PickFolder();
                if (!String.IsNullOrWhiteSpace(cfg.folderPath) && Directory.Exists(cfg.folderPath))
                {
                    RegisterAtLogon();
                    folderItem.Enabled = true;
                    setupItem.Text = "Revisar o cambiar sincronización…";
                    Status("Configuración cargada: " + (cfg.cloudName ?? "nube"), true);
                    StartSync();
                }
            }
            catch (Exception ex) { Log(ex.ToString()); ImportConfig(); }
        }

        private void PickFolder()
        {
            PickFolder(false);
        }

        private void PickFolder(bool forceReconcile)
        {
            if (cfg == null) return;
            using (FolderBrowserDialog picker = new FolderBrowserDialog { Description = "Elige la carpeta local para " + (cfg.cloudName ?? "esta nube"), ShowNewFolderButton = false })
            {
                if (!String.IsNullOrWhiteSpace(cfg.folderPath) && Directory.Exists(cfg.folderPath)) picker.SelectedPath = cfg.folderPath;
                if (picker.ShowDialog() != DialogResult.OK) return;
                bool folderChanged = !String.IsNullOrWhiteSpace(cfg.folderPath) && !String.Equals(cfg.folderPath, picker.SelectedPath, StringComparison.OrdinalIgnoreCase);
                if (folderChanged || forceReconcile)
                {
                    string message = folderChanged
                        ? "Se combinarán los archivos de esta carpeta con los de la nube. Si hay dos versiones distintas del mismo archivo, podrás elegir cuál conservar."
                        : "Voy a volver a comparar la carpeta y la nube desde cero. Lo que solo esté en la carpeta se subirá; lo que solo esté en la nube se descargará. Si hay dos versiones distintas con el mismo nombre, podrás elegir cuál conservar. ¿Continuar?";
                    if (MessageBox.Show(message, "Asistente de sincronización de Pygora", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    cfg.state = new Dictionary<string, State>(StringComparer.OrdinalIgnoreCase);
                }
                cfg.folderPath = picker.SelectedPath;
                cfg.syncStateVersion = 2;
                cfg.agentSetupVersion = 1;
                SaveConfig();
                folderItem.Enabled = true;
                setupItem.Text = "Revisar o cambiar sincronización…";
                StartSync();
            }
        }

        private void MigrateSyncState()
        {
            if (cfg.state == null) cfg.state = new Dictionary<string, State>(StringComparer.OrdinalIgnoreCase);
            if (cfg.syncStateVersion < 2)
            {
                // Previous builds could persist an incomplete comparison after a broken transfer.
                // Reconcile once from actual local and cloud contents instead of trusting stale state.
                cfg.state = new Dictionary<string, State>(StringComparer.OrdinalIgnoreCase);
                cfg.syncStateVersion = 2;
                SaveConfig();
            }
        }

        private void RunSyncWizard()
        {
            if (busy)
            {
                pendingWizard = true;
                Status("Deteniendo la transferencia actual para abrir el asistente…", true);
                http.CancelPendingRequests();
                return;
            }
            if (cfg == null) { ImportConfig(); return; }
            PickFolder(true);
        }

        private void RunInitialSetup()
        {
            if (cfg == null) { ImportConfig(); return; }
            MessageBox.Show("La configuración de esta nube ya está cargada. Elige o confirma la carpeta de Windows; después Pygora comparará ambos lados y subirá o descargará lo que falte.", "Primera configuración de Pygora", MessageBoxButtons.OK, MessageBoxIcon.Information);
            PickFolder(true);
        }

        private void RegisterAtLogon()
        {
            object shell = null, shortcut = null;
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                if (String.IsNullOrWhiteSpace(startup)) throw new Exception("Windows no indicó la carpeta de inicio de esta cuenta.");
                Directory.CreateDirectory(startup);
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) throw new Exception("Windows no pudo abrir el creador de accesos directos.");
                shell = Activator.CreateInstance(shellType);
                string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                string[] shortcutPaths = { Path.Combine(startup, "Pygora Bebop Sync.lnk"), Path.Combine(programs, "Sincronizador Pygora Bebop.lnk") };
                foreach (string shortcutPath in shortcutPaths)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath));
                    shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                    Type shortcutType = shortcut.GetType();
                    shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exe });
                    shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(exe) });
                    shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exe + ",0" });
                    shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Sincronizador Pygora Bebop" });
                    shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                    if (Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
                    shortcut = null;
                }
                RegisterOpenProtocol(exe);
            }
            catch (Exception ex) { Log("No se pudo activar el inicio con Windows: " + ex.Message); throw; }
            finally
            {
                if (shortcut != null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
                if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
            }
        }

        private static void RegisterOpenProtocol(string exe)
        {
            using (Microsoft.Win32.RegistryKey protocol = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\pygora-sync"))
            {
                protocol.SetValue("", "URL:Pygora Bebop Sync Protocol");
                protocol.SetValue("URL Protocol", "");
                using (Microsoft.Win32.RegistryKey command = protocol.CreateSubKey(@"shell\open\command"))
                    command.SetValue("", "\"" + exe + "\" --open \"%1\"");
            }
        }

        private void CheckForUpdates(bool manual)
        {
            updateCheckBusy = true;
            if (!manual) automaticUpdateCheckBusy = true;
            if (manual) updateItem.Text = "Buscando actualización…";
            nextUpdateCheck = NextUpdateCheckUtc(DateTime.Now);
            Task.Run(async delegate
            {
                try
                {
                    string releaseUrl = "https://api.github.com/repos/" + Program.GitHubOwner + "/" + Program.GitHubRepository + "/releases/latest";
                    using (HttpResponseMessage response = await http.GetAsync(releaseUrl).ConfigureAwait(false))
                    {
                        if (response.StatusCode == HttpStatusCode.NotFound)
                        {
                            if (manual) { SetUpdateMenuText("Buscar actualización"); Status("No hay una versión publicada para actualizar.", true); }
                            return;
                        }
                        response.EnsureSuccessStatusCode();
                        GitHubRelease release = json.Deserialize<GitHubRelease>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                        Version latest;
                        if (release == null || !Version.TryParse((release.tag_name ?? "").TrimStart('v', 'V'), out latest) || latest <= new Version(Program.AgentVersion))
                        {
                            if (manual) { SetUpdateMenuText("Buscar actualización"); Status("El sincronizador está actualizado · v" + Program.AgentVersion, true); }
                            return;
                        }
                        GitHubReleaseAsset[] assets = release.assets ?? new GitHubReleaseAsset[0];
                        GitHubReleaseAsset binary = assets.FirstOrDefault(x => String.Equals(x.name, "PygoraSyncAgent.exe", StringComparison.OrdinalIgnoreCase));
                        if (binary == null || String.IsNullOrWhiteSpace(binary.browser_download_url)) throw new Exception("El release no contiene PygoraSyncAgent.exe.");
                        string downloaded = Path.Combine(dir, "PygoraSyncAgent-update-" + latest + ".exe");
                        using (HttpResponseMessage download = await http.GetAsync(binary.browser_download_url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                        {
                            download.EnsureSuccessStatusCode();
                            using (Stream source = await download.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            using (FileStream destination = new FileStream(downloaded, FileMode.Create, FileAccess.Write, FileShare.None)) await source.CopyToAsync(destination).ConfigureAwait(false);
                        }
                        string expectedHash = binary.digest;
                        if (String.IsNullOrWhiteSpace(expectedHash))
                        {
                            GitHubReleaseAsset checksum = assets.FirstOrDefault(x => String.Equals(x.name, "PygoraSyncAgent.exe.sha256", StringComparison.OrdinalIgnoreCase));
                            if (checksum != null)
                            {
                                string contents = await http.GetStringAsync(checksum.browser_download_url).ConfigureAwait(false);
                                System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(contents, "[a-fA-F0-9]{64}");
                                if (match.Success) expectedHash = "sha256:" + match.Value;
                            }
                        }
                        string actualHash;
                        using (SHA256 sha = SHA256.Create())
                        using (FileStream stream = File.OpenRead(downloaded)) actualHash = "sha256:" + BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                        if (String.IsNullOrWhiteSpace(expectedHash) || !String.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                        {
                            File.Delete(downloaded);
                            throw new Exception("La firma SHA-256 del instalador no coincide con el release.");
                        }
                        pendingUpdatePath = downloaded;
                        pendingUpdateLaunchBlocked = false;
                        pendingUpdateAutoInstall = !manual;
                        Interlocked.Exchange(ref pendingUpdateInstallAfterUtcTicks, manual ? Int64.MaxValue : DateTime.UtcNow.AddSeconds(10).Ticks);
                        SetUpdateMenuText("Instalar actualización · v" + latest);
                        Status("Actualización v" + latest + " descargada y verificada.", false);
                        ShowToast("update-ready-v" + latest, "Actualización lista · Pygora", "Pulsa aquí para instalar v" + latest, 1, 1, true);
                    }
                }
                catch (Exception ex)
                {
                    nextUpdateCheck = NextUpdateCheckUtc(DateTime.Now);
                    Log("Actualización automática: " + ex);
                    if (manual) SetUpdateMenuText("Buscar actualización");
                    Status("Error al buscar o instalar una actualización; se volverá a intentar.", false);
                }
                finally { updateCheckBusy = false; automaticUpdateCheckBusy = false; }
            });
        }

        private void SetUpdateMenuText(string text)
        {
            if (exiting || ui.IsDisposed) return;
            Action update = delegate { if (!exiting && !updateItem.IsDisposed) updateItem.Text = text; };
            try { if (ui.InvokeRequired) ui.BeginInvoke(update); else update(); } catch { }
        }

        private static bool IsUpdateCheckWindow(DateTime localTime)
        {
            return localTime.DayOfWeek >= DayOfWeek.Monday && localTime.DayOfWeek <= DayOfWeek.Friday &&
                localTime.TimeOfDay >= new TimeSpan(8, 0, 0) && localTime.TimeOfDay < new TimeSpan(17, 30, 0);
        }

        private static DateTime NextUpdateCheckUtc(DateTime localTime)
        {
            DateTime next = localTime.AddMinutes(10);
            if (IsUpdateCheckWindow(next)) return next.ToUniversalTime();
            DateTime nextMorning = localTime.Date.AddDays(1);
            while (nextMorning.DayOfWeek == DayOfWeek.Saturday || nextMorning.DayOfWeek == DayOfWeek.Sunday)
                nextMorning = nextMorning.AddDays(1);
            return nextMorning.AddHours(8).ToUniversalTime();
        }

        private void StartPendingUpdate()
        {
            if (busy || exiting || String.IsNullOrWhiteSpace(pendingUpdatePath)) return;
            string downloaded = pendingUpdatePath;
            string installedExe = Path.Combine(dir, "PygoraSyncAgent.exe");
            if (!File.Exists(downloaded))
            {
                pendingUpdatePath = null;
                pendingUpdateLaunchBlocked = false;
                pendingUpdateAutoInstall = false;
                SetUpdateMenuText("Buscar actualización");
                Status("Windows o el antivirus quitó el archivo de actualización. El sincronizador sigue en v" + Program.AgentVersion + "; vuelve a buscar la actualización o consulta el registro.", true);
                return;
            }
            try
            {
                Status("Actualización verificada; el sincronizador se reiniciará…", true);
                Process.Start(new ProcessStartInfo { FileName = downloaded, Arguments = "--replace \"" + installedExe + "\" " + Process.GetCurrentProcess().Id + " --silent", WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
                pendingUpdatePath = null;
                pendingUpdateLaunchBlocked = false;
                pendingUpdateAutoInstall = false;
                ExitThread();
            }
            catch (Win32Exception ex)
            {
                pendingUpdateLaunchBlocked = true;
                pendingUpdateAutoInstall = false;
                Log("Windows impidió iniciar el actualizador descargado (código " + ex.NativeErrorCode + "): " + ex);
                SetUpdateMenuText("Reintentar instalación de actualización");
                Status("Windows o el antivirus bloqueó la actualización. Pygora sigue en v" + Program.AgentVersion + " y continuará sincronizando. Revisa el historial de protección del antivirus; no desactives la protección.", true);
            }
            catch (Exception ex)
            {
                pendingUpdateLaunchBlocked = true;
                pendingUpdateAutoInstall = false;
                Log("No se pudo iniciar el actualizador: " + ex);
                SetUpdateMenuText("Reintentar instalación de actualización");
                Status("No se pudo iniciar la actualización. Pygora sigue en v" + Program.AgentVersion + " y continuará sincronizando. Consulta el registro para ver el motivo.", true);
            }
        }

        private void RequestPendingUpdateInstall()
        {
            if (String.IsNullOrWhiteSpace(pendingUpdatePath)) return;
            pendingUpdateLaunchBlocked = false;
            pendingUpdateAutoInstall = true;
            Interlocked.Exchange(ref pendingUpdateInstallAfterUtcTicks, DateTime.UtcNow.Ticks);
            if (busy)
            {
                Status("La actualización se instalará al terminar la transferencia actual.", false);
                return;
            }
            StartPendingUpdate();
        }

        private void SaveConfig()
        {
            string file = Path.Combine(dir, "config.json"), temp = Path.Combine(dir, "config.tmp");
            File.WriteAllText(temp, json.Serialize(cfg), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
        }

        private void OpenPage()
        {
            try
            {
                if (FocusOpenPygoraWindow()) return;
                string[] roots = new string[] {
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar")
                };
                List<string> shortcuts = new List<string>();
                foreach (string root in roots)
                {
                    if (String.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                    try { shortcuts.AddRange(Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories).Where(path => Path.GetFileNameWithoutExtension(path).IndexOf("Pygora", StringComparison.OrdinalIgnoreCase) >= 0)); }
                    catch { }
                }
                foreach (string shortcut in shortcuts.OrderBy(path => Path.GetFileNameWithoutExtension(path).Equals("Pygora Bebop", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
                {
                    try { Process.Start(new ProcessStartInfo(shortcut) { UseShellExecute = true }); return; }
                    catch { }
                }
                string address = cfg == null || String.IsNullOrWhiteSpace(cfg.serverUrl) ? "https://baskam.pygora-bebop.ts.net/" : cfg.serverUrl;
                Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
            }
            catch (Exception ex) { Status("no se pudo abrir Pygora: " + ex.Message, true); }
        }

        private void OpenPreviewPage(string name, string transferId)
        {
            if (cfg == null || String.IsNullOrWhiteSpace(name)) return;
            try
            {
                Uri origin = new Uri(cfg.serverUrl);
                if (origin.Scheme != Uri.UriSchemeHttps && origin.Scheme != Uri.UriSchemeHttp) return;
                string address = origin.GetLeftPart(UriPartial.Authority) + "/?pygoraCloud=" + Uri.EscapeDataString(cfg.cloudId)
                    + "&pygoraFile=" + Uri.EscapeDataString(name);
                if (!String.IsNullOrEmpty(transferId)) address += "&pygoraTransfer=" + Uri.EscapeDataString(transferId);
                // Launch through the installed Pygora PWA protocol handler. Its
                // navigate-existing policy reuses the desktop window when present.
                string route = "web+pygora://open?cloud=" + Uri.EscapeDataString(cfg.cloudId)
                    + "&file=" + Uri.EscapeDataString(name)
                    + (String.IsNullOrEmpty(transferId) ? "" : "&transfer=" + Uri.EscapeDataString(transferId));
                Process.Start(new ProcessStartInfo(route) { UseShellExecute = true });
            }
            catch
            {
                try
                {
                    Uri origin = new Uri(cfg.serverUrl);
                    string address = origin.GetLeftPart(UriPartial.Authority) + "/?pygoraCloud=" + Uri.EscapeDataString(cfg.cloudId) + "&pygoraFile=" + Uri.EscapeDataString(name);
                    if (!String.IsNullOrEmpty(transferId)) address += "&pygoraTransfer=" + Uri.EscapeDataString(transferId);
                    Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
                }
                catch (Exception ex) { Status("No se pudo abrir la vista previa: " + ex.Message, true); }
            }
        }
        private void TogglePause() { paused = !paused; pauseItem.Text = paused ? "Reanudar sincronización" : "Pausar sincronización"; Status(paused ? "sincronización pausada" : "sincronización reanudada", true); if (!paused) StartSync(); }

        private void OpenLog()
        {
            try
            {
                string path = Path.Combine(dir, "sync.log");
                if (!File.Exists(path)) File.WriteAllText(path, "Pygora aún no ha registrado errores.", Encoding.UTF8);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { Status("Error al abrir el registro: " + ex.Message, true); }
        }

        private void OpenDestinationFolder()
        {
            try
            {
                if (cfg == null || String.IsNullOrWhiteSpace(cfg.folderPath) || !Directory.Exists(cfg.folderPath))
                {
                    Status("No se encuentra la carpeta de destino; usa Configurar nube o elegir carpeta.", true);
                    return;
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + cfg.folderPath + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Status("No se pudo abrir la carpeta: " + ex.Message, true); }
        }

        private static bool FocusOpenPygoraWindow()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hwnd, IntPtr unused)
            {
                if (!IsWindowVisible(hwnd)) return true;
                StringBuilder title = new StringBuilder(512);
                GetWindowText(hwnd, title, title.Capacity);
                if (title.Length == 0 || title.ToString().IndexOf("Pygora", StringComparison.OrdinalIgnoreCase) < 0) return true;
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                try
                {
                    using (Process process = Process.GetProcessById((int)pid))
                    {
                        string name = process.ProcessName;
                        if (!name.Equals("chrome", StringComparison.OrdinalIgnoreCase) && !name.Equals("msedge", StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    found = hwnd;
                    return false;
                }
                catch { return true; }
            }, IntPtr.Zero);
            if (found == IntPtr.Zero) return false;
            if (IsIconic(found)) ShowWindow(found, 9);
            else ShowWindow(found, 5);
            BringWindowToTop(found);
            bool activated = SetForegroundWindow(found);
            return activated || GetForegroundWindow() == found;
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

        private void StartSync()
        {
            if (exiting || paused || busy || automaticUpdateCheckBusy || (pendingUpdateAutoInstall && !String.IsNullOrWhiteSpace(pendingUpdatePath)) || cfg == null || String.IsNullOrWhiteSpace(cfg.folderPath) || !Directory.Exists(cfg.folderPath)) return;
            busy = true;
            Task.Run(delegate
            {
                try { Sync(); if (pendingTransfers == 0) lastError = ""; }
                catch (Exception ex)
                {
                    if (!pendingWizard) ReportSyncError(ex);
                }
                finally
                {
                    busy = false;
                    if (pendingWizard)
                    {
                        pendingWizard = false;
                        if (!exiting) ui.BeginInvoke(new Action(delegate { RunSyncWizard(); }));
                    }
                }
            });
        }

        private void Sync()
        {
            applyToRemainingConflicts = null;
            CleanupLegacyPygoraTemps();
            Heartbeat();
            ProcessTransferCommands();
            HashSet<string> interruptedDownloads = new HashSet<string>(GetTransferInfo().Where(x => x.interrupted && x.direction == "download" && !x.retryRequested && !x.deleteRequested).Select(x => x.name), StringComparer.OrdinalIgnoreCase);
            List<RemoteFile> remote = GetFiles();
            List<DeletedFile> deletions = json.Deserialize<List<DeletedFile>>(http.GetStringAsync(Api("/api/deletions?cloud=" + Uri.EscapeDataString(cfg.cloudId))).GetAwaiter().GetResult()) ?? new List<DeletedFile>();
            Dictionary<string, DeletedFile> deletedMap = deletions.ToDictionary(x => x.name, StringComparer.OrdinalIgnoreCase);
            Dictionary<string, LocalFile> local = Scan();
            Dictionary<string, RemoteFile> remoteMap = remote.ToDictionary(x => x.name, StringComparer.OrdinalIgnoreCase);
            HashSet<string> names = new HashSet<string>(local.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (RemoteFile f in remote) names.Add(f.name);
            Dictionary<string, State> old = cfg.state ?? new Dictionary<string, State>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> failedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Upload local additions and edits before bulk downloads so a newly dropped,
            // small file reaches the cloud without waiting behind the initial download queue.
            List<string> syncOrder = names.OrderBy(x =>
            {
                LocalFile localFile; RemoteFile remoteFile; State previous;
                bool hasLocal = local.TryGetValue(x, out localFile), hasRemote = remoteMap.TryGetValue(x, out remoteFile), known = old.TryGetValue(x, out previous);
                if (hasLocal && !hasRemote) return 0;
                if (hasLocal && hasRemote && known && previous.local != localFile.signature) return 0;
                return 1;
            }).ThenBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            for (int syncIndex = 0; syncIndex < syncOrder.Count; syncIndex++)
            {
                string name = syncOrder[syncIndex];
                if (pendingWizard) break;
                if (pendingUpdateAutoInstall && !String.IsNullOrWhiteSpace(pendingUpdatePath))
                {
                    for (int remaining = syncIndex; remaining < syncOrder.Count; remaining++) failedNames.Add(syncOrder[remaining]);
                    break;
                }
                try
                {
                    if (interruptedDownloads.Contains(name)) { failedNames.Add(name); continue; }
                    LocalFile l; RemoteFile r; State prior;
                    bool hasLocal = local.TryGetValue(name, out l), hasRemote = remoteMap.TryGetValue(name, out r), known = old.TryGetValue(name, out prior);
                    if (hasLocal && !hasRemote)
                    {
                        DeletedFile deleted;
                        if (deletedMap.TryGetValue(name, out deleted) && MatchesDeletion(deleted, l))
                        {
                            FileInfo current = new FileInfo(l.path);
                            if (current.Exists && current.Length == l.size && new DateTimeOffset(current.LastWriteTimeUtc).ToUnixTimeMilliseconds() == l.modified) DeleteLocal(name);
                            continue;
                        }
                        if (known && prior.local == l.signature) DeleteLocal(name); else Upload(l, false);
                        continue;
                    }
                    if (!hasLocal && hasRemote)
                    {
                        if (known && prior.remote == RemoteSig(r)) DeleteRemote(r); else Download(r);
                        continue;
                    }
                    if (!hasLocal || !hasRemote) continue;
                    string ls = l.signature, rs = RemoteSig(r);
                    if (!known)
                    {
                        if (l.size != r.size || Math.Abs(l.modified - RemoteModified(r)) > 2500) Resolve(l, r);
                    }
                    else
                    {
                        bool lc = prior.local != ls, rc = prior.remote != rs;
                        if (lc && !rc) Upload(l, true);
                        else if (!lc && rc) Download(r);
                        else if (lc && rc) Resolve(l, r);
                    }
                }
                catch (TransferCancelledException) { failedNames.Add(name); }
                catch (Exception ex) { if (pendingWizard) break; failedNames.Add(name); ReportSyncError(ex); }
            }

            if (pendingWizard) return;

            if (!pendingUpdateAutoInstall || String.IsNullOrWhiteSpace(pendingUpdatePath)) SyncFolders();
            remote = GetFiles();
            local = Scan();
            HashSet<string> localNames = new HashSet<string>(local.Keys, StringComparer.OrdinalIgnoreCase);
            HashSet<string> remoteNames = new HashSet<string>(remote.Select(x => x.name), StringComparer.OrdinalIgnoreCase);
            foreach (string name in localNames) if (!remoteNames.Contains(name)) failedNames.Add(name);
            foreach (string name in remoteNames) if (!localNames.Contains(name)) failedNames.Add(name);
            Dictionary<string, State> next = new Dictionary<string, State>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, LocalFile> f in local) if (!failedNames.Contains(f.Key)) next[f.Key] = new State { local = f.Value.signature };
            foreach (RemoteFile f in remote)
            {
                if (failedNames.Contains(f.name)) continue;
                State item;
                if (!next.TryGetValue(f.name, out item)) next[f.name] = new State { remote = RemoteSig(f) };
                else item.remote = RemoteSig(f);
            }
            foreach (string failed in failedNames) { State previous; if (old.TryGetValue(failed, out previous)) next[failed] = previous; }
            cfg.state = next;
            SaveConfig();
            pendingTransfers = failedNames.Count;
            Status(pendingTransfers == 0 ? "Sincronización al día · " + local.Count + " archivos · " + DateTime.Now.ToString("HH:mm") : pendingTransfers + " archivo(s) pendiente(s); reintento automático", false);
        }

        private void ReportSyncError(Exception ex)
        {
            string message = "Error de sincronización: " + DescribeError(ex);
            bool notify = !String.Equals(lastError, message, StringComparison.Ordinal);
            if (notify || (DateTime.Now - lastErrorLogged).TotalMinutes >= 5)
            {
                Log(ex.ToString());
                lastErrorLogged = DateTime.Now;
            }
            lastError = message;
            Status(message, notify);
        }

        private Dictionary<string, LocalFile> Scan()
        {
            Dictionary<string, LocalFile> result = new Dictionary<string, LocalFile>(StringComparer.OrdinalIgnoreCase);
            string root = cfg.folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string leaf = Path.GetFileName(path);
                // The server streams incoming uploads into the cloud folder first and
                // renames them to their final name only after the upload completes.
                // These temporary artifacts must never be synchronized as user files.
                if (leaf.StartsWith(".traspaso-upload-", StringComparison.OrdinalIgnoreCase)
                    || leaf.EndsWith(".pygora-tmp", StringComparison.OrdinalIgnoreCase)
                    || Path.GetExtension(leaf).Equals(".tmp", StringComparison.OrdinalIgnoreCase)
                    || leaf.StartsWith("%", StringComparison.Ordinal)) continue;
                string name = path.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
                if (!SafePath(name)) throw new Exception("Nombre no compatible con Windows: " + name);
                FileInfo f = new FileInfo(path);
                long modified = new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                long created = new DateTimeOffset(f.CreationTimeUtc).ToUnixTimeMilliseconds();
                result[name] = new LocalFile { name = name, path = path, size = f.Length, modified = modified, created = created, signature = f.Length + ":" + modified };
            }
            return result;
        }

        private void CleanupLegacyPygoraTemps()
        {
            try
            {
                foreach (string path in Directory.GetFiles(cfg.folderPath, "*.pygora-tmp", SearchOption.AllDirectories))
                {
                    try { File.Delete(path); }
                    catch (Exception ex) { Log("No se pudo quitar un temporal antiguo " + path + ": " + ex.Message); }
                }
            }
            catch (Exception ex) { Log("No se pudieron revisar los temporales antiguos: " + ex.Message); }
        }

        private string MarkedRelativeName(string name)
        {
            int slash = name.LastIndexOf('/'); string directory = slash >= 0 ? name.Substring(0, slash + 1) : ""; string leaf = slash >= 0 ? name.Substring(slash + 1) : name;
            return directory + "%" + leaf;
        }
        private string MarkLocalInterrupted(LocalFile file)
        {
            string directory = Path.GetDirectoryName(file.path), leaf = Path.GetFileName(file.path), markedLeaf = "%" + leaf;
            string target = Path.Combine(directory, markedLeaf);
            if (File.Exists(target))
            {
                string extension = Path.GetExtension(leaf), stem = Path.GetFileNameWithoutExtension(leaf);
                for (int copy = 1; ; copy++) { markedLeaf = "%" + stem + " (" + copy + ")" + extension; target = Path.Combine(directory, markedLeaf); if (!File.Exists(target)) break; }
            }
            File.Move(file.path, target);
            string relativeDirectory = Path.GetDirectoryName(file.name) ?? "";
            return String.IsNullOrEmpty(relativeDirectory) ? markedLeaf : relativeDirectory.Replace('\\', '/') + "/" + markedLeaf;
        }
        private List<TransferInfo> GetTransferInfo()
        {
            try { return json.Deserialize<List<TransferInfo>>(http.GetStringAsync(Api("/api/transfers?cloud=" + Uri.EscapeDataString(cfg.cloudId))).GetAwaiter().GetResult()) ?? new List<TransferInfo>(); }
            catch { return new List<TransferInfo>(); }
        }
        private void AcknowledgeTransferCommand(TransferInfo item, bool retryRequested)
        {
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, Api("/api/clouds/" + Uri.EscapeDataString(cfg.cloudId) + "/transfers/ack")))
            {
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", cfg.token);
                req.Content = new StringContent(json.Serialize(new { name = item.name, direction = item.direction, retryRequested = retryRequested }), Encoding.UTF8, "application/json");
                using (HttpResponseMessage response = http.SendAsync(req).GetAwaiter().GetResult()) response.EnsureSuccessStatusCode();
            }
        }
        private void ProcessTransferCommands()
        {
            HashSet<string> usedNames = new HashSet<string>(GetFiles().Select(x => x.name), StringComparer.OrdinalIgnoreCase);
            foreach (TransferInfo item in GetTransferInfo().Where(x => x.interrupted && (x.retryRequested || x.deleteRequested)))
            {
                string markedName = String.IsNullOrWhiteSpace(item.markedName) ? MarkedRelativeName(item.name) : item.markedName;
                string markedPath = Path.Combine(cfg.folderPath, markedName.Replace('/', Path.DirectorySeparatorChar));
                string originalPath = Path.Combine(cfg.folderPath, item.name.Replace('/', Path.DirectorySeparatorChar));
                if (item.direction == "upload" && item.deleteRequested)
                {
                    if (File.Exists(markedPath)) File.Delete(markedPath);
                    AcknowledgeTransferCommand(item, false);
                }
                else if (item.retryRequested)
                {
                    if (item.direction == "upload" && File.Exists(markedPath))
                    {
                        string retryName = item.name, retryPath = originalPath;
                        if (File.Exists(originalPath) || usedNames.Contains(retryName))
                        {
                            int slash = retryName.LastIndexOf('/'); string folder = slash >= 0 ? retryName.Substring(0, slash + 1) : ""; string leaf = slash >= 0 ? retryName.Substring(slash + 1) : retryName;
                            string extension = Path.GetExtension(leaf), stem = Path.GetFileNameWithoutExtension(leaf);
                            for (int copy = 1; ; copy++) { retryName = folder + stem + " (" + copy + ")" + extension; retryPath = Path.Combine(cfg.folderPath, retryName.Replace('/', Path.DirectorySeparatorChar)); if (!File.Exists(retryPath) && !usedNames.Contains(retryName)) break; }
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(retryPath)); File.Move(markedPath, retryPath); usedNames.Add(retryName);
                    }
                    AcknowledgeTransferCommand(item, true);
                }
            }
        }

        private List<RemoteFile> GetFiles() { return json.Deserialize<List<RemoteFile>>(http.GetStringAsync(Api("/api/files?cloud=" + Uri.EscapeDataString(cfg.cloudId))).GetAwaiter().GetResult()) ?? new List<RemoteFile>(); }

        private void Heartbeat()
        {
            if ((DateTime.UtcNow - lastBeat).TotalSeconds < 30) return;
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, Api("/api/clouds/" + Uri.EscapeDataString(cfg.cloudId) + "/heartbeat")))
            {
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", cfg.token);
                req.Headers.Add("X-Pygora-Agent", "1");
                using (HttpResponseMessage res = http.SendAsync(req).GetAwaiter().GetResult()) res.EnsureSuccessStatusCode();
            }
            lastBeat = DateTime.UtcNow;
        }

        private void SyncFolders()
        {
            List<RemoteFolder> remote = json.Deserialize<List<RemoteFolder>>(http.GetStringAsync(Api("/api/folders?cloud=" + Uri.EscapeDataString(cfg.cloudId))).GetAwaiter().GetResult()) ?? new List<RemoteFolder>();
            HashSet<string> local = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in Directory.GetDirectories(cfg.folderPath, "*", SearchOption.AllDirectories))
                local.Add(path.Substring(cfg.folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/'));
            HashSet<string> remoteSet = new HashSet<string>(remote.Select(x => x.name), StringComparer.OrdinalIgnoreCase);
            List<string> createRemote = local.Where(x => !remoteSet.Contains(x)).ToList(), createLocal = remoteSet.Where(x => !local.Contains(x)).ToList();
            if (createRemote.Count > 0)
            {
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, Api("/api/folders/sync?cloud=" + Uri.EscapeDataString(cfg.cloudId))))
                {
                    req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", cfg.token);
                    req.Content = new StringContent(json.Serialize(new { create = createRemote, remove = new string[0] }), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage res = http.SendAsync(req).GetAwaiter().GetResult()) res.EnsureSuccessStatusCode();
                }
            }
            foreach (string name in createLocal) Directory.CreateDirectory(Path.Combine(cfg.folderPath, name.Replace('/', Path.DirectorySeparatorChar)));
        }

        private sealed class ProgressStreamContent : HttpContent
        {
            private readonly Stream source;
            private readonly long length;
            private readonly Action<long, long> progress;
            public ProgressStreamContent(Stream source, long length, Action<long, long> progress)
            {
                this.source = source; this.length = length; this.progress = progress;
                Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            }
            protected override async Task SerializeToStreamAsync(Stream target, TransportContext context)
            {
                byte[] buffer = new byte[1024 * 1024]; long sent = 0; DateTime last = DateTime.MinValue; int read;
                while ((read = await source.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer, 0, read).ConfigureAwait(false); sent += read;
                    if ((DateTime.UtcNow - last).TotalMilliseconds >= 400 || sent >= length) { progress(sent, length); last = DateTime.UtcNow; }
                }
                progress(sent, length);
            }
            protected override bool TryComputeLength(out long value) { value = length; return true; }
        }

        private bool ReportTransferProgress(string name, string direction, long transferred, long total, bool done = false, bool cancelled = false, string markedName = null, bool force = false)
        {
            if (cfg == null || String.IsNullOrWhiteSpace(cfg.cloudId) || String.IsNullOrWhiteSpace(cfg.token)) return false;
            if (!force && !done && !cancelled && (DateTime.UtcNow - lastTransferReport).TotalMilliseconds < 900) return false;
            lastTransferReport = DateTime.UtcNow;
            try
            {
                string url = Api("/api/clouds/" + Uri.EscapeDataString(cfg.cloudId) + "/transfers");
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", cfg.token);
                    req.Content = new StringContent(json.Serialize(new { name = name, direction = direction, received = transferred, total = total, done = done, cancelled = cancelled, markedName = markedName }), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage response = http.SendAsync(req).GetAwaiter().GetResult())
                    {
                        if (!response.IsSuccessStatusCode) return false;
                        Dictionary<string, object> data = json.Deserialize<Dictionary<string, object>>(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                        object requested; return data != null && data.TryGetValue("cancelRequested", out requested) && requested is bool && (bool)requested;
                    }
                }
            }
            catch { return false; }
        }

        private void Upload(LocalFile file, bool replace)
        {
            Status("Subiendo " + Path.GetFileName(file.name) + "…", false);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    string route = replace ? "/api/files/" + EncodeId(file.name) + "?cloud=" + Uri.EscapeDataString(cfg.cloudId) : "/api/files?name=" + Uri.EscapeDataString(file.name) + "&cloud=" + Uri.EscapeDataString(cfg.cloudId);
                    using (HttpRequestMessage req = new HttpRequestMessage(replace ? HttpMethod.Put : HttpMethod.Post, Api(route)))
                    // Let design apps save or atomically replace a file while its bytes
                    // are being sent. Sharing write access avoids Adobe's -54 lock error.
                    using (FileStream stream = new FileStream(file.path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        req.Content = new ProgressStreamContent(stream, file.size, delegate(long sent, long total) { ShowUploadProgress(file.name, sent, total); });
                        req.Headers.Add("X-File-Last-Modified", file.modified.ToString());
                        if (file.created > 0) req.Headers.Add("X-File-Created", file.created.ToString());
                        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", cfg.token);
                        req.Headers.Add("X-Pygora-Sync", "1");
                        using (HttpResponseMessage res = http.SendAsync(req).GetAwaiter().GetResult())
                        {
                            if ((int)res.StatusCode == 410)
                            {
                                ReportTransferProgress(file.name, "upload", file.size, file.size, false, true);
                                CloseDownloadProgress();
                                Status("Se respetó la eliminación de " + Path.GetFileName(file.name), false);
                                return;
                            }
                            res.EnsureSuccessStatusCode();
                        }
                    }
                    ReportTransferProgress(file.name, "upload", file.size, file.size, true);
                    // FileShare.Delete lets Explorer remove/rename a file during an upload.
                    // If that happened, remove the just-sent copy instead of restoring it on the next scan.
                    if (DeleteUploadedCopyIfSourceDisappeared(file)) { CloseDownloadProgress(); return; }
                    FinishLocalToast(file.name, "Archivo enviado · " + cfg.cloudName);
                    Status("Archivo enviado: " + file.name, false);
                    return;
                }
                catch (HttpRequestException ex)
                {
                    if (ContainsTransferCancellation(ex) || ReportTransferProgress(file.name, "upload", 0, file.size, false, false, null, true)) { string markedName = MarkLocalInterrupted(file); ReportTransferProgress(file.name, "upload", 0, file.size, false, true, markedName); CloseDownloadProgress(); Status("Subida cancelada · “" + Path.GetFileName(file.name) + "” quedó marcada para reintentar.", false); return; }
                    if (pendingWizard) { ReportTransferProgress(file.name, "upload", 0, file.size, false, true); CloseDownloadProgress(); return; }
                    if (!replace && ex.Message.IndexOf("409", StringComparison.OrdinalIgnoreCase) >= 0 && RemoteAlreadyHas(file))
                    {
                        if (!DeleteUploadedCopyIfSourceDisappeared(file)) ReportTransferProgress(file.name, "upload", file.size, file.size, true);
                        CloseDownloadProgress(); return;
                    }
                    if (attempt >= 4) { ReportTransferProgress(file.name, "upload", 0, file.size, false, true); CloseDownloadProgress(); throw; }
                    Status("Conexión interrumpida al subir " + Path.GetFileName(file.name) + "; reintentando…", false);
                    Thread.Sleep(attempt * 2000);
                }
                catch (Exception ex)
                {
                    if (ContainsTransferCancellation(ex) || ReportTransferProgress(file.name, "upload", 0, file.size, false, false, null, true))
                    {
                        string markedName = MarkLocalInterrupted(file);
                        ReportTransferProgress(file.name, "upload", 0, file.size, false, true, markedName);
                        CloseDownloadProgress(); Status("Subida cancelada · “" + Path.GetFileName(file.name) + "” quedó marcada para reintentar.", false); return;
                    }
                    if (pendingWizard) { ReportTransferProgress(file.name, "upload", 0, file.size, false, true); CloseDownloadProgress(); return; }
                    if (!IsRetryableTransferError(ex) || attempt >= 4) { ReportTransferProgress(file.name, "upload", 0, file.size, false, true); CloseDownloadProgress(); throw; }
                    Status("Conexión interrumpida al subir " + Path.GetFileName(file.name) + "; reintentando…", false);
                    Thread.Sleep(attempt * 2000);
                }
            }
        }

        private void Download(RemoteFile file)
        {
            string target = Path.Combine(cfg.folderPath, file.name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string temp = target + ".tmp";
            for (int attempt = 1; ; attempt++)
            {
                long expected = -1;
                try
                {
                    using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, Api("/api/files/" + Uri.EscapeDataString(file.id) + "?cloud=" + Uri.EscapeDataString(cfg.cloudId))))
                    using (HttpResponseMessage response = http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                    {
                        response.EnsureSuccessStatusCode();
                        expected = response.Content.Headers.ContentLength ?? -1;
                        ShowDownloadProgress(file.name, 0, expected, false);
                        using (Stream input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                        using (FileStream output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024, true))
                        {
                            byte[] buffer = new byte[1024 * 1024];
                            long copied = 0;
                            DateTime lastUpdate = DateTime.MinValue;
                            int read;
                            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                output.Write(buffer, 0, read);
                                copied += read;
                                if ((DateTime.Now - lastUpdate).TotalMilliseconds >= 500 || copied == expected)
                                {
                                    ShowDownloadProgress(file.name, copied, expected, false);
                                    lastUpdate = DateTime.Now;
                                }
                            }
                            if (expected >= 0 && output.Length != expected) throw new IOException("La descarga quedó incompleta; se intentará de nuevo.");
                        }
                    }
                    if (File.Exists(target)) { try { File.Replace(temp, target, null); } catch { File.Delete(target); File.Move(temp, target); } } else File.Move(temp, target);
                    File.SetLastWriteTimeUtc(target, DateTimeOffset.FromUnixTimeMilliseconds((long)RemoteModified(file)).UtcDateTime);
                    ReportTransferProgress(file.name, "download", expected, expected, true);
                    FinishLocalToast(file.name, "Archivo recibido · " + cfg.cloudName);
                    Status("Archivo recibido: " + file.name, false);
                    return;
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                    if (ContainsTransferCancellation(ex) || ReportTransferProgress(file.name, "download", 0, expected, false, false, null, true)) { ReportTransferProgress(file.name, "download", 0, expected, false, true); CloseDownloadProgress(); Status("Descarga cancelada · “" + Path.GetFileName(file.name) + "” quedó marcada para reintentar.", false); return; }
                    if (pendingWizard) { ReportTransferProgress(file.name, "download", 0, expected, false, true); CloseDownloadProgress(); return; }
                    if (!IsRetryableTransferError(ex) || attempt >= 4) { ReportTransferProgress(file.name, "download", 0, expected, false, true); CloseDownloadProgress(); throw; }
                    ShowDownloadProgress(file.name, 0, -1, true);
                    Status("Conexión interrumpida al descargar " + Path.GetFileName(file.name) + "; reintentando…", false);
                    Thread.Sleep(attempt * 2000);
                }
            }
        }

        private bool RemoteAlreadyHas(LocalFile file)
        {
            try
            {
                RemoteFile match = GetFiles().FirstOrDefault(x => String.Equals(x.name, file.name, StringComparison.OrdinalIgnoreCase));
                return match != null && match.size == file.size && Math.Abs(RemoteModified(match) - file.modified) < 5000;
            }
            catch { return false; }
        }

        private static bool IsRetryableTransferError(Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException)
                if (current is HttpRequestException || current is IOException || current is WebException || current is System.Net.Sockets.SocketException || current is TaskCanceledException) return true;
            return false;
        }
        private static bool ContainsTransferCancellation(Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException) if (current is TransferCancelledException) return true;
            return false;
        }

        private void OnUi(Action action)
        {
            if (exiting || ui.IsDisposed) return;
            try { if (ui.InvokeRequired) ui.Invoke(action); else action(); } catch (InvalidOperationException) { }
        }
        private void PlaceToasts()
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea; int bottom = area.Bottom - 12;
            foreach (TransferToast toast in transferToasts.Values.Reverse())
            {
                toast.Location = new Point(area.Right - toast.Width - 12, bottom - toast.Height);
                bottom -= toast.Height + 8;
            }
        }
        private void RemoveToast(string key, bool dismissed)
        {
            TransferToast toast;
            if (dismissed) dismissedToasts.Add(key);
            if (transferToasts.TryGetValue(key, out toast)) { transferToasts.Remove(key); toast.Close(); toast.Dispose(); PlaceToasts(); }
        }
        private void ShowToast(string key, string title, string name, long amount, long total, bool done = false, bool retrying = false)
        {
            bool updateNotification = key.StartsWith("update-ready-");
            bool messageNotification = key.StartsWith("status-") || updateNotification;
            OnUi(delegate
            {
                if (dismissedToasts.Contains(key)) return;
                TransferToast toast;
                if (transferToasts.TryGetValue(key, out toast) && Equals(toast.Tag, "done") && !done) { RemoveToast(key, false); toast = null; }
                if (toast == null && !transferToasts.ContainsKey(key))
                {
                    toast = new TransferToast(trayIcon); transferToasts[key] = toast;
                    toast.Dismissed += delegate { RemoveToast(key, true); };
                    toast.OpenRequested += delegate
                    {
                        if (updateNotification) RequestPendingUpdateInstall();
                        else OpenPreviewPage(toast.TargetName, key.StartsWith("incoming:") ? key : null);
                    };
                    if (messageNotification) toast.SetMessage(title, name, updateNotification);
                    else toast.SetProgress(title, name, amount, total, done, retrying);
                    PlaceToasts(); toast.ShowBanner(); System.Media.SystemSounds.Asterisk.Play();
                }
                else if (messageNotification) toast.SetMessage(title, name, updateNotification);
                else toast.SetProgress(title, name, amount, total, done, retrying);
                if (done)
                {
                    toast.Tag = "done";
                    TransferToast completedToast = toast;
                    System.Windows.Forms.Timer delay = new System.Windows.Forms.Timer { Interval = key.StartsWith("status-") ? 4500 : (updateNotification ? 20000 : 15000) };
                    delay.Tick += delegate { delay.Stop(); delay.Dispose(); TransferToast current; if (transferToasts.TryGetValue(key, out current) && current == completedToast) RemoveToast(key, false); };
                    delay.Start();
                }
            });
        }
        private void ShowDownloadProgress(string name, long received, long total, bool retrying)
        {
            if (ReportTransferProgress(name, "download", received, total)) throw new TransferCancelledException();
            ShowToast("local", "Descargando · " + (cfg == null ? "Pygora" : cfg.cloudName), name, received, total, false, retrying);
        }
        private void ShowUploadProgress(string name, long sent, long total)
        {
            if (ReportTransferProgress(name, "upload", sent, total)) throw new TransferCancelledException();
            ShowToast("local", "Subiendo · " + (cfg == null ? "Pygora" : cfg.cloudName), name, sent, total);
        }
        private void FinishLocalToast(string name, string title)
        {
            ShowToast("local", title, name, 1, 1, true);
            OnUi(delegate { dismissedToasts.Remove("local"); });
        }
        private void CloseDownloadProgress()
        {
            OnUi(delegate { RemoveToast("local", false); dismissedToasts.Remove("local"); });
        }
        private void PollIncomingTransfers()
        {
            if (exiting || cfg == null || String.IsNullOrWhiteSpace(cfg.cloudId) || Interlocked.Exchange(ref incomingPollBusy, 1) != 0) return;
            string cloudId = cfg.cloudId, cloudName = cfg.cloudName;
            Task.Run(async delegate
            {
                try
                {
                    string data = await http.GetStringAsync(Api("/api/transfers?cloud=" + Uri.EscapeDataString(cloudId))).ConfigureAwait(false);
                    List<TransferInfo> items = json.Deserialize<List<TransferInfo>>(data) ?? new List<TransferInfo>();
                    OnUi(delegate
                    {
                        HashSet<string> current = new HashSet<string>();
                        foreach (TransferInfo item in items.Where(x => x.source == "server" && !x.originSync))
                        {
                            current.Add(item.id);
                            if (item.done)
                            {
                                seenIncoming.Add(item.id);
                                if (completedIncoming.Add(item.id)) ShowToast(item.id, "Carga recibida · " + cloudName, item.name, item.total, item.total, true);
                            }
                            else { seenIncoming.Add(item.id); ShowToast(item.id, "Subiendo a " + cloudName, item.name, item.received, item.total); }
                        }
                        foreach (string id in seenIncoming.Where(x => !current.Contains(x)).ToList())
                        { seenIncoming.Remove(id); completedIncoming.Remove(id); RemoveToast(id, false); dismissedToasts.Remove(id); }
                    });
                }
                catch { }
                finally { Interlocked.Exchange(ref incomingPollBusy, 0); }
            });
        }
        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024d / 1024d / 1024d).ToString("0.0") + " GB";
            if (bytes >= 1024L * 1024) return (bytes / 1024d / 1024d).ToString("0.0") + " MB";
            if (bytes >= 1024) return (bytes / 1024d).ToString("0") + " KB";
            return bytes + " B";
        }

        private void DeleteLocal(string name)
        {
            string p = Path.Combine(cfg.folderPath, name.Replace('/', Path.DirectorySeparatorChar));
            for (int attempt = 0; ; attempt++)
            {
                try { File.Delete(p); return; }
                catch (Exception ex)
                {
                    if (!(ex is IOException) && !(ex is UnauthorizedAccessException)) throw;
                    if (attempt >= 3) throw new IOException("Windows no permitió eliminar “" + Path.GetFileName(name) + "”. Puede estar abierto en otro programa; Pygora volverá a intentarlo automáticamente.", ex);
                    Thread.Sleep(250 * (attempt + 1));
                }
            }
        }
        private void DeleteRemote(RemoteFile file)
        {
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Delete, Api("/api/files/" + Uri.EscapeDataString(file.id) + "?cloud=" + Uri.EscapeDataString(cfg.cloudId))))
            {
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", cfg.token);
                using (HttpResponseMessage res = http.SendAsync(req).GetAwaiter().GetResult()) res.EnsureSuccessStatusCode();
            }
        }

        private void Resolve(LocalFile local, RemoteFile remote)
        {
            Choice choice = Choice.Both;
            bool applyToRest = false;
            if (applyToRemainingConflicts.HasValue) choice = applyToRemainingConflicts.Value;
            else
            {
                Action prompt = delegate
                {
                    using (Form form = new Form { Text = "Dos versiones de " + Path.GetFileName(local.name), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(452, 232), MinimizeBox = false, MaximizeBox = false, TopMost = true, ShowInTaskbar = true })
                    {
                        form.Controls.Add(new Label { Left = 16, Top = 15, Width = 420, Height = 46, Text = "“" + Path.GetFileName(local.name) + "” tiene versiones diferentes en la carpeta y en la nube. Se detectó por su fecha o tamaño. ¿Cuál quieres conservar?" });
                        CheckBox apply = new CheckBox { Left = 17, Top = 68, Width = 410, Height = 24, Text = "Aplicar al resto de archivos" };
                        Label scope = new Label { Left = 19, Top = 91, Width = 410, Height = 22, Text = "Solo se aplicará a otros archivos con diferencias de fecha o tamaño.", ForeColor = SystemColors.GrayText };
                        Button a = new Button { Left = 14, Top = 132, Width = 132, Height = 46, Text = "Conservar carpeta" };
                        Button b = new Button { Left = 158, Top = 132, Width = 132, Height = 46, Text = "Conservar nube" };
                        Button c = new Button { Left = 302, Top = 132, Width = 132, Height = 46, Text = "Conservar ambas" };
                        a.Click += delegate { choice = Choice.Local; applyToRest = apply.Checked; form.Close(); };
                        b.Click += delegate { choice = Choice.Cloud; applyToRest = apply.Checked; form.Close(); };
                        c.Click += delegate { choice = Choice.Both; applyToRest = apply.Checked; form.Close(); };
                        form.Shown += delegate { form.TopMost = true; form.Activate(); form.BringToFront(); };
                        form.Controls.Add(apply); form.Controls.Add(scope); form.Controls.Add(a); form.Controls.Add(b); form.Controls.Add(c); form.AcceptButton = c; form.ShowDialog();
                    }
                };
                if (ui.InvokeRequired) ui.Invoke(prompt); else prompt();
                if (applyToRest) applyToRemainingConflicts = choice;
            }
            if (choice == Choice.Local) Upload(local, true);
            else if (choice == Choice.Cloud) Download(remote);
            else
            {
                HashSet<string> used = new HashSet<string>(Scan().Keys, StringComparer.OrdinalIgnoreCase);
                foreach (RemoteFile f in GetFiles()) used.Add(f.name);
                string copyName = CopyName(local.name, used), target = Path.Combine(cfg.folderPath, copyName.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)); File.Copy(local.path, target, false);
                FileInfo info = new FileInfo(target);
                Upload(new LocalFile { name = copyName, path = target, size = info.Length, modified = local.modified, created = local.created, signature = local.signature }, false);
                Download(remote);
            }
        }

        private static string CopyName(string name, HashSet<string> used)
        {
            int slash = name.LastIndexOf('/'); string dir = slash < 0 ? "" : name.Substring(0, slash + 1), baseName = slash < 0 ? name : name.Substring(slash + 1);
            int dot = baseName.LastIndexOf('.'); string ext = dot > 0 ? baseName.Substring(dot) : "", stem = dot > 0 ? baseName.Substring(0, dot) : baseName;
            for (int i = 1; ; i++) { string candidate = dir + stem + " (" + i + ")" + ext; if (!used.Contains(candidate)) return candidate; }
        }

        private string Api(string path) { return cfg.serverUrl.TrimEnd('/') + path; }
        private static bool MatchesDeletion(DeletedFile deleted, LocalFile local)
        {
            if (deleted == null || local == null) return false;
            if (deleted.signatures != null && deleted.signatures.Any(signature => signature != null && signature.size == local.size && signature.modified > 0 && Math.Abs(signature.modified - local.modified) < 2500)) return true;
            return deleted.size == local.size && deleted.modified > 0 && Math.Abs(deleted.modified - local.modified) < 2500;
        }
        private static bool IsLocalFileGone(string path)
        {
            try { File.GetAttributes(path); return false; }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
        }
        private bool DeleteUploadedCopyIfSourceDisappeared(LocalFile file)
        {
            if (!IsLocalFileGone(file.path)) return false;
            RemoteFile uploaded = GetFiles().FirstOrDefault(x => String.Equals(x.name, file.name, StringComparison.OrdinalIgnoreCase) && x.size == file.size && Math.Abs(RemoteModified(x) - file.modified) < 2500);
            if (uploaded != null) DeleteRemote(uploaded);
            ReportTransferProgress(file.name, "upload", file.size, file.size, false, true);
            Status("No se restauró “" + Path.GetFileName(file.name) + "” porque se quitó de la carpeta.", false);
            return true;
        }
        private static double RemoteModified(RemoteFile f) { return f.modifiedAt > 0 ? f.modifiedAt : f.createdAt; }
        private static string RemoteSig(RemoteFile f) { return f.size + ":" + Math.Round(RemoteModified(f)); }
        private static string EncodeId(string name) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(name)).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        private static bool SafePath(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length > 1000 || name.StartsWith("/") || name.EndsWith("/")) return false;
            foreach (string part in name.Split('/'))
                if (part.Length == 0 || part.Length > 240 || part == "." || part == ".." || part.EndsWith(".") || part.EndsWith(" ") || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || System.Text.RegularExpressions.Regex.IsMatch(part, "^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\\..*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return false;
            return true;
        }

        private void Log(string text) { try { File.AppendAllText(Path.Combine(dir, "sync.log"), DateTime.Now.ToString("s") + " " + text + Environment.NewLine, Encoding.UTF8); } catch { } }

        private static string DescribeError(Exception ex)
        {
            Exception root = ex;
            while (root.InnerException != null) root = root.InnerException;
            return Object.ReferenceEquals(root, ex) ? ex.Message : ex.Message + " · " + root.Message;
        }

        protected override void ExitThreadCore()
        {
            exiting = true; timer.Stop(); timer.Dispose(); icon.Visible = false; icon.Dispose(); trayIcon.Dispose(); menu.Dispose(); foreach (TransferToast toast in transferToasts.Values) toast.Dispose(); transferToasts.Clear(); ui.Dispose(); http.Dispose();
            base.ExitThreadCore();
        }
    }
}

