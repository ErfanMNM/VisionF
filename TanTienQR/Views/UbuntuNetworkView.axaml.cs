using Avalonia.Controls;
using Avalonia.Threading;
using TanTienQR.ViewModels;

namespace TanTienQR.Views;

public partial class UbuntuNetworkView : UserControl
{
    private UbuntuNetworkViewModel? _loadedViewModel;
    private readonly DispatcherTimer _wifiTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    public UbuntuNetworkView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => LoadNetworkDevices();
        _wifiTimer.Tick += (_, _) => RefreshWifiStatus();
        AttachedToVisualTree += (_, _) =>
        {
            LoadNetworkDevices();
            _wifiTimer.Start();
        };
        DetachedFromVisualTree += (_, _) => _wifiTimer.Stop();
    }

    private void RefreshWifiStatus()
    {
        if (IsEffectivelyVisible && _loadedViewModel?.RefreshWifiStatusCommand is { } command
            && command.CanExecute(null))
            command.Execute(null);
    }

    private void LoadNetworkDevices()
    {
        var viewModel = (DataContext as MainViewModel)?.UbuntuNetwork;
        if (viewModel is null || ReferenceEquals(viewModel, _loadedViewModel))
            return;

        _loadedViewModel = viewModel;
        viewModel.RefreshDevicesCommand.Execute(null);
    }
}
