using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ShadowPlayFix;

public partial class MainWindow : Window
{
    private readonly PatcherService _service = new();
    private readonly DispatcherTimer _pollTimer;
    private bool _isBusy;

    private static readonly Brush GreenBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#162606"));
    private static readonly Brush GreenBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3E6300"));
    private static readonly Brush GreenText = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A3E635"));
    private static readonly Brush GreenDot = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#76B900"));

    private static readonly Brush AmberBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#281D06"));
    private static readonly Brush AmberBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#705000"));
    private static readonly Brush AmberText = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FBBF24"));

    private static readonly Brush MutedBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#151920"));
    private static readonly Brush MutedBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#232933"));
    private static readonly Brush MutedText = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7D8794"));
    private static readonly Brush MutedDot = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#525B66"));

    public MainWindow()
    {
        InitializeComponent();

        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _pollTimer.Tick += (_, _) => RefreshState();
        _pollTimer.Start();

        RefreshState();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void RefreshState()
    {
        bool nvRunning = _service.IsNvidiaRunning();
        NvDot.Fill = nvRunning ? GreenDot : MutedDot;
        NvDot.ToolTip = nvRunning ? "NVIDIA Overlay running" : "NVIDIA Overlay not running";

        var fixState = _service.GetFixState();
        switch (fixState)
        {
            case FixState.Active:
                SessionBadge.Background = GreenBg;
                SessionBadge.BorderBrush = GreenBorder;
                SessionBadgeText.Text = "ACTIVE";
                SessionBadgeText.Foreground = GreenText;
                break;
            case FixState.WaitingOrWarning:
                SessionBadge.Background = AmberBg;
                SessionBadge.BorderBrush = AmberBorder;
                SessionBadgeText.Text = "WAITING";
                SessionBadgeText.Foreground = AmberText;
                break;
            default:
                SessionBadge.Background = MutedBg;
                SessionBadge.BorderBrush = MutedBorder;
                SessionBadgeText.Text = "INACTIVE";
                SessionBadgeText.Foreground = MutedText;
                break;
        }

        bool fixRunning = fixState != FixState.Inactive;
        if (!_isBusy)
        {
            EnableFixBtn.IsEnabled = !fixRunning;
            DisableFixBtn.IsEnabled = fixRunning;
        }

        bool autoStart = _service.IsAutoStartEnabled();
        StartupBadge.Background = autoStart ? GreenBg : MutedBg;
        StartupBadge.BorderBrush = autoStart ? GreenBorder : MutedBorder;
        StartupBadgeText.Text = autoStart ? "ENABLED" : "DISABLED";
        StartupBadgeText.Foreground = autoStart ? GreenText : MutedText;

        if (!_isBusy)
        {
            EnableStartupBtn.IsEnabled = !autoStart;
            DisableStartupBtn.IsEnabled = autoStart;
        }
    }

    private async void EnableFixBtn_Click(object sender, RoutedEventArgs e)
    {
        _isBusy = true;
        EnableFixBtn.IsEnabled = false;
        DisableFixBtn.IsEnabled = false;

        try
        {
            await _service.EnableFixAsync();
        }
        finally
        {
            _isBusy = false;
            RefreshState();
        }
    }

    private async void DisableFixBtn_Click(object sender, RoutedEventArgs e)
    {
        _isBusy = true;
        EnableFixBtn.IsEnabled = false;
        DisableFixBtn.IsEnabled = false;

        try
        {
            await _service.DisableFixAsync();
        }
        finally
        {
            _isBusy = false;
            RefreshState();
        }
    }

    private void EnableStartupBtn_Click(object sender, RoutedEventArgs e)
    {
        _service.EnableAutoStart();
        RefreshState();
    }

    private void DisableStartupBtn_Click(object sender, RoutedEventArgs e)
    {
        _service.DisableAutoStart();
        RefreshState();
    }
}
