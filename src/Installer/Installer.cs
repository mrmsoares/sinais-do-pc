using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace SinaisDoPC.Instalador
{
    /// <summary>
    /// Instalador por usuário (sem privilégios de administrador). Instala em %LOCALAPPDATA%\Programs\SinaisDoPC,
    /// cria o atalho no Menu Iniciar e registra a desinstalação em Configurações > Aplicativos.
    /// A desinstalação remove só os arquivos do programa listados no manifesto da instalação:
    /// configurações, histórico, auditoria e quarentenas ficam preservados, e arquivos pessoais nunca são tocados.
    /// </summary>
    public static class Program
    {
        const string AppName = "Sinais do PC";
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SinaisDoPC";
        static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SinaisDoPC");
        static readonly string StartMenuLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
        static readonly string StartupLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), AppName + ".lnk");
        static readonly string DesktopLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
        static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SinaisDoPC");
        static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        static readonly Brush Bg = B("#0A0E15"), Card = B("#111723"), Text = B("#E7ECF4"), Text2 = B("#9DA8BB"), Accent = B("#2DD4BF"), Line = B("#253043");
        static SolidColorBrush B(string h) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)); b.Freeze(); return b; }

        [STAThread]
        public static int Main(string[] args)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnLastWindowClose };
            bool silent = args.Contains("/silencioso");
            if (args.Contains("/desinstalar")) return Uninstall(silent);
            if (silent) { Install(true, false, false); return 0; }
            app.Run(BuildWindow());
            return 0;
        }

        static Window BuildWindow()
        {
            var w = new Window { Title = "Instalar o " + AppName + " " + Version, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Bg, Foreground = Text, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI") };
            var s = new StackPanel { Margin = new Thickness(28) };
            s.Children.Add(new TextBlock { Text = AppName, FontSize = 26, FontWeight = FontWeights.SemiBold });
            s.Children.Add(new TextBlock { Text = "Central de monitoramento e armazenamento do Windows · versão " + Version, Foreground = Text2, Margin = new Thickness(0, 4, 0, 18) });
            s.Children.Add(Para("Será instalado só para a sua conta, sem privilégios de administrador, em:"));
            s.Children.Add(new TextBox { Text = InstallDir, IsReadOnly = true, Background = Card, Foreground = Text, BorderBrush = Line, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 6, 0, 14) });
            var autostart = Check("Iniciar com o Windows (na bandeja, perto do relógio)", false);
            var desktop = Check("Criar atalho na Área de Trabalho", false);
            var open = Check("Abrir o " + AppName + " ao concluir", true);
            s.Children.Add(autostart); s.Children.Add(desktop); s.Children.Add(open);
            s.Children.Add(Para("Requisitos: Windows 10 (1903 ou mais recente) ou Windows 11, com o .NET Framework 4.8 que já acompanha o sistema. O aplicativo não é assinado digitalmente; o Windows SmartScreen pode pedir confirmação.", 12).Also(t => t.Margin = new Thickness(0, 14, 0, 0)));
            var status = Para("", 12.5);
            status.Margin = new Thickness(0, 12, 0, 0);
            s.Children.Add(status);
            var btn = new Button { Content = "Instalar", Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Background = Accent, Foreground = B("#04201C"), BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold, Cursor = System.Windows.Input.Cursors.Hand };
            btn.Click += (o, e) =>
            {
                if (Process.GetProcessesByName("SinaisDoPC").Length > 0) { status.Text = "O " + AppName + " está aberto. Feche-o pelo ícone da bandeja (Sair) e clique em Instalar de novo. O instalador não fecha programas."; return; }
                try
                {
                    btn.IsEnabled = false; status.Text = "Instalando…";
                    Install(autostart.IsChecked == true, desktop.IsChecked == true, open.IsChecked == true);
                    status.Text = "Instalado. Para desinstalar: Configurações > Aplicativos > " + AppName + ".";
                    btn.Content = "Concluir"; btn.IsEnabled = true;
                    btn.Click += (a, b) => w.Close();
                }
                catch (Exception ex) { status.Text = "Falha na instalação: " + ex.Message; btn.IsEnabled = true; }
            };
            s.Children.Add(btn);
            w.Content = s;
            return w;
        }

        static T Also<T>(this T t, Action<T> a) { a(t); return t; }
        static TextBlock Para(string t, double size = 13) => new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Text2, FontSize = size };
        static CheckBox Check(string t, bool v) => new CheckBox { Content = t, IsChecked = v, Foreground = Text, Margin = new Thickness(0, 4, 0, 4) };

        static void Install(bool autostart, bool desktop, bool open)
        {
            Directory.CreateDirectory(InstallDir);
            var manifest = new List<string>();
            using (var zip = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"), ZipArchiveMode.Read))
            {
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var dest = Path.GetFullPath(Path.Combine(InstallDir, entry.FullName));
                    if (!dest.StartsWith(InstallDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue; // nunca fora da pasta do programa
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    entry.ExtractToFile(dest, true); // substitui só arquivos do próprio programa (atualização)
                    manifest.Add(dest);
                }
            }
            var self = Assembly.GetExecutingAssembly().Location;
            var uninstaller = Path.Combine(InstallDir, "Desinstalar.exe");
            if (!string.Equals(self, uninstaller, StringComparison.OrdinalIgnoreCase)) File.Copy(self, uninstaller, true);
            manifest.Add(uninstaller);
            File.WriteAllLines(Path.Combine(InstallDir, "instalacao.manifesto"), manifest, Encoding.UTF8);

            var exe = Path.Combine(InstallDir, "SinaisDoPC.exe");
            Shortcut(StartMenuLink, exe, "", "Central de monitoramento e armazenamento do Windows");
            if (desktop) Shortcut(DesktopLink, exe, "", AppName);
            if (autostart) Shortcut(StartupLink, exe, "--bandeja", AppName + " na bandeja do Windows");

            long size = manifest.Where(File.Exists).Sum(f => new FileInfo(f).Length) / 1024;
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", AppName);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("UninstallString", "\"" + uninstaller + "\" /desinstalar");
                k.SetValue("QuietUninstallString", "\"" + uninstaller + "\" /desinstalar /silencioso");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)size, RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }
            if (open) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = InstallDir });
        }

        static void Shortcut(string link, string target, string args, string desc)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(link));
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic lnk = shell.CreateShortcut(link);
            lnk.TargetPath = target; lnk.Arguments = args; lnk.WorkingDirectory = Path.GetDirectoryName(target);
            lnk.Description = desc; lnk.IconLocation = target + ",0";
            lnk.Save();
        }

        static int Uninstall(bool silent)
        {
            if (Process.GetProcessesByName("SinaisDoPC").Length > 0)
            {
                if (!silent) MessageBox.Show("Feche o " + AppName + " pelo ícone da bandeja (Sair) e tente de novo. O desinstalador não fecha programas.", AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                return 2;
            }
            if (!silent && MessageBox.Show("Remover o " + AppName + "?\n\nSerão removidos só os arquivos do programa e os atalhos. Suas configurações, o histórico, a auditoria e eventuais quarentenas ficam em:\n" + DataDir + "\n\nSeus arquivos pessoais nunca são tocados.", "Desinstalar " + AppName, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return 1;
            var man = Path.Combine(InstallDir, "instalacao.manifesto");
            var self = Assembly.GetExecutingAssembly().Location;
            if (File.Exists(man))
            {
                foreach (var f in File.ReadAllLines(man))
                {
                    var p = Path.GetFullPath(f);
                    if (!p.StartsWith(InstallDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue; // nunca fora da pasta do programa
                    if (string.Equals(p, self, StringComparison.OrdinalIgnoreCase)) continue;
                    try { if (File.Exists(p)) File.Delete(p); } catch { }
                }
                try { File.Delete(man); } catch { }
                // Remove só subpastas que ficaram vazias.
                foreach (var d in Directory.GetDirectories(InstallDir, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                    try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            }
            foreach (var l in new[] { StartMenuLink, StartupLink, DesktopLink }) try { if (File.Exists(l)) File.Delete(l); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(Key, false); } catch { }
            // O próprio desinstalador é apagado depois que fechar; a pasta só é removida se estiver vazia.
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & del /q \"" + self + "\" & rmdir \"" + InstallDir + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
            if (!silent) MessageBox.Show(AppName + " removido. Seus dados do aplicativo continuam em " + DataDir + " (apague manualmente se quiser).", AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return 0;
        }
    }
}
