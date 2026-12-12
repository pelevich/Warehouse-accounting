using App.Messages;
using App.Views;
using App.Views.Popups;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Services.Interfaces.service;

namespace App.ViewModels;

public partial class HistoryViewModel : ObservableObject
{
    private readonly SalesHistoryView _salesHistory;
    private readonly ReceiptsHistoryView _receiptsHistory;
    private readonly ShiftHistoryView _shiftsHistory;
    private readonly EmployeesView _employeesView;
    private readonly IMessenger _messenger;
    private int _currentTab = -1;
    private bool _isManagingShift;

    public ISessionService Session { get; }

    [ObservableProperty]
    private View? currentView;

    [ObservableProperty]
    private bool isSalesSelected = true;

    [ObservableProperty]
    private bool isReceiptsSelected;

    [ObservableProperty]
    private bool isShiftsSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHistoryTabsVisible))]
    private bool isEmployeesSelected;

    // Вкладки истории скрываются, когда открыт список сотрудников.
    public bool IsHistoryTabsVisible => !IsEmployeesSelected;

    public HistoryViewModel(
        SalesHistoryView salesHistory,
        ReceiptsHistoryView receiptsHistory,
        ShiftHistoryView shiftsHistory,
        EmployeesView employeesView,
        ISessionService session,
        IMessenger messenger)
    {
        _salesHistory = salesHistory;
        _receiptsHistory = receiptsHistory;
        _shiftsHistory = shiftsHistory;
        _employeesView = employeesView;
        Session = session;
        _messenger = messenger;
    }

    public Task InitializeAsync() => SwitchAsync(0);

    private async Task SwitchAsync(int tab)
    {
        if (_currentTab == tab)
            return;

        _currentTab = tab;
        IsEmployeesSelected = false;
        IsSalesSelected = tab == 0;
        IsReceiptsSelected = tab == 1;
        IsShiftsSelected = tab == 2;

        switch (tab)
        {
            case 0:
                CurrentView = _salesHistory;
                await _salesHistory.LoadAsync();
                break;
            case 1:
                CurrentView = _receiptsHistory;
                await _receiptsHistory.LoadAsync();
                break;
            case 2:
                CurrentView = _shiftsHistory;
                await _shiftsHistory.LoadAsync();
                break;
        }
    }

    [RelayCommand]
    private Task ShowSalesAsync() => SwitchAsync(0);

    [RelayCommand]
    private Task ShowReceiptsAsync() => SwitchAsync(1);

    [RelayCommand]
    private Task ShowShiftsAsync() => SwitchAsync(2);

    [RelayCommand]
    private Task GoWarehouseAsync() => Shell.Current.GoToAsync($"//{nameof(WarehousePage)}");

    [RelayCommand]
    private Task GoSaleAsync() => Shell.Current.GoToAsync($"//{nameof(SalePage)}");

    // Как в исходном HistoryPage: управление сменой осталось на странице склада.

    [RelayCommand]
    private async Task ShowEmployees()
    {
        _currentTab = -1;
        IsSalesSelected = false;
        IsReceiptsSelected = false;
        IsShiftsSelected = false;
        IsEmployeesSelected = true;
        CurrentView = _employeesView;

        // Список должен быть актуальным сразу при открытии вкладки.
        await _employeesView.OnAppearingAsync();
    }

    [RelayCommand]
    private async Task SignOut()
    {
        // Смена остаётся открытой: закрываем только текущую сессию.
        _messenger.Send(new SignOutMessage());
        Session.SignOut();

        // Возвращаем страницу в исходное состояние для следующего входа.
        _currentTab = -1;
        IsEmployeesSelected = false;
        IsSalesSelected = false;
        IsReceiptsSelected = false;
        IsShiftsSelected = false;

        var shell = Shell.Current;
        if (shell is null)
            return;

        await shell.GoToAsync("//WelcomePage", animate: false);

        if (shell.CurrentPage?.BindingContext is WelcomeViewModel welcomeViewModel)
            await welcomeViewModel.InitializeAsync();
    }

    [RelayCommand]
    private async Task GoShiftAsync()
    {
        //var services = Application.Current?.Handler?.MauiContext?.Services;
        //if (services == null) return;

        //var popup = services.GetRequiredService<ManageShiftPopup>();

        //await popup.InitializeAsync();

        //await Shell.Current.ShowPopupAsync(popup);

        if (_isManagingShift)
            return;

        _isManagingShift = true;

        try
        {
            var shell = Shell.Current;
            if (shell is null)
                return;

            // Администратор не открывает кассовую сверку:
            // у него нет собственной смены. Сразу завершаем сессию
            // и возвращаем приложение на экран авторизации.
            if (Session.IsAdmin)
            {
                Session.SignOut();
                await shell.GoToAsync("//WelcomePage", animate: false);

                // WelcomePage может уже существовать в Shell, поэтому
                // обновляем её данные после возврата на экран авторизации.
                if (shell.CurrentPage?.BindingContext is WelcomeViewModel welcomeViewModel)
                    await welcomeViewModel.InitializeAsync();

                return;
            }

            // Для кассира сохраняется прежний сценарий закрытия смены.
            var services = Application.Current?.Handler?.MauiContext?.Services;
            if (services is null)
                return;

            var popup = services.GetRequiredService<ManageShiftPopup>();
            await popup.InitializeAsync();
            await shell.ShowPopupAsync(popup);
        }
        finally
        {
            _isManagingShift = false;
        }
    }
}
