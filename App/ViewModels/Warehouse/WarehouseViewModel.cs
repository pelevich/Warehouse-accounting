using App.Messages;
using App.Views;
using App.Views.Popups;
using CommunityToolkit.Maui.Extensions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Services.DTO;
using Services.Interfaces.service;

namespace App.ViewModels
{
    public partial class WarehouseViewModel : ObservableObject
    {
        private readonly CatalogView _catalogView;
        private readonly StockView _stockView;
        private readonly ReceiptView _receiptView;
        private readonly EmployeesView _employeesView;
        private readonly IMessenger _messenger;
        //private readonly HistoryView _receiptHistoryView;
        public ISessionService Session { get; }
        private bool _initialized;
        private bool _isManagingShift;

        [ObservableProperty]
        private View? currentView;

        [ObservableProperty]
        private bool isCatalogSelected = true;

        [ObservableProperty]
        private bool isStockSelected;

        [ObservableProperty]
        private bool isReceiptSelected;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsWarehouseTabsVisible))]
        private bool isEmployeesSelected;

        // Когда открыт список сотрудников, вкладки склада скрываем:
        // они относятся к другой части раздела.
        public bool IsWarehouseTabsVisible => !IsEmployeesSelected;

        public WarehouseViewModel(
            CatalogView catalogView,
            StockView stockView,
            ReceiptView receiptView,
            ISessionService session,
            EmployeesView employeesView,
            IMessenger messenger)
        {
            _catalogView = catalogView;
            _stockView = stockView;
            _receiptView = receiptView;
            Session = session;
            _employeesView = employeesView;
            _messenger = messenger;
        }

        public async Task InitializeAsync()
        {
            if (_initialized) return;
            _initialized = true;

            CurrentView = _catalogView;
            SetActiveTab(0);
            await _catalogView.OnAppearingAsync();
        }

        private void SetActiveTab(int index)
        {
            IsCatalogSelected = index == 0;
            IsStockSelected = index == 1;
            IsReceiptSelected = index == 2;
            IsEmployeesSelected = index == 3;
        }

        [RelayCommand]
        private async Task ManageShift()
        {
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



        //[RelayCommand]
        //private Task SignOut() => _shiftUi.SignOutAsync();

        [RelayCommand]
        public async Task SalePage() =>
            await Shell.Current.GoToAsync($"//{nameof(SalePage)}");

        [RelayCommand]
        public async Task HistoryPage() =>
            await Shell.Current.GoToAsync($"//{nameof(HistoryPage)}");

        [RelayCommand]
        private async Task ShowCatalog()
        {
            CurrentView = _catalogView;
            SetActiveTab(0);
            await _catalogView.OnAppearingAsync();
        }

        [RelayCommand]
        private async Task ShowStock()
        {
            CurrentView = _stockView;
            SetActiveTab(1);
            await _stockView.OnAppearingAsync();
        }

        [RelayCommand]
        private async Task ShowReceipt()
        {
            CurrentView = _receiptView;
            SetActiveTab(2);
            await _receiptView.OnAppearingAsync();
        }

        [RelayCommand]
        private async Task ShowEmployees()
        {
            CurrentView = _employeesView;
            SetActiveTab(3);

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
            CurrentView = _catalogView;
            SetActiveTab(0);

            var shell = Shell.Current;
            if (shell is null)
                return;

            await shell.GoToAsync("//WelcomePage", animate: false);

            if (shell.CurrentPage?.BindingContext is WelcomeViewModel welcomeViewModel)
                await welcomeViewModel.InitializeAsync();
        }

        //[RelayCommand]
        //private async Task ShowReceiptHistory()
        //{
        //    CurrentView = _receiptHistoryView;

        //    await _receiptHistoryView.ShowAsync(
        //        HistoryKind.Receipts);
        //}
    }
}
