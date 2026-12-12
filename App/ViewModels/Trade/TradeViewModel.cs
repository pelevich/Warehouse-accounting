using App.Messages;
using App.Views;
using App.Views.Popups;
using App.Views.Trade;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Services.DTO;
using Services.Interfaces.service;

namespace App.ViewModels
{
    public partial class TradeViewModel : ObservableObject
    {

        private readonly SaleView _saleView;
        private readonly EmployeesView _employeesView;
        private readonly IMessenger _messenger;
        //private readonly HistoryView _salesHistoryView;
        private bool _isManagingShift;

        public ISessionService Session { get; }

        [ObservableProperty]
        public View currentView;

        [ObservableProperty]
        private bool isSaleSelected = true;

        [ObservableProperty]
        private bool isEmployeesSelected;


        public TradeViewModel(SaleView saleView,
            ISessionService session,
            EmployeesView employeesView,
            IMessenger messenger
            )
        {
            _saleView = saleView;
            CurrentView = saleView;
            Session = session;
            _employeesView = employeesView;
            _messenger = messenger;
        }

        [RelayCommand]
        private async Task ManageShift()
        {
            //var services = Application.Current?.Handler?.MauiContext?.Services;
            //if (services == null) return;

            //var popup = services.GetRequiredService<ManageShiftPopup>();

            //await popup.InitializeAsync();

            //await Shell.Current.ShowPopupAsync(popup);
            // Защита от повторного нажатия, пока выполняется выход/закрытие смены.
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

        [RelayCommand]
        public async Task WarehousePage() => await Shell.Current.GoToAsync($"//{nameof(WarehousePage)}");

        [RelayCommand]
        public async Task HistoryPage() =>
            await Shell.Current.GoToAsync($"//{nameof(HistoryPage)}");

        [RelayCommand]
        private void ShowSale()
        {
            CurrentView = _saleView;
            IsSaleSelected = true;
            IsEmployeesSelected = false;
        }

        [RelayCommand]
        private async Task ShowEmployees()
        {
            CurrentView = _employeesView;
            IsSaleSelected = false;
            IsEmployeesSelected = true;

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
            CurrentView = _saleView;
            IsSaleSelected = true;
            IsEmployeesSelected = false;

            var shell = Shell.Current;
            if (shell is null)
                return;

            await shell.GoToAsync("//WelcomePage", animate: false);

            if (shell.CurrentPage?.BindingContext is WelcomeViewModel welcomeViewModel)
                await welcomeViewModel.InitializeAsync();
        }

        //[RelayCommand]
        //private async Task ShowSalesHistory()
        //{
        //    CurrentView = _salesHistoryView;

        //    await _salesHistoryView.ShowAsync(
        //        HistoryKind.Sales);
        //}
    }
}
