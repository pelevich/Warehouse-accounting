using App.Messages;
using App.Model.Trade;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Services.Interfaces.service;
using System.Collections.ObjectModel;
using System.Globalization;

namespace App.ViewModels.Trade.Tabs
{
    public partial class SaleViewModel : ObservableObject, IRecipient<SignOutMessage>
    {
        private readonly IProductService _productService;
        private readonly ISaleService _saleService;
        private readonly IInventoryItemService _inventoryItemService;
        private readonly ILogger<SaleViewModel> _logger;
        private readonly IMessenger _messenger;

        // Товары в чеке и результаты поиска.
        [ObservableProperty]
        private ObservableCollection<SaleItemModel> saleItemModels = new();

        [ObservableProperty]
        private ObservableCollection<SearchItemModel> searchItemModels = new();

        [ObservableProperty]
        private string selectedOption = "Наличный способ";

        [ObservableProperty]
        private string change = string.Empty;

        // Вводимая кассиром сумма. Строка нужна, чтобы пользователь мог
        // спокойно набрать число, включая промежуточные состояния вроде "100,".
        [ObservableProperty]
        private string paidAmountText = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasPaymentError))]
        private string paymentError = string.Empty;

        [ObservableProperty]
        private string donationAmountText = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasDonation))]
        [NotifyPropertyChangedFor(nameof(TotalPayable))]
        private decimal donationAmount;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasDonationError))]
        private string donationError = string.Empty;

        [ObservableProperty]
        private bool canDonateChange;

        [ObservableProperty]
        private bool canCompleteSale;

        [ObservableProperty]
        private bool isSaleInProgress;

        public bool IsCashPayment => SelectedOption == "Наличный способ";
        public bool HasPaymentError => !string.IsNullOrEmpty(PaymentError);
        public bool HasDonation => DonationAmount > 0m;
        public bool HasDonationError => !string.IsNullOrEmpty(DonationError);
        public decimal TotalPayable => TotalAmount + DonationAmount;

        [ObservableProperty]
        private string searchLine = string.Empty;

        [ObservableProperty]
        private bool hasSuggestions;

        [ObservableProperty]
        private SearchItemModel? selectedSearchItem;

        [ObservableProperty]
        private decimal selectedPrice;

        [ObservableProperty]
        private string requestedQuantityText = "1";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasQuantityNotice))]
        private string quantityNotice = string.Empty;

        // Показываем, что количество было автоматически уменьшено до остатка.
        public bool HasQuantityNotice => !string.IsNullOrWhiteSpace(QuantityNotice);

        [ObservableProperty]
        private int availableQuantity;

        [ObservableProperty]
        private decimal selectedLineTotal;

        [ObservableProperty]
        private bool canAddToCart;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TotalPayable))]
        private decimal totalAmount;

        private CancellationTokenSource? _searchCts;

        // Ключ - Id товара. Значение - его позиция в текущем чеке.
        private readonly Dictionary<object, SaleItemModel> _cartByProductId = new();

        // Обратный индекс нужен кнопкам +/- и удалению позиции из чека.
        private readonly Dictionary<SaleItemModel, object> _productIdByCartItem = new();

        // Последний полученный складской остаток по каждому товару.
        private readonly Dictionary<object, int> _stockByProductId = new();
        private readonly SemaphoreSlim _productLookup = new(1);
        private int _pendingScans;

        // Защита от повторного срабатывания при программном изменении количества.
        private bool _isClampingQuantity;

        [ObservableProperty]
        private string? scanError;

        public List<string> Options { get; } = new()
        {
            "Наличный способ",
            "Безналичный способ"
        };

        public SaleViewModel(
            IProductService productService,
            IInventoryItemService inventoryItemService,
            ISaleService saleService,
            ILogger<SaleViewModel> logger,
            IMessenger messenger)
        {
            _productService = productService;
            _inventoryItemService = inventoryItemService;
            _saleService = saleService;
            _logger = logger;
            _messenger = messenger;

            _messenger.Register<SignOutMessage>(this);

            SaleItemModels.CollectionChanged += (_, _) =>
            {
                CleanupCartIndexes();
                RecalculateCartTotal();
                UpdateSelectedProductInfo();
            };

            StartCatalogQuery(string.Empty, false);
        }

        public void Receive(SignOutMessage message)
        {
            MainThread.BeginInvokeOnMainThread(ResetForSignOut);
        }

        private void ResetForSignOut()
        {
            // Не выбиваем данные из-под завершающейся продажи.
            if (IsSaleInProgress)
                return;

            SaleItemModels.Clear();
            PaidAmountText = string.Empty;
            DonationAmountText = string.Empty;
            Change = string.Empty;
            SelectedSearchItem = null;
            RequestedQuantityText = "1";
            QuantityNotice = string.Empty;
            ScanError = null;
            SearchLine = string.Empty;
            _stockByProductId.Clear();
            StartCatalogQuery(string.Empty, false);
        }

        private void StartCatalogQuery(string? value, bool debounce)
        {
            _searchCts?.Cancel();

            var cts = new CancellationTokenSource();
            _searchCts = cts;

            _ = LoadCatalogAsync(value?.Trim() ?? string.Empty, debounce, cts);
        }

        private async Task LoadCatalogAsync(string query, bool debounce,
            CancellationTokenSource cts)
        {
            try
            {
                if (debounce)
                    await Task.Delay(300, cts.Token);

                // Пустой запрос должен возвращать ВСЕ товары из сервиса.
                // Ниже в PerformSearchAsync отфильтровываются нулевые остатки.
                await _productLookup.WaitAsync(cts.Token);
                try
                {
                    await PerformSearchAsync(query, cts.Token);
                }
                finally
                {
                    _productLookup.Release();
                }
            }
            catch (OperationCanceledException)
            {
                // Запущен следующий поиск.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка загрузки каталога товаров");
            }
        }

        partial void OnSearchLineChanged(string value)
        {
            StartCatalogQuery(value, true);
        }

        partial void OnSelectedOptionChanged(string value)
        {
            OnPropertyChanged(nameof(IsCashPayment));
            UpdatePaymentState();
        }

        partial void OnPaidAmountTextChanged(string value)
        {
            UpdatePaymentState();
        }

        partial void OnDonationAmountTextChanged(string value)
        {
            UpdatePaymentState();
        }

        partial void OnTotalAmountChanged(decimal value)
        {
            UpdatePaymentState();
        }

        private static bool TryParseMoney(string? text, out decimal amount)
        {
            amount = 0m;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string normalized = text.Trim()
                .Replace(" ", "")
                .Replace("\u00A0", "")
                .Replace(',', '.');

            if (!decimal.TryParse(
                    normalized,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out amount))
                return false;

            return amount >= 0m && decimal.Round(amount, 2) == amount;
        }

        private void UpdatePaymentState()
        {
            if (string.IsNullOrWhiteSpace(DonationAmountText))
            {
                DonationAmount = 0m;
                DonationError = string.Empty;
            }
            else if (!TryParseMoney(DonationAmountText, out decimal parsedDonation))
            {
                DonationAmount = 0m;
                DonationError = "Введите корректную сумму пожертвования (не более 2 знаков после запятой).";
            }
            else
            {
                DonationAmount = parsedDonation;
                DonationError = string.Empty;
            }

            bool hasItemsOrDonation = SaleItemModels.Count > 0 || DonationAmount > 0m;

            // При безналичной оплате сумму полученных наличных не запрашиваем.
            if (!IsCashPayment)
            {
                PaymentError = string.Empty;
                Change = string.Empty;
                CanDonateChange = false;
                CanCompleteSale = hasItemsOrDonation && !HasDonationError && !IsSaleInProgress;
                DonateChangeCommand.NotifyCanExecuteChanged();
                return;
            }

            Change = "0,00 ₽";
            CanCompleteSale = false;
            CanDonateChange = false;

            bool hasPaidText = !string.IsNullOrWhiteSpace(PaidAmountText);
            decimal paid = 0m;
            bool paidValid = false;

            if (hasPaidText)
            {
                if (!TryParseMoney(PaidAmountText, out paid))
                {
                    PaymentError = "Введите корректную сумму (не более 2 знаков после запятой).";
                    DonateChangeCommand.NotifyCanExecuteChanged();
                    return;
                }
                paidValid = true;
            }

            // Кнопка «Оставить сдачу на пожертвование»:
            // вычисляется как внесенная сумма - сумма чека = пожертвование.
            if (paidValid && paid > TotalAmount)
            {
                decimal changeToDonate = paid - TotalAmount;
                CanDonateChange = !IsSaleInProgress && DonationAmount != changeToDonate;
            }

            if (HasDonationError)
            {
                PaymentError = string.Empty;
                DonateChangeCommand.NotifyCanExecuteChanged();
                return;
            }

            if (!hasItemsOrDonation)
            {
                PaymentError = string.Empty;
                DonateChangeCommand.NotifyCanExecuteChanged();
                return;
            }

            if (!hasPaidText)
            {
                // Если проводится отдельное пожертвование без товаров,
                // поле «Оплачено» можно не заполнять: внесённая сумма равна пожертвованию.
                if (SaleItemModels.Count == 0 && DonationAmount > 0m)
                {
                    PaymentError = string.Empty;
                    Change = "0,00 ₽";
                    CanCompleteSale = !IsSaleInProgress;
                }
                else
                {
                    PaymentError = "Укажите сумму, полученную от покупателя.";
                }
                DonateChangeCommand.NotifyCanExecuteChanged();
                return;
            }

            if (paid < TotalPayable)
            {
                PaymentError = $"Не хватает {TotalPayable - paid:N2} ₽ до суммы чека.";
                DonateChangeCommand.NotifyCanExecuteChanged();
                return;
            }

            PaymentError = string.Empty;
            Change = $"{paid - TotalPayable:N2} ₽";
            CanCompleteSale = !IsSaleInProgress;
            DonateChangeCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand(CanExecute = nameof(CanDonateChange))]
        private void DonateChange()
        {
            if (!IsCashPayment || IsSaleInProgress)
                return;

            if (!TryParseMoney(PaidAmountText, out decimal paid) || paid <= TotalAmount)
                return;

            decimal donation = paid - TotalAmount;
            DonationAmountText = donation.ToString("0.##", CultureInfo.CurrentCulture);
        }

        private async Task DebouncedSearchAsync(string query, CancellationTokenSource cts)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(query))
                {
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        if (cts.IsCancellationRequested) return;
                        SearchItemModels.Clear();
                        HasSuggestions = false;
                        SelectedSearchItem = null;
                    });
                    return;
                }

                await Task.Delay(300, cts.Token);
                await PerformSearchAsync(query.Trim(), cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Новый ввод отменил предыдущий поиск.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка поиска товара");
            }
            finally
            {
                if (ReferenceEquals(_searchCts, cts))
                    _searchCts = null;

                cts.Dispose();
            }
        }

        private async Task PerformSearchAsync(string query, CancellationToken ct)
        {
            var products = await _productService.SearchAsync(query, ct);
            ct.ThrowIfCancellationRequested();

            // Сначала собираем результаты, потом одним проходом обновляем UI.
            var foundItems = new List<SearchItemModel>();

            foreach (var product in products)
            {
                ct.ThrowIfCancellationRequested();

                var invItem = await _inventoryItemService.GetByProductIdAsync(product.Id, ct);
                ct.ThrowIfCancellationRequested();

                if (invItem is null || invItem.Quantity <= 0)
                    continue;

                // В исходном сервисе Quantity nullable (использовалось .Value).
                // Для штучных товаров берём только целое неотрицательное количество.
                int stock = invItem?.Quantity is { } quantity
                    ? Math.Max(0, (int)Math.Min(int.MaxValue,
                        Math.Floor(Convert.ToDecimal(quantity, CultureInfo.InvariantCulture))))
                    : 0;

                foundItems.Add(new SearchItemModel
                {
                    Id = product.Id,
                    Name = product.Name,
                    Barcode = product.Barcode,
                    Price = product.Price,
                    Quantity = stock
                });
            }

            if (ct.IsCancellationRequested) return;

            SearchItemModels.Clear();

            foreach (var item in foundItems)
            {
                SearchItemModels.Add(item);
                _stockByProductId[item.Id] = GetStockFromSearchItem(item);
            }

            HasSuggestions = SearchItemModels.Count > 0;

            // Остатки могли измениться после обновления каталога.
            IncrementCartItemCommand.NotifyCanExecuteChanged();

            // Не оставляем выбранным объект от старого набора результатов.
            if (SelectedSearchItem is { } oldSelection)
            {
                SelectedSearchItem = SearchItemModels.FirstOrDefault(
                    item => Equals(item.Id, oldSelection.Id));
            }
        }

        partial void OnSelectedSearchItemChanged(SearchItemModel? value)
        {
            QuantityNotice = string.Empty;
            RequestedQuantityText = "1";
            UpdateSelectedProductInfo();
        }

        partial void OnRequestedQuantityTextChanged(string value)
        {
            // Это изменение сделали мы сами при ограничении количества.
            if (_isClampingQuantity)
                return;

            if (SelectedSearchItem is null)
            {
                QuantityNotice = string.Empty;
                UpdateSelectedProductInfo();
                return;
            }

            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out int entered) &&
                entered > AvailableQuantity)
            {
                // В поле нельзя оставить число больше доступного остатка,
                // но пользователь должен видеть, что значение изменилось.
                ClampRequestedQuantityToAvailable(AvailableQuantity, entered);
                UpdateSelectedProductInfo();
                return;
            }

            QuantityNotice = string.Empty;
            UpdateSelectedProductInfo();
        }

        private void ClampRequestedQuantityToAvailable(int available, int? requested = null)
        {
            if (available > 0)
            {
                QuantityNotice = requested.HasValue && requested.Value > available
                    ? $"На складе доступно только {available} шт. "
                    : $"На складе доступно только {available} шт. ";
            }
            else
            {
                QuantityNotice = "Товара нет в наличии.";
            }

            _isClampingQuantity = true;
            try
            {
                RequestedQuantityText = available.ToString(CultureInfo.CurrentCulture);
            }
            finally
            {
                _isClampingQuantity = false;
            }
        }

        private void UpdateSelectedProductInfo()
        {
            if (SelectedSearchItem is not { } product)
            {
                SelectedPrice = 0m;
                AvailableQuantity = 0;
                SelectedLineTotal = 0m;
                CanAddToCart = false;
                return;
            }

            SelectedPrice = Convert.ToDecimal(product.Price, CultureInfo.InvariantCulture);
            int stock = GetStock(product);
            int alreadyInCart = FindCartItem(product) is { } cartItem
                ? GetCartQuantity(cartItem)
                : 0;

            AvailableQuantity = Math.Max(0, stock - alreadyInCart);

            bool isValid = int.TryParse(RequestedQuantityText,
                NumberStyles.Integer, CultureInfo.CurrentCulture, out int quantity)
                && quantity > 0;

            if (isValid && quantity > AvailableQuantity)
            {
                int requested = quantity;
                quantity = AvailableQuantity;
                isValid = quantity > 0;
                ClampRequestedQuantityToAvailable(AvailableQuantity, requested);
            }

            CanAddToCart = isValid && quantity <= AvailableQuantity;
            SelectedLineTotal = CanAddToCart ? SelectedPrice * quantity : 0m;
        }

        [RelayCommand]
        private void SelectProduct(SearchItemModel? product)
        {
            SelectedSearchItem = product;
        }

        [RelayCommand]
        private void AddSelectedToCart()
        {
            if (SelectedSearchItem is not { } product || !CanAddToCart)
                return;

            if (int.TryParse(RequestedQuantityText, NumberStyles.Integer,
                    CultureInfo.CurrentCulture, out int quantity))
            {
                AddToCart(product, quantity);
            }
        }

        [RelayCommand]
        private void QuickAddProduct(SearchItemModel? product)
        {
            if (product is null) return;

            SelectedSearchItem = product;
            AddToCart(product, 1);
        }

        public async Task AddScannedProductAsync(string? barcode)
        {
            if (string.IsNullOrWhiteSpace(barcode) || IsSaleInProgress)
                return;

            _pendingScans++;
            await _productLookup.WaitAsync();
            try
            {
                ScanError = null;
                var product = await _productService.GetByBarcodeAsync(barcode);
                if (product is null)
                {
                    ScanError = "Товар с таким штрихкодом не найден.";
                    return;
                }

                var inventory = await _inventoryItemService.GetByProductIdAsync(product.Id);
                var item = new SearchItemModel
                {
                    Id = product.Id,
                    Name = product.Name,
                    Barcode = product.Barcode,
                    Price = product.Price,
                    Quantity = inventory?.Quantity ?? 0
                };

                _stockByProductId[item.Id] = GetStockFromSearchItem(item);
                var inCart = FindCartItem(item)?.Quantity ?? 0;
                if (inCart >= GetStock(item))
                {
                    ScanError = "Недостаточно товара на складе.";
                    return;
                }

                AddToCart(item, 1);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка добавления товара по штрихкоду");
                ScanError = "Не удалось добавить товар по штрихкоду.";
            }
            finally
            {
                _pendingScans--;
                _productLookup.Release();
            }
        }

        private void AddToCart(SearchItemModel product, int quantity)
        {
            if (quantity <= 0) return;

            var existing = FindCartItem(product);
            int inCart = existing?.Quantity ?? 0;

            int remaining = Math.Max(0, GetStock(product) - inCart);
            if (quantity > remaining) return;

            QuantityNotice = string.Empty;

            if (existing is not null)
            {
                existing.Quantity += quantity;
            }
            else
            {
                // Поля SaleItemModel предполагаются такими же, как в разметке чека.
                var newItem = new SaleItemModel
                {
                    Id = product.Id,
                    Name = product.Name,
                    Price = product.Price,
                    Quantity = quantity,
                    Barcode = product.Barcode
                };

                _cartByProductId[product.Id] = newItem;
                _productIdByCartItem[newItem] = product.Id;
                SaleItemModels.Add(newItem);
            }

            RecalculateCartTotal();
            UpdateSelectedProductInfo();
        }

        // Кнопка «+» доступна, только пока в чеке меньше товара, чем на складе.
        private bool CanIncrementCartItem(SaleItemModel? item)
        {
            if (item is null || !SaleItemModels.Contains(item)) return false;
            if (!_productIdByCartItem.TryGetValue(item, out var productId)) return false;
            if (!_stockByProductId.TryGetValue(productId, out int stock)) return false;

            return GetCartQuantity(item) < stock;
        }

        [RelayCommand(CanExecute = nameof(CanIncrementCartItem))]
        private void IncrementCartItem(SaleItemModel? item)
        {
            if (!CanIncrementCartItem(item) || item is null) return;

            QuantityNotice = string.Empty;
            item.Quantity += 1;
            RecalculateCartTotal();
            UpdateSelectedProductInfo();
        }

        [RelayCommand]
        private void DecrementCartItem(SaleItemModel? item)
        {
            if (item is null || !SaleItemModels.Contains(item)) return;
            if (GetCartQuantity(item) <= 1) return;

            QuantityNotice = string.Empty;
            item.Quantity -= 1;
            RecalculateCartTotal();
            UpdateSelectedProductInfo();
        }

        [RelayCommand]
        private void RemoveCartItem(SaleItemModel? item)
        {
            if (item is null) return;
            QuantityNotice = string.Empty;
            SaleItemModels.Remove(item);
        }

        //[RelayCommand]
        //private async Task Sale()
        //{
        //    if (IsSaleInProgress) return;

        //    // Повторяем проверку даже при неактивной кнопке в интерфейсе.
        //    UpdatePaymentState();
        //    if (SaleItemModels.Count == 0 || !CanCompleteSale)
        //    {
        //        await Shell.Current.DisplayAlert(
        //            "Продажа невозможна",
        //            IsCashPayment && !string.IsNullOrWhiteSpace(PaymentError)
        //                ? PaymentError
        //                : "Проверьте состав чека и способ оплаты.",
        //            "ОК");
        //        return;
        //    }

        //    // Сдача вычисляется из введённой суммы, а не из строки Change.
        //    decimal changeAmount = 0m;
        //    if (IsCashPayment)
        //    {
        //        var text = PaidAmountText.Trim().Replace(',', '.');
        //        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint,
        //                CultureInfo.InvariantCulture, out var paid)
        //            || paid < TotalAmount || paid < 0m
        //            || decimal.Round(paid, 2) != paid)
        //        {
        //            UpdatePaymentState();
        //            await Shell.Current.DisplayAlert(
        //                "Недостаточная оплата",
        //                "Полученная сумма не должна быть меньше стоимости чека.",
        //                "ОК");
        //            return;
        //        }
        //        changeAmount = paid - TotalAmount;
        //    }

        //    IsSaleInProgress = true;
        //    UpdatePaymentState();

        //    try
        //    {
        //        // Запоминаем позиции. Не изменяем коллекцию во время сохранения.
        //        var items = SaleItemModels.ToArray();
        //        var saleId = Guid.NewGuid();

        //        await _saleService.AddAsync(saleId, SelectedOption, CancellationToken.None);
        //        foreach (var item in items)
        //        {
        //            await _saleService.AddItemAsync(
        //                item.Barcode, item.Quantity, saleId, CancellationToken.None);
        //        }
        //        await _saleService.ConfirmAsync(saleId, CancellationToken.None);

        //        SaleItemModels.Clear();
        //        PaidAmountText = string.Empty;
        //        Change = string.Empty;
        //        SelectedSearchItem = null;
        //        RequestedQuantityText = "1";
        //        _stockByProductId.Clear();
        //        StartCatalogQuery(string.Empty, false);

        //        await Shell.Current.DisplayAlert(
        //            "Продажа завершена",
        //            IsCashPayment
        //                ? $"Продажа проведена. Сдача: {changeAmount:N2} ₽"
        //                : "Безналичная продажа проведена.",
        //            "ОК");
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, "Не удалось провести продажу");
        //        // Чек не очищается: его можно проверить и не потерять позиции.
        //        await Shell.Current.DisplayAlert(
        //            "Ошибка продажи",
        //            "Операция не завершена. Проверьте сохранённые продажи и остатки " +
        //            "перед повторным нажатием: часть записи могла сохраниться.\n\n" +
        //            ex.Message,
        //            "ОК");
        //    }
        //    finally
        //    {
        //        IsSaleInProgress = false;
        //        UpdatePaymentState();
        //    }
        //}

        private SaleItemModel? FindCartItem(SearchItemModel product)
        {
            return _cartByProductId.TryGetValue(product.Id, out var item) &&
                   SaleItemModels.Contains(item)
                ? item
                : null;
        }

        private int GetStock(SearchItemModel product)
        {
            return _stockByProductId.TryGetValue(product.Id, out var stock)
                ? stock
                : GetStockFromSearchItem(product);
        }

        private static int GetStockFromSearchItem(SearchItemModel item)
        {
            return Math.Max(0, (int)Math.Min(int.MaxValue,
                Math.Floor(Convert.ToDecimal(item.Quantity, CultureInfo.InvariantCulture))));
        }

        private static int GetCartQuantity(SaleItemModel item)
        {
            return Math.Max(0, Convert.ToInt32(item.Quantity, CultureInfo.InvariantCulture));
        }

        private void CleanupCartIndexes()
        {
            foreach (var entry in _productIdByCartItem.ToArray())
            {
                if (SaleItemModels.Contains(entry.Key)) continue;

                _productIdByCartItem.Remove(entry.Key);
                _cartByProductId.Remove(entry.Value);
            }
        }

        private void RecalculateCartTotal()
        {
            TotalAmount = SaleItemModels.Sum(item =>
                Convert.ToDecimal(item.Price, CultureInfo.InvariantCulture)
                * GetCartQuantity(item));

            // После добавления, изменения количества или удаления позиции
            // MAUI повторно проверит CanExecute для кнопок «+» в чеке.
            IncrementCartItemCommand.NotifyCanExecuteChanged();
            UpdatePaymentState();
        }

        [RelayCommand]
        private async Task Sale()
        {
            if (IsSaleInProgress || _pendingScans > 0) return;
            UpdatePaymentState();

            if ((SaleItemModels.Count == 0 && DonationAmount <= 0m) || !CanCompleteSale)
            {
                await Shell.Current.DisplayAlert(
                    "Продажа невозможна",
                    HasDonationError
                        ? DonationError
                        : IsCashPayment && !string.IsNullOrWhiteSpace(PaymentError)
                            ? PaymentError
                            : "Проверьте товары в чеке, сумму пожертвования и способ оплаты.",
                    "ОК");
                return;
            }

            // Блокировка от повторного нажатия распространяется на ВСЁ:
            // подтверждение платежа, запись продажи и очистку чека.
            IsSaleInProgress = true;
            UpdatePaymentState();
            try
            {
                if (IsCashPayment)
                    await SaleCashAsync();
                else
                    await SaleCardAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Не удалось провести продажу");
                await Shell.Current.DisplayAlert(
                    "Ошибка продажи",
                    "Сохранение не завершено. Если оплата уже принята, " +
                    "не принимайте её повторно: сначала проверьте платёж и запись продажи.\n\n" +
                    ex.Message,
                    "ОК");
            }
            finally
            {
                IsSaleInProgress = false;
                UpdatePaymentState();
            }
        }

        private async Task SaleCashAsync()
        {
            decimal paidAmount;
            if (string.IsNullOrWhiteSpace(PaidAmountText) && SaleItemModels.Count == 0 && DonationAmount > 0m)
            {
                paidAmount = DonationAmount;
            }
            else if (!TryParseMoney(PaidAmountText, out paidAmount) || paidAmount < TotalPayable)
            {
                await Shell.Current.DisplayAlert(
                    "Недостаточная оплата",
                    "Укажите сумму наличных не меньше итога чека.", "ОК");
                return;
            }

            await FinalizeSaleAsync("Наличный способ", paidAmount - TotalPayable);
        }

        private async Task SaleCardAsync()
        {
            await Shell.Current.DisplayAlert(
                    "Ошибка продажи",
                    "Оплата картой пока не реализована",
                    "ОК");
        }

        //private async Task CompleteSaleAsync(string paymentType, decimal changeAmount)
        //{
        //    if (IsSaleInProgress)
        //        return;

        //    IsSaleInProgress = true;
        //    UpdatePaymentState();

        //    try
        //    {
        //        var items = SaleItemModels.ToArray();
        //        var saleId = Guid.NewGuid();

        //        await _saleService.AddAsync(
        //            saleId,
        //            paymentType,
        //            CancellationToken.None);

        //        foreach (var item in items)
        //        {
        //            await _saleService.AddItemAsync(
        //                item.Barcode,
        //                item.Quantity,
        //                saleId,
        //                CancellationToken.None);
        //        }

        //        await _saleService.ConfirmAsync(
        //            saleId,
        //            CancellationToken.None);

        //        // Очищаем чек после успешной продажи
        //        SaleItemModels.Clear();

        //        PaidAmountText = string.Empty;
        //        Change = string.Empty;
        //        SelectedSearchItem = null;
        //        RequestedQuantityText = "1";

        //        _stockByProductId.Clear();
        //        StartCatalogQuery(string.Empty, false);

        //        string message = paymentType == "Наличный способ"
        //            ? $"Продажа проведена.\nСдача: {changeAmount:N2} ₽"
        //            : "Безналичная продажа проведена.";

        //        await Shell.Current.DisplayAlert(
        //            "Продажа завершена",
        //            message,
        //            "ОК");
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(
        //            ex,
        //            "Не удалось провести продажу");

        //        await Shell.Current.DisplayAlert(
        //            "Ошибка продажи",
        //            "Продажа не завершена. Проверьте сохранённые " +
        //            "чеки и остатки перед повторной попыткой.\n\n" +
        //            ex.Message,
        //            "ОК");
        //    }
        //    finally
        //    {
        //        IsSaleInProgress = false;
        //        UpdatePaymentState();
        //    }
        //}

        private async Task FinalizeSaleAsync(string paymentType, decimal changeAmount)
        {
            var lines = SaleItemModels
                .Select(item => (item.Barcode, item.Quantity))
                .ToArray();
            var donation = DonationAmount;

            var saleId = Guid.NewGuid();
            await _saleService.CompleteSaleAsync(
                saleId, paymentType, lines, donation, CancellationToken.None);

            // Очищаем интерфейс только после успешного коммита.
            SaleItemModels.Clear();
            PaidAmountText = string.Empty;
            DonationAmountText = string.Empty;
            Change = string.Empty;
            SelectedSearchItem = null;
            RequestedQuantityText = "1";
            _stockByProductId.Clear();
            StartCatalogQuery(string.Empty, false);

            string message;
            if (paymentType == "Наличный способ")
            {
                if (lines.Length == 0 && donation > 0m)
                {
                    message = $"Пожертвование проведено. Пожертвование: {donation:N2} ₽. Сдача: {changeAmount:N2} ₽";
                }
                else if (donation > 0m)
                {
                    message = $"Продажа проведена. Пожертвование: {donation:N2} ₽. Сдача: {changeAmount:N2} ₽";
                }
                else
                {
                    message = $"Продажа проведена. Сдача: {changeAmount:N2} ₽";
                }
            }
            else
            {
                message = donation > 0m
                    ? $"Оплата подтверждена кассиром. Пожертвование: {donation:N2} ₽."
                    : "Оплата подтверждена кассиром. Продажа проведена.";
            }

            await Shell.Current.DisplayAlert("Продажа завершена", message, "ОК");
        }
    }
}
