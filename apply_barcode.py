from pathlib import Path

changes = {}


def replace(file, old, new):
    path = Path(file)
    if path not in changes:
        changes[path] = path.read_bytes()

    data = changes[path]
    old = old.encode("utf-8")
    new = new.encode("utf-8")
    if b"\r\n" in data:
        old = old.replace(b"\n", b"\r\n")
        new = new.replace(b"\n", b"\r\n")

    if data.count(old) != 1:
        raise SystemExit(f"Не найден ожидаемый фрагмент: {file}\n{old.decode()}")

    changes[path] = data.replace(old, new, 1)


if not Path("Pos-system.slnx").is_file():
    raise SystemExit("Запустите скрипт из папки с Pos-system.slnx.")


replace(
    "Services/Interfaces/service/IProductService.cs",
    "        Task<IReadOnlyList<Product>> SearchAsync",
    """        Task<Product?> GetByBarcodeAsync(string barcode, CancellationToken ct = default);
        Task<IReadOnlyList<Product>> SearchAsync""",
)
replace(
    "Services/service/ProductService.cs",
    "        public async Task<IReadOnlyList<Product>> SearchAsync",
    """        public Task<Product?> GetByBarcodeAsync(string barcode, CancellationToken ct = default)
            => _unitOfWork.ProductRepository.GetByBarcodeAsync(barcode.Trim(), ct);

        public async Task<IReadOnlyList<Product>> SearchAsync""",
)

sale = "App/ViewModels/Trade/Tabs/SaleViewModel.cs"
replace(
    sale,
    "        private readonly Dictionary<object, int> _stockByProductId = new();",
    """        private readonly Dictionary<object, int> _stockByProductId = new();
        private readonly SemaphoreSlim _productLookup = new(1);
        private int _pendingScans;

        [ObservableProperty]
        private string? scanError;""",
)
replace(
    sale,
    "                await PerformSearchAsync(query, cts.Token);",
    """                await _productLookup.WaitAsync(cts.Token);
                try
                {
                    await PerformSearchAsync(query, cts.Token);
                }
                finally
                {
                    _productLookup.Release();
                }""",
)
replace(
    sale,
    "        private void AddToCart(SearchItemModel product, int quantity)",
    """        public async Task AddScannedProductAsync(string? barcode)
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

        private void AddToCart(SearchItemModel product, int quantity)""",
)
replace(
    sale,
    """        private async Task Sale()
        {
            if (IsSaleInProgress) return;""",
    """        private async Task Sale()
        {
            if (IsSaleInProgress || _pendingScans > 0) return;""",
)

sale_view = "App/Views/Trade/SaleView.xaml"
replace(
    sale_view,
    """            <Label Grid.Row="0" Text="Каталог товаров"
                   FontSize="20" FontAttributes="Bold" />""",
    """            <VerticalStackLayout Grid.Row="0" Spacing="4">
                <Label Text="Каталог товаров" FontSize="20" FontAttributes="Bold" />
                <Entry x:Name="ScanEntry"
                       Placeholder="Сканируйте штрихкод"
                       ReturnType="Search"
                       Completed="OnScanCompleted" />
                <Label Text="{Binding ScanError}" TextColor="#E58B8B" FontSize="12" />
            </VerticalStackLayout>""",
)
replace(
    sale_view + ".cs",
    "        InitializeComponent();\n    }",
    """        InitializeComponent();
        Loaded += (_, _) => ScanEntry.Dispatcher.Dispatch(() => ScanEntry.Focus());
    }

    private async void OnScanCompleted(object? sender, EventArgs e)
    {
        var barcode = ScanEntry.Text;
        ScanEntry.Text = string.Empty;
        ScanEntry.Focus();
        await _viewModel.AddScannedProductAsync(barcode);
    }""",
)

