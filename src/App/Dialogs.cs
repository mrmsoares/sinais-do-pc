using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SinaisDoPC.App
{
    /// <summary>Diálogos no tema do aplicativo.</summary>
    public static class Dialogs
    {
        /// <summary>
        /// Confirmação explícita. Se <paramref name="mustTick"/> for informado, o botão só habilita depois
        /// que o usuário marcar a frase de ciência (usado para exclusão permanente).
        /// </summary>
        public static bool Confirm(Window owner, string title, string body, string confirmText, string mustTick = null, bool danger = false)
        {
            var w = new Window
            {
                Title = title, Owner = owner, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Background = Theme.BgBrush, Foreground = Theme.Text, FontFamily = Theme.Font, ShowInTaskbar = false,
            };
            bool result = false;
            var s = new StackPanel { Margin = new Thickness(24) };
            s.Children.Add(Ui.H2(title));
            s.Children.Add(Ui.T(body, 13, Theme.Text2, null, true).M(0, 10, 0, 16));
            CheckBox tick = null;
            if (mustTick != null)
            {
                tick = new CheckBox { Content = new TextBlock { Text = mustTick, TextWrapping = TextWrapping.Wrap, MaxWidth = 470 } };
                s.Children.Add(tick.M(0, 0, 0, 16));
            }
            var ok = danger ? Ui.Danger(confirmText, () => { result = true; w.Close(); }) : Ui.Primary(confirmText, () => { result = true; w.Close(); });
            var cancel = Ui.Btn("Cancelar", () => w.Close());
            if (tick != null) { ok.IsEnabled = false; tick.Checked += (a, b) => ok.IsEnabled = true; tick.Unchecked += (a, b) => ok.IsEnabled = false; }
            var row = Ui.H(cancel.M(0, 0, 10, 0), ok);
            row.HorizontalAlignment = HorizontalAlignment.Right;
            s.Children.Add(row);
            w.Content = s;
            cancel.IsDefault = false; cancel.IsCancel = true;
            w.ShowDialog();
            return result;
        }

        public static void Info(Window owner, string title, string body)
        {
            var w = new Window
            {
                Title = title, Owner = owner, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Background = Theme.BgBrush, Foreground = Theme.Text, FontFamily = Theme.Font, ShowInTaskbar = false,
            };
            var s = new StackPanel { Margin = new Thickness(24) };
            s.Children.Add(Ui.H2(title));
            var tb = new TextBox { Text = body, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(0), Background = Theme.Card };
            s.Children.Add(tb.M(0, 10, 0, 16));
            var ok = Ui.Primary("Fechar", () => w.Close());
            ok.HorizontalAlignment = HorizontalAlignment.Right; ok.IsCancel = true;
            s.Children.Add(ok);
            w.Content = s;
            w.ShowDialog();
        }

        public static string PickFolder(string description)
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = description, ShowNewFolderButton = false })
                return d.ShowDialog() == System.Windows.Forms.DialogResult.OK ? d.SelectedPath : null;
        }
    }
}
