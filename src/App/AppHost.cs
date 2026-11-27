using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Monitoring;
using SinaisDoPC.Core.Settings;
using SinaisDoPC.Core.Storage;

namespace SinaisDoPC.App
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            bool created;
            var mutex = new Mutex(true, @"Local\SinaisDoPC.Instancia", out created);
            var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SinaisDoPC.Mostrar");
            if (!created)
            {
                // Já existe uma instância: pede para ela mostrar a janela e encerra.
                showEvent.Set();
                return;
            }
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // TLS 1.2 e 1.3
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) => { AppLog.Error("interface", e.Exception); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => AppLog.Error("fatal", e.ExceptionObject as Exception ?? new Exception("desconhecido"));
            Theme.Install(app);
            var host = new AppHost(args.Contains("--bandeja"));
            host.StartPage = args.Where(a => a.StartsWith("--pagina=")).Select(a => a.Substring(9)).FirstOrDefault();
            host.StartPanel = args.Contains("--painel");
            new Thread(() =>
            {
                while (showEvent.WaitOne())
                    app.Dispatcher.BeginInvoke(new Action(() => host.ShowMain(null)));
            }) { IsBackground = true, Name = "instancia-unica" }.Start();
            host.Start();
            app.Run();
            GC.KeepAlive(mutex);
        }
    }

    /// <summary>Serviços do aplicativo e janelas.</summary>
    public sealed class AppHost
    {
        public static AppHost Current { get; private set; }
        public AppSettings Settings { get; }
        public SystemMonitor Monitor { get; private set; }
        public StorageService Storage { get; private set; }
        public Tray Tray { get; private set; }
        public PanelWindow Panel { get; private set; }
        public HotKey HotKey { get; private set; }
        public ServicesHub Services { get; private set; }
        MainWindow _main;
        readonly bool _startHidden;
        public string StartPage;
        public bool StartPanel;

        public AppHost(bool startHidden)
        {
            Current = this;
            _startHidden = startHidden;
            Settings = AppSettings.Load();
        }

        public void Start()
        {
            AppLog.Info("app", "Iniciando versão " + Version);
            Monitor = new SystemMonitor(2000);
            Storage = new StorageService(Settings);
            Services = new ServicesHub(this);
            Tray = new Tray(Autostart.IsEnabled());
            Tray.LeftClick += () => Panel.Toggle();
            Tray.OpenMain += () => ShowMain(null);
            Tray.OpenStorage += () => { ShowMain(null); var p = _main.Page<StoragePage>(); p.AutoScan = true; _main.Navigate("storage"); p.OnShow(); };
            Tray.Exit += Exit;
            Tray.AutostartToggled += v => SetAutostart(v);
            Panel = new PanelWindow(this);
            HotKey = new HotKey(Core.Native.Win32.MOD_ALT | Core.Native.Win32.MOD_SHIFT, 0x4D); // Alt+Shift+M
            HotKey.Pressed += () => Panel.Toggle();
            Monitor.Sampled += s => Application.Current.Dispatcher.BeginInvoke(new Action(() => Tray.Update(s)));
            Services.Start();
            if (!_startHidden)
            {
                ShowMain(null);
                if (StartPage == "storage-scan") { _main.Page<StoragePage>().AutoScan = true; StartPage = "storage"; }
                if (StartPage != null) _main.Navigate(StartPage);
            }
            if (StartPanel) Panel.ShowPanel();
            if (!HotKey.Registered)
                Tray.Notify("Atalho indisponível", "Alt+Shift+M já está em uso por outro programa. Use o ícone da bandeja para abrir o painel.", true);
        }

        public static string Version => typeof(AppHost).Assembly.GetName().Version.ToString(3);

        public void ShowMain(string page)
        {
            if (_main == null)
            {
                _main = new MainWindow(this);
                _main.Closed += (s, e) => _main = null;
            }
            if (page != null) _main.Navigate(page);
            _main.Show();
            if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
            _main.Activate();
        }

        public MainWindow Main => _main;

        public void SetAutostart(bool enable)
        {
            try
            {
                Autostart.Set(enable);
                Settings.StartWithWindows = enable;
                Settings.Save();
                Tray.SetAutostartChecked(enable);
            }
            catch (Exception ex)
            {
                AppLog.Error("autostart", ex);
                Tray.Notify("Inicialização automática", "Não foi possível alterar: " + ex.Message, true);
            }
        }

        public void Exit()
        {
            try { Services.Stop(); } catch (Exception ex) { AppLog.Error("saida", ex); }
            HotKey?.Dispose();
            Tray?.Dispose();
            Monitor?.Dispose();
            Application.Current.Shutdown();
        }
    }

    /// <summary>
    /// Inicialização automática opcional por atalho na pasta Inicializar do usuário
    /// (o aplicativo não altera o registro do Windows para isso).
    /// </summary>
    public static class Autostart
    {
        static string LinkPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Sinais do PC.lnk");
        public static bool IsEnabled() => File.Exists(LinkPath);

        public static void Set(bool enable)
        {
            if (!enable)
            {
                if (File.Exists(LinkPath)) File.Delete(LinkPath); // atalho criado pelo próprio aplicativo
                return;
            }
            var exe = typeof(Autostart).Assembly.Location;
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic lnk = shell.CreateShortcut(LinkPath);
            lnk.TargetPath = exe;
            lnk.Arguments = "--bandeja";
            lnk.WorkingDirectory = Path.GetDirectoryName(exe);
            lnk.Description = "Sinais do PC na bandeja do Windows";
            lnk.IconLocation = exe + ",0";
            lnk.Save();
        }
    }
}
