using System.Windows;
using AnderUninstaller.App.ViewModels;

namespace AnderUninstaller.App.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private HunterOverlayWindow? _hunterWindow;

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
        _viewModel.HunterOverlayRequested += OnHunterOverlayRequested;
    }

    private void OnHunterOverlayRequested(object? sender, EventArgs e)
    {
        if (_hunterWindow is null || !_hunterWindow.IsLoaded)
        {
            _hunterWindow = new HunterOverlayWindow(_viewModel.Hunter);
            _hunterWindow.Closed += (_, _) =>
            {
                Show();
                Activate();
            };
        }

        Hide();
        _hunterWindow.Show();
        _hunterWindow.Activate();
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.HunterOverlayRequested -= OnHunterOverlayRequested;
        _hunterWindow?.Close();
        base.OnClosed(e);
    }
}