receipt = "App/ViewModels/Warehouse/Popups/AddReceiptItemViewModel.cs"
replace(
    receipt,
    "        private CancellationTokenSource? _searchCts;",
    """        private CancellationTokenSource? _searchCts;
        private readonly SemaphoreSlim _productLookup = new(1);
        private bool _isScanning;
        private bool _scanFailed;""",
)
replace(
    receipt,
    """            if (_suppressSearch == true) return;
            _ = DebouncedSearchAsync(value);
        }

        private async Task DebouncedSearchAsync""",
    """            if (_suppressSearch) return;
            _scanFailed = false;
            BarcodeError = null;
            _ = DebouncedSearchAsync(value);
        }

        public void CancelProductLookup() => _searchCts?.Cancel();

        public async Task<bool> SelectScannedProductAsync()
        {
            if (_isScanning || AddCommand.IsRunning || string.IsNullOrWhiteSpace(BarcodeText))
                return false;

            var barcode = BarcodeText.Trim();
            CancelProductLookup();
            _searchCts?.Dispose();
            _searchCts = new CancellationTokenSource();
            var ct = _searchCts.Token;
            _isScanning = true;
            BarcodeError = null;
            HasSuggestions = false;

            try
            {
                await _productLookup.WaitAsync(ct);
                try
                {
                    var product = await _productService.GetByBarcodeAsync(barcode, ct);
                    ct.ThrowIfCancellationRequested();
                    if (product is null)
                    {
                        _scanFailed = true;
                        BarcodeError = "Товар с таким штрихкодом не найден.";
                        return false;
                    }

                    SelectSuggestion(new ProductSuggestion
                    {
                        Id = product.Id,
                        Name = product.Name,
                        Barcode = product.Barcode,
                        Price = product.Price,
                        Description = product.Description
                    });
                    NameError = null;
                    return true;
                }
                finally
                {
                    _productLookup.Release();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Ошибка поиска товара по штрихкоду");
                _scanFailed = true;
                BarcodeError = "Не удалось найти товар по штрихкоду.";
                return false;
            }
            finally
            {
                _isScanning = false;
            }
        }

        private async Task DebouncedSearchAsync""",
)
replace(
    receipt,
    """                await Task.Delay(300, _searchCts.Token);

                await PerformSearchAsync(value, _searchCts.Token);""",
    """                var ct = _searchCts.Token;
                await Task.Delay(300, ct);
                await _productLookup.WaitAsync(ct);
                try
                {
                    await PerformSearchAsync(value, ct);
                }
                finally
                {
                    _productLookup.Release();
                }""",
)
replace(
    receipt,
    "            _suppressSearch = true;",
    """            _scanFailed = false;
            BarcodeError = null;
            _suppressSearch = true;""",
)
replace(
    receipt,
    """        private async Task Add()
        {
            NameError""",
    """        private async Task Add()
        {
            if (_isScanning || _scanFailed)
                return;

            CancelProductLookup();
            NameError""",
)

popup = "App/Views/Warehouse/Popups/AddReceiptItemPopup.xaml"
replace(
    popup,
    '<Entry Text="{Binding BarcodeText, Mode=TwoWay}"',
    """<Entry x:Name="BarcodeEntry"
                                   Text="{Binding BarcodeText, Mode=TwoWay}"
                                   ReturnType="Search"
                                   Completed="OnBarcodeCompleted" """.rstrip(),
)
replace(
    popup,
    '<Entry Text="{Binding Quantity, Mode=TwoWay}"',
    """<Entry x:Name="QuantityEntry"
                                       Text="{Binding Quantity, Mode=TwoWay}" """.rstrip(),
)
replace(
    popup + ".cs",
    "        _viewModel = viewModel;\n    }",
    """        _viewModel = viewModel;
        Opened += (_, _) => BarcodeEntry.Dispatcher.Dispatch(() => BarcodeEntry.Focus());
        Closed += (_, _) => _viewModel.CancelProductLookup();
    }

    private async void OnBarcodeCompleted(object? sender, EventArgs e)
    {
        if (await _viewModel.SelectScannedProductAsync())
            QuantityEntry.Focus();
    }""",
)

for path, data in changes.items():
    path.write_bytes(data)

print(f"Изменено файлов: {len(changes)}")