using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SinaisDoPC.Core.Native;

namespace SinaisDoPC.App
{
    /// <summary>Uma das telas da janela principal.</summary>
    public abstract class PageBase
    {
        protected readonly AppHost Host;
        FrameworkElement _view;
        protected PageBase(AppHost host) { Host = host; }
        public abstract string Key { get; }
        public abstract string Title { get; }
        public abstract string Icon { get; }
        public FrameworkElement View => _view ?? (_view = Build());
        protected abstract FrameworkElement Build();
        public virtual void OnShow() { }
        public virtual void OnHide() { }
        /// <summary>Executa na thread da interface.</summary>
        protected static void Post(Action a) => Application.Current.Dispatcher.BeginInvoke(a);

        /// <summary>Cabeçalho padrão de página.</summary>
        protected static FrameworkElement Header(string title, string subtitle, params UIElement[] actions)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 18), LastChildFill = true };
            var act = Ui.H(actions);
            act.VerticalAlignment = VerticalAlignment.Center;
            foreach (FrameworkElement a in act.Children) a.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(act, Dock.Right);
            dp.Children.Add(act);
            dp.Children.Add(Ui.V(Ui.H1(title), Ui.Muted(subtitle, 13).M(0, 4, 0, 0)));
            return dp;
        }
    }

    public sealed class MainWindow : Window
    {
        readonly AppHost _host;
        readonly Dictionary<string, PageBase> _pages = new Dictionary<string, PageBase>();
        readonly Dictionary<string, RadioButton> _nav = new Dictionary<string, RadioButton>();
        readonly ContentControl _content = new ContentControl();
        readonly Border _drawer;
        readonly AssistantPanel _assistant;
        PageBase _current;

        public MainWindow(AppHost host)
        {
            _host = host;
            Title = "Sinais do PC";
            Width = 1240; Height = 820; MinWidth = 980; MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Theme.BgBrush;
            Foreground = Theme.Text;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            var pages = new PageBase[]
            {
                new OverviewPage(host), new PerformancePage(host), new StoragePage(host), new HistoryPage(host),
                new CleanupPage(host), new CloudPage(host), new SettingsPage(host),
            };
            var nav = new StackPanel { Margin = new Thickness(12, 16, 12, 12) };
            var brand = Ui.H(Icons.Make(Icons.Pulse, Theme.Accent, 22).M(4, 0, 10, 0), Ui.V(Ui.T("Sinais do PC", 15, Theme.Text, FontWeights.SemiBold), Ui.Faint("versão " + AppHost.Version)));
            nav.Children.Add(brand.M(0, 0, 0, 22));
            foreach (var p in pages)
            {
                _pages[p.Key] = p;
                var rb = new RadioButton { GroupName = "nav", Style = (Style)FindResource("Nav") };
                System.Windows.Automation.AutomationProperties.SetName(rb, p.Title);
                rb.Content = Ui.H(Icons.Make(p.Icon, Theme.Text2, 18).M(0, 0, 12, 0), new TextBlock { Text = p.Title, VerticalAlignment = VerticalAlignment.Center });
                var key = p.Key;
                rb.Checked += (s, e) => Show(key);
                _nav[p.Key] = rb;
                nav.Children.Add(rb);
            }
            var assistantBtn = Ui.Btn("Assistente", ToggleAssistant, Icons.Spark).M(0, 18, 0, 0);
            assistantBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            nav.Children.Add(assistantBtn);
            nav.Children.Add(Ui.Faint("Alt+Shift+M abre o painel compacto", 11, true).M(4, 14, 0, 0));

            var side = new Border { Width = 262, Background = Theme.B(Theme.C("#0C111A")), BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = nav };
            _assistant = new AssistantPanel(host, ToggleAssistant);
            _drawer = new Border { Width = 420, Background = Theme.B(Theme.C("#0E131C")), BorderBrush = Theme.Line, BorderThickness = new Thickness(1, 0, 0, 0), Child = _assistant.View, Visibility = Visibility.Collapsed };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(side, 0); grid.Children.Add(side);
            Grid.SetColumn(_content, 1); grid.Children.Add(_content);
            Grid.SetColumn(_drawer, 2); grid.Children.Add(_drawer);
            Content = grid;

            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int on = 1;
                Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, 4);
            };
            Closing += (s, e) => { _current?.OnHide(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.F5 && _current != null) { _current.OnHide(); _current.OnShow(); } };
            Navigate("overview");
        }

        public void Navigate(string key)
        {
            RadioButton rb;
            if (!_nav.TryGetValue(key, out rb)) return;
            if (rb.IsChecked == true) Show(key); else rb.IsChecked = true;
        }

        public T Page<T>() where T : PageBase { foreach (var p in _pages.Values) if (p is T t) return t; return null; }

        void Show(string key)
        {
            var p = _pages[key];
            if (_current == p && _content.Content == p.View) return;
            _current?.OnHide();
            _current = p;
            _content.Content = p.View;
            Ui.FadeIn(p.View, 160);
            p.OnShow();
        }

        public void ToggleAssistant()
        {
            _drawer.Visibility = _drawer.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (_drawer.Visibility == Visibility.Visible) _assistant.OnShow();
        }

        public void AskAssistant(string question)
        {
            if (_drawer.Visibility != Visibility.Visible) ToggleAssistant();
            _assistant.Ask(question);
        }
    }
}
