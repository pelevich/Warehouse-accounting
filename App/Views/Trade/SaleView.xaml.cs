using App.ViewModels.Tabs;
using App.ViewModels.Trade.Tabs;

namespace App.Views.Trade;

public partial class SaleView : ContentView
{
    private readonly SaleViewModel _viewModel;

    public SaleView(SaleViewModel viewModel)
    {
        BindingContext = _viewModel = viewModel;
        InitializeComponent();
        Loaded += (_, _) => ScanEntry.Dispatcher.Dispatch(() => ScanEntry.Focus());
    }

    private async void OnScanCompleted(object? sender, EventArgs e)
    {
        var barcode = ScanEntry.Text;
        ScanEntry.Text = string.Empty;
        ScanEntry.Focus();
        await _viewModel.AddScannedProductAsync(barcode);
    }
}