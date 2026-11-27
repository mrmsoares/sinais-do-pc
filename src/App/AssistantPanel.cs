using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SinaisDoPC.Core;
using SinaisDoPC.Core.Assistant;

namespace SinaisDoPC.App
{
    /// <summary>Gaveta do assistente de IA. Envia só o resumo mostrado em "Ver dados enviados"; recebe só texto.</summary>
    public sealed class AssistantPanel
    {
        readonly AppHost _h;
        readonly Action _close;
        readonly StackPanel _chat = new StackPanel();
        readonly ScrollViewer _scroll;
        readonly TextBox _input = new TextBox { AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, MinHeight = 38 };
        readonly TextBlock _status = Ui.Faint("", 11.5, true);
        readonly List<ChatMessage> _history = new List<ChatMessage>();
        string _context;
        CancellationTokenSource _cts;
        public FrameworkElement View { get; }

        public AssistantPanel(AppHost h, Action close)
        {
            _h = h; _close = close;
            var root = new DockPanel { Margin = new Thickness(18, 16, 18, 16) };
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var closeBtn = Ui.Ghost("", close, Icons.Close).Tip("Fechar o assistente");
            DockPanel.SetDock(closeBtn, Dock.Right);
            head.Children.Add(closeBtn);
            head.Children.Add(Ui.H(Icons.Make(Icons.Spark, Theme.Accent, 18).M(0, 0, 8, 0), Ui.T("Assistente", 15, Theme.Text, FontWeights.SemiBold).VCenter()));
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var info = Ui.Muted("Explica os diagnósticos com os dados reais coletados. Não executa comandos, não apaga arquivos, não fecha programas e não muda configurações.", 12);
            DockPanel.SetDock(info, Dock.Top);
            root.Children.Add(info.M(0, 0, 0, 10));

            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var q in ClaudeAssistant.QuickQuestions)
            {
                var b = Ui.Btn(q, () => Ask(q));
                b.Padding = new Thickness(10, 5, 10, 5); b.FontSize = 12; b.Margin = new Thickness(0, 0, 6, 6);
                chips.Children.Add(b);
            }
            DockPanel.SetDock(chips, Dock.Top);
            root.Children.Add(chips);

            var bottom = new StackPanel();
            var send = Ui.Primary("Enviar", () => Ask(_input.Text), Icons.ChevronRight);
            var row = new DockPanel();
            DockPanel.SetDock(send, Dock.Right);
            row.Children.Add(send.M(8, 0, 0, 0));
            row.Children.Add(_input);
            _input.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Ask(_input.Text); e.Handled = true; } };
            bottom.Children.Add(row);
            var links = Ui.H(
                Ui.Ghost("Ver dados enviados", ShowContext, Icons.Eye),
                Ui.Ghost("Nova conversa", () => { _history.Clear(); _chat.Children.Clear(); _context = null; }, Icons.Refresh));
            bottom.Children.Add(links.M(0, 6, 0, 0));
            bottom.Children.Add(_status.M(0, 4, 0, 0));
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            _scroll = Ui.Scroll(_chat);
            root.Children.Add(_scroll.M(0, 4, 0, 10));
            View = root;
        }

        public void OnShow()
        {
            _status.Text = !_h.Settings.AiEnabled ? "O assistente está desligado em Configurações e segurança."
                : _h.Services.Assistant.HasKey ? "Modelo: " + _h.Settings.AiModel + (_h.Settings.AiAllowFullPaths ? " · caminhos completos autorizados" : " · caminhos pessoais anonimizados")
                : "Configure a chave da API do Claude em Configurações e segurança. O restante do aplicativo funciona sem ela.";
        }

        void ShowContext()
        {
            var ctx = _context ?? _h.Services.BuildAssistantContext();
            Dialogs.Info(Window.GetWindow(View), "Dados que serão enviados ao Claude", "Este é exatamente o texto incluído na primeira pergunta de cada conversa. Nenhum arquivo, documento ou credencial é enviado.\n\n" + ctx);
        }

        void Add(string role, string text)
        {
            bool user = role == "user";
            var tb = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, Foreground = Theme.Text, Padding = new Thickness(0) };
            var b = new Border
            {
                Background = user ? Theme.B(Theme.C("#123B37")) : Theme.Card,
                BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(user ? 40 : 0, 0, user ? 0 : 20, 8),
                Child = tb, HorizontalAlignment = user ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            };
            _chat.Children.Add(b);
            _scroll.ScrollToEnd();
        }

        public async void Ask(string q)
        {
            q = (q ?? "").Trim();
            if (q.Length == 0) return;
            if (!_h.Settings.AiEnabled) { _status.Text = "O assistente está desligado em Configurações e segurança."; return; }
            if (!_h.Services.Assistant.HasKey) { _status.Text = "Configure a chave da API do Claude em Configurações e segurança."; return; }
            _input.Text = "";
            if (_context == null)
            {
                _context = _h.Services.BuildAssistantContext();
                if (_h.Storage.All() is IEnumerable<Core.Storage.ScanSession> all && !System.Linq.Enumerable.Any(all))
                    Add("assistant", "Ainda não há uma análise de armazenamento. Vou responder com o que já foi medido; para respostas mais completas, rode a Análise de armazenamento.");
            }
            Add("user", q);
            _history.Add(new ChatMessage { Role = "user", Text = q });
            _status.Text = "Consultando o Claude…";
            _cts = new CancellationTokenSource();
            try
            {
                var answer = await _h.Services.Assistant.AskAsync(_history, _context, _cts.Token);
                _history.Add(new ChatMessage { Role = "assistant", Text = answer });
                Add("assistant", answer);
                _status.Text = "Resposta gerada por IA a partir dos dados mostrados em \"Ver dados enviados\". Confira antes de agir.";
            }
            catch (Exception ex)
            {
                _history.RemoveAt(_history.Count - 1);
                _status.Text = ex.Message;
                AppLog.Error("assistente", ex);
            }
        }
    }
}
