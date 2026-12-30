using Avalonia.Controls;
using TanTienQR.ViewModels;

namespace TanTienQR.Views;

public partial class UbuntuNetworkView : UserControl
{
    private UbuntuNetworkViewModel? _loadedViewModel;

    public UbuntuNetworkView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => LoadNetworkDevices();
        AttachedToVisualTree += (_, _) => LoadNetworkDevices();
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
