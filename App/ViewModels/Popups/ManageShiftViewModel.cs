using System.Globalization;
using System.IO;
using System.Threading;
using CommunityToolkit.Maui.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Services.Interfaces.service;

namespace App.ViewModels.Popups;

public partial class ManageShiftViewModel : ObservableObject
{
    private readonly IWorkShiftService _shifts;
    private readonly IInventoryReportService _reportService;
    private Guid _shiftId;
    private DateTime _shiftOpenedAt;
    private decimal _expectedCash;
    private decimal _actualCash;

    public event Action? CloseRequested;

    [ObservableProperty] private string actualCashText = "0,00";
    [ObservableProperty] private string expectedCashText = "0,00 ₽";
    [ObservableProperty] private string actualCashReportText = "0,00 ₽";
    [ObservableProperty] private string differenceText = "0,00 ₽";
    [ObservableProperty] private Color differenceColor = Color.FromArgb("#21834D");
    [ObservableProperty] private string employeeName = "";
    [ObservableProperty] private int salesCount;
    [ObservableProperty] private int soldUnits;
    [ObservableProperty] private string totalRevenueText = "0,00 ₽";
    [ObservableProperty] private string donationRevenueText = "0,00 ₽";
    [ObservableProperty] private string cashRevenueText = "0,00 ₽";
    [ObservableProperty] private string cardRevenueText = "0,00 ₽";
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string pdfButtonText = "↓ Скачать PDF";
    [ObservableProperty] private bool isInputVisible = true;
    [ObservableProperty] private bool isReportVisible;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isPdfBusy;

    public bool IsNotBusy => !IsBusy;
    public bool IsPdfNotBusy => !IsPdfBusy;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool ShiftWasClosed { get; private set; }

    public ManageShiftViewModel(
        IWorkShiftService shifts,
        IInventoryReportService reportService)
    {
        _shifts = shifts;
        _reportService = reportService;
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));
    partial void OnIsPdfBusyChanged(bool value) => OnPropertyChanged(nameof(IsPdfNotBusy));

    partial void OnActualCashTextChanged(string value)
    {
        if (HasError)
            ErrorMessage = "";
    }

    private static string Money(decimal value) =>
        value.ToString("N2", CultureInfo.GetCultureInfo("ru-RU")) + " ₽";

    public async Task InitializeAsync()
    {
        IsBusy = true;
        try
        {
            var shift = await _shifts.GetOpenShiftAsync()
                ?? throw new InvalidOperationException("Нет открытой смены.");

            _shiftId = shift.Id;
            _shiftOpenedAt = shift.OpenedAt;

            // Ожидаемая наличность включает наличные продажи и пожертвования.
            var report = await _shifts.GetShiftReportAsync(_shiftId);
            _expectedCash = Convert.ToDecimal(report.CashCollected);
            ExpectedCashText = Money(_expectedCash);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsBusy && !ShiftWasClosed)
            CloseRequested?.Invoke();
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (IsBusy)
            return;

        if (_shiftId == Guid.Empty)
        {
            ErrorMessage = "Данные смены не загружены.";
            return;
        }

        if (!TryParseCash(ActualCashText, out var actual))
        {
            ErrorMessage = "Введите корректную неотрицательную сумму (до 2 знаков после запятой).";
            return;
        }

        IsBusy = true;
        ErrorMessage = "";

        try
        {
            // Закрываем смену штатным сервисом. Модель БД не меняется.
            var report = await _shifts.CloseShiftAsync(_shiftId);
            _actualCash = actual;
            ShiftWasClosed = true;

            _shiftOpenedAt = report.OpenedAt;
            EmployeeName = report.EmployeeFullName;
            SoldUnits = report.SoldUnits;
            SalesCount = report.SalesCount;
            TotalRevenueText = Money(Convert.ToDecimal(report.TotalRevenue));
            DonationRevenueText = Money(Convert.ToDecimal(report.TotalDonations));
            CashRevenueText = Money(Convert.ToDecimal(report.CashCollected));
            CardRevenueText = Money(Convert.ToDecimal(report.CardCollected));
            _expectedCash = Convert.ToDecimal(report.CashCollected);
            ExpectedCashText = Money(_expectedCash);
            ActualCashReportText = Money(_actualCash);

            var difference = _actualCash - _expectedCash;
            DifferenceText = (difference > 0 ? "+" : "") + Money(difference);
            DifferenceColor = difference == 0
                ? Color.FromArgb("#21834D")
                : Color.FromArgb("#C07B32");

            IsInputVisible = false;
            IsReportVisible = true;
        }
        catch (Exception ex)
        {
            ErrorMessage = "Не удалось закрыть смену: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DownloadPdfAsync()
    {
        if (!ShiftWasClosed || _shiftId == Guid.Empty || IsPdfBusy)
            return;

        IsPdfBusy = true;
        PdfButtonText = "Формирование PDF...";

        try
        {
            // Используем тот же генератор, что и в истории смен.
            var pdfBytes = await _reportService.GenerateShiftPdfAsync(_shiftId);
            if (pdfBytes is null || pdfBytes.Length == 0)
                throw new InvalidOperationException("Генератор вернул пустой PDF-файл.");

            var fileName = $"Отчёт_смена_{_shiftOpenedAt.ToLocalTime():yyyyMMdd_HHmm}.pdf";
            using var stream = new MemoryStream(pdfBytes);

            // FileSaver открывает стандартное окно Windows «Сохранение».
            var saveResult = await FileSaver.Default.SaveAsync(
                fileName,
                stream,
                CancellationToken.None);

            if (saveResult.IsSuccessful)
            {
                await Shell.Current.DisplayAlert(
                    "Отчёт сохранён",
                    $"PDF-файл сохранён:\n{saveResult.FilePath}",
                    "OK");
            }
            else if (saveResult.Exception is not null)
            {
                await Shell.Current.DisplayAlert(
                    "Ошибка сохранения",
                    saveResult.Exception.Message,
                    "OK");
            }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlert(
                "Не удалось сформировать отчёт",
                ex.Message,
                "OK");
        }
        finally
        {
            IsPdfBusy = false;
            PdfButtonText = "↓ Скачать PDF";
        }
    }

    [RelayCommand]
    private void Done()
    {
        if (ShiftWasClosed && !IsPdfBusy)
            CloseRequested?.Invoke();
    }

    private static bool TryParseCash(string? input, out decimal result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var normalized = input.Trim()
            .Replace(" ", "")
            .Replace("\u00A0", "")
            .Replace(',', '.');

        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out result))
            return false;

        return result >= 0 && decimal.Round(result, 2) == result;
    }
}
