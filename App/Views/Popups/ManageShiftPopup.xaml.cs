using App.ViewModels;
using App.ViewModels.Popups;
using CommunityToolkit.Maui.Views;

namespace App.Views.Popups;

public partial class ManageShiftPopup : Popup
{
    private readonly ManageShiftViewModel _viewModel;

    public bool ShiftWasClosed => _viewModel.ShiftWasClosed;

    public ManageShiftPopup(ManageShiftViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.CloseRequested += OnCloseRequested;
    }

    public Task InitializeAsync() => _viewModel.InitializeAsync();

    private async void OnCloseRequested()
    {
        _viewModel.CloseRequested -= OnCloseRequested;
        var shouldReturnToAuthorization = _viewModel.ShiftWasClosed;

        await CloseAsync();

        // После подтверждения закрытия смены возвращаемся на экран входа /
        // выбора сотрудника. При обычной отмене сверки навигации нет.
        if (shouldReturnToAuthorization && Shell.Current is not null)
        {
            await Shell.Current.GoToAsync("//WelcomePage");

            // Обновляем список сотрудников и проверку открытой смены,
            // если экран авторизации уже был создан ранее.
            if (Shell.Current.CurrentPage?.BindingContext is WelcomeViewModel welcomeViewModel)
                await welcomeViewModel.InitializeAsync();
        }
    }
}
