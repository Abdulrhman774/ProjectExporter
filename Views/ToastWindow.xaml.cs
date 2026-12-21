using System.Windows;
using System.Windows.Threading;

namespace ProjectExporter.Views;

public partial class ToastWindow : Window
{
    private readonly DispatcherTimer _timer;

    public ToastWindow(string title, string message, int durationMs = 4500)
    {
        InitializeComponent();
        FlowDirection = Services.LocalizationService.Instance.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        TitleText.Text = title;
        BodyText.Text = message;

        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 12;
            Top = area.Bottom - ActualHeight - 12;
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(durationMs) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Close();
        };
        _timer.Start();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        Close();
    }

    public static void ShowToast(string title, string message)
    {
        try
        {
            var toast = new ToastWindow(title, message);
            toast.Show();
        }
        catch
        {
            // Non-fatal
        }
    }
}
