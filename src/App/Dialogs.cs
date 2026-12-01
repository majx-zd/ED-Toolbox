using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static EDToolbox.Kit;

namespace EDToolbox
{
    /// <summary>Themed yes / no and info dialogs (rounded card, app colours).</summary>
    public static class Dialogs
    {
        public static async Task<bool> Confirm(Visual from, string title, string text, string yes = "Yes", bool danger = false)
        {
            var owner = TopLevel.GetTopLevel(from) as Window;
            var result = false;
            var w = new Window
            {
                Width = 460,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                SystemDecorations = SystemDecorations.None,
                TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                Background = Brushes.Transparent,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                FontFamily = Font,
                ShowInTaskbar = false
            };
            var ok = Btn(yes, () =>
            {
                result = true;
                w.Close();
            }, danger ? BtnKind.Dark : BtnKind.Primary);
            if (danger)
            {
                ok.Normal = Look.Bad;
                ((TextBlock)ok.Child).Foreground = Brushes.White;
                ok.Paint();
            }

            var cancel = Btn("Cancel", () => w.Close(), BtnKind.Ghost);
            var buttons = Hz(8, cancel, ok);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            var body = V(14, T(title, 18, Look.Text, FontWeight.SemiBold), T(text, 13, Look.Dim), buttons);
            w.Content = new Border { Background = Look.Surface, CornerRadius = new CornerRadius(22), Padding = new Thickness(24), Margin = new Thickness(16), BoxShadow = Look.CardShadow, BorderBrush = Look.Line, BorderThickness = new Thickness(1), Child = body };
            if (owner != null) await w.ShowDialog(owner);
            else
            {
                var done = new TaskCompletionSource<bool>();
                w.Closed += (s, e) => done.TrySetResult(true);
                w.Show();
                await done.Task;
            }

            return result;
        }
    }
}
