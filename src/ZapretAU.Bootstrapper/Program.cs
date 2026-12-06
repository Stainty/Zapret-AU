using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ZapretAU.Bootstrapper
{
    static class Program
    {
#if LITE
        public const string AppTitle = "Zapret-AU Lite";
        public const string ExeName = "ZapretAU.Lite.exe";
#else
        public const string AppTitle = "Zapret-AU";
        public const string ExeName = "ZapretAU.App.exe";
#endif

        public const string DotNetDownloadUrl = "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe";

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool forceInstallTest = false;
            if (args != null)
            {
                foreach (string arg in args)
                {
                    if (arg.Equals("--test-bootstrapper", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("--force-dotnet-install", StringComparison.OrdinalIgnoreCase))
                    {
                        forceInstallTest = true;
                        break;
                    }
                }
            }

            // 1. Instant check for .NET 8 Desktop Runtime (takes < 2ms)
            if (!forceInstallTest && IsDotNet8DesktopInstalled())
            {
                return LaunchApplication(args);
            }

            // 2. .NET 8 is missing (or test mode): Show sleek modern installer dialog
            using (var form = new InstallerForm(args))
            {
                Application.Run(form);
            }

            return 0;
        }

        public static bool IsDotNet8DesktopInstalled()
        {
            // Method 1: Check Windows Registry in both 64-bit and 32-bit views
            var views = new[] { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (var view in views)
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var key = baseKey.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App"))
                    {
                        if (key != null)
                        {
                            foreach (var val in key.GetValueNames())
                            {
                                if (val.StartsWith("8.", StringComparison.OrdinalIgnoreCase))
                                    return true;
                            }
                        }
                    }
                }
                catch { }
            }

            // Method 2: Check standard directory in Program Files
            try
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string fxDir = Path.Combine(pf, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
                if (Directory.Exists(fxDir))
                {
                    foreach (var dir in Directory.GetDirectories(fxDir))
                    {
                        string dirName = Path.GetFileName(dir);
                        if (dirName.StartsWith("8.", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            catch { }

            // Method 3: Check Uninstall Registry keys
            foreach (var view in views)
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (key != null)
                        {
                            foreach (var subName in key.GetSubKeyNames())
                            {
                                using (var sub = key.OpenSubKey(subName))
                                {
                                    if (sub != null)
                                    {
                                        object dn = sub.GetValue("DisplayName");
                                        if (dn != null && dn.ToString().IndexOf("Microsoft Windows Desktop Runtime - 8.", StringComparison.OrdinalIgnoreCase) >= 0)
                                            return true;
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            return false;
        }

        public static string FindOrExtractTargetExecutable()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            // 1. Check if external exe is alongside bootstrapper or in app\ folder
            string localApp = Path.Combine(baseDir, ExeName);
            if (File.Exists(localApp)) return localApp;

            string localInSubDir = Path.Combine(baseDir, "app", ExeName);
            if (File.Exists(localInSubDir)) return localInSubDir;

            string localInBin = Path.Combine(baseDir, "bin", ExeName);
            if (File.Exists(localInBin)) return localInBin;

            // 2. Extract embedded resource payload if present
            var assembly = System.Reflection.Assembly.GetExecutingAssembly();
            using (var stream = assembly.GetManifestResourceStream("AppPayload"))
            {
                if (stream == null)
                {
                    return null;
                }

                string targetDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ZapretAU",
                    "bin");

                if (!Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                string targetExe = Path.Combine(targetDir, ExeName);

                byte[] payloadBytes;
                using (var ms = new MemoryStream())
                {
                    byte[] header = new byte[2];
                    int readH = stream.Read(header, 0, 2);
                    stream.Position = 0;

                    // If GZip compressed
                    if (readH == 2 && header[0] == 0x1F && header[1] == 0x8B)
                    {
                        using (var gz = new GZipStream(stream, CompressionMode.Decompress))
                        {
                            byte[] buffer = new byte[65536];
                            int read;
                            while ((read = gz.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                ms.Write(buffer, 0, read);
                            }
                        }
                    }
                    else
                    {
                        byte[] buffer = new byte[65536];
                        int read;
                        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            ms.Write(buffer, 0, read);
                        }
                    }
                    payloadBytes = ms.ToArray();
                }

                byte[] payloadHash;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                {
                    payloadHash = sha.ComputeHash(payloadBytes);
                }

                bool needWrite = true;
                if (File.Exists(targetExe))
                {
                    try
                    {
                        var fi = new FileInfo(targetExe);
                        if (fi.Length == payloadBytes.Length)
                        {
                            using (var sha = System.Security.Cryptography.SHA256.Create())
                            using (var fs = File.OpenRead(targetExe))
                            {
                                byte[] existingHash = sha.ComputeHash(fs);
                                bool match = true;
                                for (int i = 0; i < existingHash.Length; i++)
                                {
                                    if (existingHash[i] != payloadHash[i])
                                    {
                                        match = false;
                                        break;
                                    }
                                }
                                if (match)
                                {
                                    needWrite = false;
                                }
                            }
                        }
                    }
                    catch { }
                }

                if (needWrite)
                {
                    try
                    {
                        if (File.Exists(targetExe))
                        {
                            try { File.Delete(targetExe); } catch { }
                        }
                        File.WriteAllBytes(targetExe, payloadBytes);
                    }
                    catch (IOException)
                    {
                        string altTarget = Path.Combine(targetDir, Path.GetFileNameWithoutExtension(ExeName) + "_" + Process.GetCurrentProcess().Id + ".exe");
                        File.WriteAllBytes(altTarget, payloadBytes);
                        return altTarget;
                    }
                }

                return targetExe;
            }
        }

        public static int LaunchApplication(string[] args)
        {
            string targetPath = FindOrExtractTargetExecutable();
            if (string.IsNullOrEmpty(targetPath))
            {
                MessageBox.Show(
                    "Не найден основной исполняемый файл приложения:\n" + ExeName + "\n\n" +
                    "Убедитесь, что файлы приложения находятся в папке 'app' или рядом с запускателем.",
                    AppTitle,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 1;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = targetPath,
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                    UseShellExecute = false
                };
                psi.EnvironmentVariables["ZAPRET_AU_LAUNCHER_PATH"] = Application.ExecutablePath;

                if (args != null && args.Length > 0)
                {
                    var escapedArgs = new List<string>();
                    foreach (var a in args)
                    {
                        if (a.Equals("--test-bootstrapper", StringComparison.OrdinalIgnoreCase) ||
                            a.Equals("--force-dotnet-install", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (a.Contains(" ") || a.Contains("\""))
                            escapedArgs.Add("\"" + a.Replace("\"", "\\\"") + "\"");
                        else
                            escapedArgs.Add(a);
                    }
                    if (escapedArgs.Count > 0)
                    {
                        psi.Arguments = string.Join(" ", escapedArgs.ToArray());
                    }
                }

                Process.Start(psi);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Ошибка при запуске " + ExeName + ":\n" + ex.Message,
                    AppTitle,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 2;
            }
        }
    }

    public class InstallerForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly string[] _args;
        private WebClient _webClient;
        private bool _isInstalling = false;
        private string _tempInstallerPath;

        private Label _lblHeader;
        private Label _lblStatus;
        private Label _lblDetails;
        private ModernProgressBar _progressBar;
        private Button _btnAction;
        private Timer _pulseTimer;

        public InstallerForm(string[] args)
        {
            _args = args;
            InitializeComponent();
            ApplyDarkMode();
            this.Shown += (s, e) => StartDownload();
        }

        private void InitializeComponent()
        {
            this.Text = Program.AppTitle;
            this.ClientSize = new Size(460, 195);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(24, 24, 27); // Zinc-900
            this.ForeColor = Color.FromArgb(244, 244, 245);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.ShowIcon = true;

            try
            {
                this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            _lblHeader = new Label
            {
                Text = "Загрузка компонентов Windows (.NET 8)",
                Font = new Font("Segoe UI", 11.5F, FontStyle.Bold, GraphicsUnit.Point),
                ForeColor = Color.White,
                Location = new Point(24, 18),
                Size = new Size(412, 28),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblStatus = new Label
            {
                Text = "Подключение к серверам Microsoft...",
                Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(161, 161, 170), // Zinc-400
                Location = new Point(24, 48),
                Size = new Size(412, 22),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _progressBar = new ModernProgressBar
            {
                Location = new Point(24, 78),
                Size = new Size(412, 14),
                BackColor = Color.FromArgb(39, 39, 42), // Zinc-800
                AccentColor = Color.FromArgb(6, 182, 212) // Cyan-500
            };

            _lblDetails = new Label
            {
                Text = "0% (0 / 54 МБ)",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Color.FromArgb(113, 113, 122), // Zinc-500
                Location = new Point(24, 100),
                Size = new Size(260, 20),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _btnAction = new Button
            {
                Text = "Отмена",
                Location = new Point(336, 142),
                Size = new Size(100, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(39, 39, 42),
                ForeColor = Color.FromArgb(228, 228, 231),
                Cursor = Cursors.Hand
            };
            _btnAction.FlatAppearance.BorderColor = Color.FromArgb(63, 63, 70);
            _btnAction.FlatAppearance.MouseOverBackColor = Color.FromArgb(63, 63, 70);
            _btnAction.Click += BtnAction_Click;

            this.Controls.Add(_lblHeader);
            this.Controls.Add(_lblStatus);
            this.Controls.Add(_progressBar);
            this.Controls.Add(_lblDetails);
            this.Controls.Add(_btnAction);

            _pulseTimer = new Timer { Interval = 30 };
            _pulseTimer.Tick += (s, e) =>
            {
                if (_progressBar.IsMarquee)
                {
                    _progressBar.Invalidate();
                }
            };
        }

        private void ApplyDarkMode()
        {
            try
            {
                int darkMode = 1;
                // DWMWA_USE_IMMERSIVE_DARK_MODE (20 on Win11/Win10 20H1+, 19 on earlier builds)
                DwmSetWindowAttribute(this.Handle, 20, ref darkMode, sizeof(int));
                DwmSetWindowAttribute(this.Handle, 19, ref darkMode, sizeof(int));
            }
            catch { }
        }

        private void StartDownload()
        {
            try
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "ZapretAU_Setup");
                if (!Directory.Exists(tempDir))
                    Directory.CreateDirectory(tempDir);

                _tempInstallerPath = Path.Combine(tempDir, "windowsdesktop-runtime-8.0-win-x64.exe");

                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 /* Tls12 */ | (SecurityProtocolType)12288 /* Tls13 */;

                _webClient = new WebClient();
                _webClient.Headers.Add("User-Agent", "ZapretAU-Bootstrapper/1.0");

                _webClient.DownloadProgressChanged += (s, e) =>
                {
                    if (this.IsDisposed) return;
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        _progressBar.Value = e.ProgressPercentage;
                        double mbReceived = e.BytesReceived / (1024.0 * 1024.0);
                        double mbTotal = e.TotalBytesToReceive > 0 ? e.TotalBytesToReceive / (1024.0 * 1024.0) : 54.0;
                        _lblStatus.Text = string.Format("Загрузка официального пакета Microsoft .NET 8... ({0}%)", e.ProgressPercentage);
                        _lblDetails.Text = string.Format("{0:0.0} МБ из {1:0.0} МБ", mbReceived, mbTotal);
                    });
                };

                _webClient.DownloadFileCompleted += (s, e) =>
                {
                    if (this.IsDisposed) return;
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        if (e.Cancelled)
                        {
                            _lblStatus.Text = "Загрузка отменена.";
                            _btnAction.Text = "Закрыть";
                        }
                        else if (e.Error != null)
                        {
                            _lblStatus.Text = "Ошибка загрузки: " + e.Error.Message;
                            _lblDetails.Text = "Проверьте подключение к интернету.";
                            _btnAction.Text = "Повторить";
                        }
                        else
                        {
                            InstallDownloadedRuntime();
                        }
                    });
                };

                _lblStatus.Text = "Подключение к Microsoft CDN...";
                _webClient.DownloadFileAsync(new Uri(Program.DotNetDownloadUrl), _tempInstallerPath);
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Ошибка: " + ex.Message;
                _btnAction.Text = "Повторить";
            }
        }

        private void InstallDownloadedRuntime()
        {
            _isInstalling = true;
            _lblHeader.Text = "Установка компонентов Windows (.NET 8)";
            _lblStatus.Text = "Установка .NET 8 Desktop Runtime (тихий режим)...";
            _lblDetails.Text = "Пожалуйста, подождите (до 1-2 минут)...";
            _progressBar.IsMarquee = true;
            _pulseTimer.Start();
            _btnAction.Enabled = false;

            var bg = new BackgroundWorker();
            bg.DoWork += (s, e) =>
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = _tempInstallerPath,
                        Arguments = "/quiet /norestart",
                        UseShellExecute = true,
                        Verb = "runas" // Administrator elevation for system-wide runtime install
                    };

                    using (var proc = Process.Start(psi))
                    {
                        proc.WaitForExit();
                        e.Result = proc.ExitCode;
                    }
                }
                catch (Win32Exception w32Ex)
                {
                    // Error 1223: User cancelled UAC prompt
                    e.Result = w32Ex.NativeErrorCode;
                }
                catch (Exception ex)
                {
                    e.Result = ex;
                }
            };

            bg.RunWorkerCompleted += (s, e) =>
            {
                _pulseTimer.Stop();
                _progressBar.IsMarquee = false;
                _isInstalling = false;

                if (e.Result is int)
                {
                    int code = (int)e.Result;
                    // 0 = Success, 3010 = Reboot required (runtime is usable immediately)
                    if (code == 0 || code == 3010)
                    {
                        _progressBar.Value = 100;
                        _lblStatus.Text = "Установка успешно завершена!";
                        _lblDetails.Text = "Запуск приложения...";

                        try
                        {
                            if (File.Exists(_tempInstallerPath))
                                File.Delete(_tempInstallerPath);
                        }
                        catch { }

                        // Launch application
                        Program.LaunchApplication(_args);
                        this.Close();
                        return;
                    }
                    else if (code == 1223)
                    {
                        _lblStatus.Text = "Установка отклонена пользователем (UAC).";
                        _lblDetails.Text = "Для установки .NET 8 требуются права администратора.";
                    }
                    else
                    {
                        _lblStatus.Text = string.Format("Установщик вернул код: {0}", code);
                        _lblDetails.Text = "Попробуйте запустить повторно.";
                    }
                }
                else if (e.Result is Exception)
                {
                    var ex = (Exception)e.Result;
                    _lblStatus.Text = "Ошибка установки: " + ex.Message;
                }

                _btnAction.Text = "Повторить";
                _btnAction.Enabled = true;
            };

            bg.RunWorkerAsync();
        }

        private void BtnAction_Click(object sender, EventArgs e)
        {
            if (_btnAction.Text == "Повторить")
            {
                _btnAction.Text = "Отмена";
                _progressBar.Value = 0;
                _progressBar.IsMarquee = false;
                StartDownload();
            }
            else
            {
                if (_webClient != null && _webClient.IsBusy)
                {
                    _webClient.CancelAsync();
                }
                this.Close();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_isInstalling && e.CloseReason == CloseReason.UserClosing)
            {
                var res = MessageBox.Show(
                    "Идет установка необходимых компонентов Windows.\nВы действительно хотите прервать процесс?",
                    Program.AppTitle,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);

                if (res != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }

            if (_webClient != null && _webClient.IsBusy)
            {
                _webClient.CancelAsync();
            }
            base.OnFormClosing(e);
        }
    }

    public class ModernProgressBar : Control
    {
        private int _value = 0;
        public int Value
        {
            get { return _value; }
            set
            {
                _value = Math.Max(0, Math.Min(100, value));
                Invalidate();
            }
        }

        private bool _isMarquee = false;
        public bool IsMarquee
        {
            get { return _isMarquee; }
            set { _isMarquee = value; Invalidate(); }
        }

        public Color AccentColor { get; set; }

        public ModernProgressBar()
        {
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            AccentColor = Color.FromArgb(6, 182, 212);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // Background
            using (var brush = new SolidBrush(BackColor))
            {
                g.FillRectangle(brush, ClientRectangle);
            }

            // Fill
            if (_isMarquee)
            {
                int blockWidth = Width / 3;
                long ticks = DateTime.Now.Ticks / 10000;
                int offset = (int)(ticks % (Width + blockWidth)) - blockWidth;
                int start = Math.Max(0, offset);
                int end = Math.Min(Width, offset + blockWidth);
                if (end > start)
                {
                    using (var brush = new SolidBrush(AccentColor))
                    {
                        g.FillRectangle(brush, start, 0, end - start, Height);
                    }
                }
            }
            else
            {
                int fillWidth = (int)((float)_value / 100f * Width);
                if (fillWidth > 0)
                {
                    using (var brush = new SolidBrush(AccentColor))
                    {
                        g.FillRectangle(brush, 0, 0, fillWidth, Height);
                    }
                }
            }

            // Border
            using (var pen = new Pen(Color.FromArgb(63, 63, 70), 1))
            {
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }
    }
}
