using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using AnderUninstaller.App.ViewModels;

namespace AnderUninstaller.App.Views;

public partial class HunterOverlayWindow : Window
{
    private readonly HunterViewModel _viewModel;
    private bool _isCapturing;

    public HunterOverlayWindow(HunterViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
        Left = SystemParameters.WorkArea.Right - Width - 24;
        Top = SystemParameters.WorkArea.Top + 24;
    }

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }

    private void OnReticleMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isCapturing = true;
        ReticleHost.CaptureMouse();
        Cursor = Cursors.Cross;
    }

    private async void OnReticleMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isCapturing)
        {
            return;
        }

        _isCapturing = false;
        ReticleHost.ReleaseMouseCapture();
        Cursor = Cursors.Arrow;

        if (NativeCursor.GetCursorPos(out var pt))
        {
            // Hide briefly so WindowFromPoint sees the target beneath our overlay if overlapped
            Opacity = 0;
            await Task.Delay(30);
            await _viewModel.CaptureAtScreenPointAsync(pt.X, pt.Y);
            Opacity = 1;
        }
    }

    private async void OnWindowDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            await _viewModel.CaptureDroppedShortcutAsync(files[0]);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private static class NativeCursor
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct PointStruct
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out PointStruct lpPoint);
    }
}
