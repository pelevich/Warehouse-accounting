using App.ViewModels;

namespace App.Views;

public partial class EmployeesView : ContentView
{
    private readonly EmployeesViewModel _viewModel;

	public EmployeesView(EmployeesViewModel viewModel)
	{
        BindingContext = _viewModel = viewModel;
        InitializeComponent();
	}

    public async Task OnAppearingAsync()
    {
        await _viewModel.LoadAsync();
    }
}