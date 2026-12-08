using Domain.Entities;
using Moq;
using Services.DTO;
using Services.Interfaces.repository;
using Services.Interfaces.service;
using Services.service;

namespace Pos_system.Test.Services
{
    public class SaleServiceTest
    {
        private readonly Mock<IUnitOfWork> _unitOfWorkMock;
        private readonly Mock<IProductRepository> _productRepoMock;
        private readonly Mock<IReceiptRepository> _receiptRepoMock;
        private readonly Mock<IReceiptItemRepository> _receiptItemRepoMock;
        private readonly Mock<IInventoryRepository> _inventoryRepoMock;
        private readonly Mock<IInventoryItemRepository> _inventoryItemRepoMock;
        private readonly Mock<ISaleRepository> _saleRepoMock;
        private readonly Mock<ISaleItemRepository> _saleItemRepoMock;
        private readonly ISaleService _saleService;

        public SaleServiceTest()
        {
            _productRepoMock = new Mock<IProductRepository>();
            _receiptRepoMock = new Mock<IReceiptRepository>();
            _receiptItemRepoMock = new Mock<IReceiptItemRepository>();
            _inventoryRepoMock = new Mock<IInventoryRepository>();
            _inventoryItemRepoMock = new Mock<IInventoryItemRepository>();
            _saleRepoMock = new Mock<ISaleRepository>();
            _saleItemRepoMock = new Mock<ISaleItemRepository>();

            _unitOfWorkMock = new Mock<IUnitOfWork>();
            _unitOfWorkMock.SetupGet(x => x.ProductRepository).Returns(_productRepoMock.Object);
            _unitOfWorkMock.SetupGet(x => x.ReceiptRepository).Returns(_receiptRepoMock.Object);
            _unitOfWorkMock.SetupGet(x => x.ReceiptItemRepository).Returns(_receiptItemRepoMock.Object);
            _unitOfWorkMock.SetupGet(x => x.InventoryRepository).Returns(_inventoryRepoMock.Object);
            _unitOfWorkMock.SetupGet(x => x.InventoryItemRepository).Returns(_inventoryItemRepoMock.Object);
            _unitOfWorkMock.SetupGet(x => x.SaleRepository).Returns(_saleRepoMock.Object);
            _unitOfWorkMock.SetupGet(x => x.SaleItemRepository).Returns(_saleItemRepoMock.Object);

            _saleService = new SaleService(_unitOfWorkMock.Object);
        }

        private void SetupTransaction()
        {
            _unitOfWorkMock.Setup(x => x.BeginTransactionAsync()).Returns(Task.CompletedTask);
            _unitOfWorkMock.Setup(x => x.CommitAsync()).Returns(Task.CompletedTask);
            _unitOfWorkMock.Setup(x => x.RollbackAsync()).Returns(Task.CompletedTask);
        }


        [Fact]
        public async Task AddItemAsync_NewItem_AddsToRepository()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            { 
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _productRepoMock
                .Setup(x => x.GetByBarcodeAsync(barcode))
                .ReturnsAsync(product);
            _inventoryItemRepoMock
                .Setup(x => x.GetByProductIdAsync(product.Id))
                .ReturnsAsync(inventoryItem);
            _saleRepoMock
                .Setup(x => x.GetByIdAsync(sale.Id))
                .ReturnsAsync(sale);
            _saleItemRepoMock
                .Setup(x => x.AddAsync(It.IsAny<SaleItem>(), It.IsAny<CancellationToken>()))
                .Callback<SaleItem, CancellationToken>((item, ct) => captured = item)
                .ReturnsAsync((SaleItem item, CancellationToken ct) => item);

            await _saleService.AddItemAsync(barcode, 3, sale.Id, default);

            Assert.NotNull(captured);
            Assert.Equal(3, captured.Quantity);
            Assert.Equal(100m, captured.UnitPrice);
        }

        [Fact]
        public async Task CompleteSaleAsync_SavesHistoricalUnitPriceAndDonation()
        {
            SetupTransaction();

            var barcode = "4607176800081";
            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 120m
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Quantity = 10
            };

            Sale? capturedSale = null;
            SaleItem? capturedItem = null;

            _productRepoMock
                .Setup(x => x.GetByBarcodeAsync(barcode, It.IsAny<CancellationToken>()))
                .ReturnsAsync(product);
            _inventoryItemRepoMock
                .Setup(x => x.GetByProductIdAsync(product.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(inventoryItem);
            _saleRepoMock
                .Setup(x => x.AddAsync(It.IsAny<Sale>(), It.IsAny<CancellationToken>()))
                .Callback<Sale, CancellationToken>((sale, _) => capturedSale = sale)
                .ReturnsAsync((Sale sale, CancellationToken _) => sale);
            _saleItemRepoMock
                .Setup(x => x.AddAsync(It.IsAny<SaleItem>(), It.IsAny<CancellationToken>()))
                .Callback<SaleItem, CancellationToken>((item, _) => capturedItem = item)
                .ReturnsAsync((SaleItem item, CancellationToken _) => item);

            var saleId = Guid.NewGuid();
            await _saleService.CompleteSaleAsync(
                saleId,
                "Наличный способ",
                new[] { (barcode, 2) },
                donationAmount: 60m,
                ct: default);

            Assert.NotNull(capturedSale);
            Assert.NotNull(capturedItem);
            Assert.Equal(60m, capturedSale.DonationAmount);
            Assert.Equal(120m, capturedItem.UnitPrice);

            // Даже если цена в каталоге изменилась позже, цена проданной позиции остаётся прежней.
            product.Price = 300m;
            capturedItem.Product = product;
            capturedSale.Items = new List<SaleItem> { capturedItem };

            Assert.Equal(120m, capturedItem.EffectiveUnitPrice);
            Assert.Equal(240m, capturedItem.FullPrice);
            Assert.Equal(240m, capturedSale.TotalPrice);
            Assert.Equal(300m, capturedSale.TotalWithDonation);
        }

        [Fact]
        public async Task CompleteSaleAsync_StandaloneDonationWithoutItems_Succeeds()
        {
            SetupTransaction();

            Sale? capturedSale = null;
            _saleRepoMock
                .Setup(x => x.AddAsync(It.IsAny<Sale>(), It.IsAny<CancellationToken>()))
                .Callback<Sale, CancellationToken>((sale, _) => capturedSale = sale)
                .ReturnsAsync((Sale sale, CancellationToken _) => sale);

            var saleId = Guid.NewGuid();
            await _saleService.CompleteSaleAsync(
                saleId,
                "Наличный способ",
                Array.Empty<(string Barcode, int Quantity)>(),
                donationAmount: 250m,
                ct: default);

            Assert.NotNull(capturedSale);
            Assert.Equal(250m, capturedSale.DonationAmount);
            Assert.Equal(0m, capturedSale.TotalPrice);
            Assert.Equal(250m, capturedSale.TotalWithDonation);
        }

        [Fact]
        public async Task HistoryService_And_WorkShiftService_UsePriceAtSaleMomentAndIncludeDonations()
        {
            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча",
                Barcode = "4607176800081",
                Price = 500m // Цена в каталоге уже изменилась (была 150)
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid(),
                PaymentType = "Наличный способ",
                SoldAt = DateTime.UtcNow,
                DonationAmount = 70m,
                Items = new List<SaleItem>
                {
                    new SaleItem
                    {
                        Id = Guid.NewGuid(),
                        ProductId = product.Id,
                        Product = product,
                        Quantity = 2,
                        UnitPrice = 150m // Цена на момент продажи
                    }
                }
            };

            _saleRepoMock
                .Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new[] { sale });

            var historyService = new HistoryService(_unitOfWorkMock.Object);
            var history = await historyService.GetHistoryAsync(HistoryKind.Sales);

            Assert.Single(history);
            var record = history[0];
            Assert.Equal(300m, record.TotalAmount);
            Assert.Equal(70m, record.DonationAmount);
            Assert.Single(record.Lines);
            Assert.Equal(150m, record.Lines[0].UnitPrice);
            Assert.Equal(300m, record.Lines[0].LineAmount);

            var shiftId = Guid.NewGuid();
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                FirstName = "Иван",
                LastName = "Иванов",
                MiddleName = "Иванович",
                IsActive = true
            };
            var shift = new WorkShift
            {
                Id = shiftId,
                EmployeeId = employee.Id,
                Employee = employee,
                OpenedAt = DateTime.UtcNow.AddHours(-2),
                Sales = new List<Sale> { sale },
                Receipts = new List<Receipt>()
            };

            var workShiftRepoMock = new Mock<IWorkShiftRepository>();
            workShiftRepoMock
                .Setup(x => x.GetForReportAsync(shiftId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(shift);
            _unitOfWorkMock
                .SetupGet(x => x.WorkShiftRepository)
                .Returns(workShiftRepoMock.Object);

            var workShiftService = new WorkShiftService(
                _unitOfWorkMock.Object,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<WorkShiftService>.Instance);

            var report = await workShiftService.GetShiftReportAsync(shiftId);
            Assert.Equal(300m, report.TotalRevenue);
            Assert.Equal(300m, report.CashRevenue);
            Assert.Equal(1, report.DonationCount);
            Assert.Equal(70m, report.TotalDonations);
            Assert.Equal(70m, report.CashDonations);
            Assert.Equal(370m, report.TotalCollected);
            Assert.Equal(370m, report.CashCollected);
        }

        [Fact]
        public async Task AddItemAsync_CountLessOne_ThrowsArgumentException()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _productRepoMock
                .Setup(x => x.GetByBarcodeAsync(barcode))
                .ReturnsAsync(product);
            _inventoryItemRepoMock
                .Setup(x => x.GetByProductIdAsync(product.Id))
                .ReturnsAsync(inventoryItem);
            _saleRepoMock
                .Setup(x => x.GetByIdAsync(sale.Id))
                .ReturnsAsync(sale);
            _saleItemRepoMock
                .Setup(x => x.AddAsync(It.IsAny<SaleItem>(), It.IsAny<CancellationToken>()))
                .Callback<SaleItem, CancellationToken>((item, ct) => captured = item)
                .ReturnsAsync((SaleItem item, CancellationToken ct) => item);

            await Assert.ThrowsAnyAsync<ArgumentException> (
                () => _saleService.AddItemAsync(barcode, -5, sale.Id, default)
            );
        }

        [Fact]
        public async Task AddItemAsync_NotFoundProduct_ThrowsArgumentNullException()
        {
            SetupTransaction();

            var barcode = "4607176833381";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _productRepoMock
                .Setup(x => x.GetByBarcodeAsync(barcode))
                .ReturnsAsync(product);
            _inventoryItemRepoMock
                .Setup(x => x.GetByProductIdAsync(product.Id))
                .ReturnsAsync(inventoryItem);
            _saleRepoMock
                .Setup(x => x.GetByIdAsync(sale.Id))
                .ReturnsAsync(sale);
            _saleItemRepoMock
                .Setup(x => x.AddAsync(It.IsAny<SaleItem>(), It.IsAny<CancellationToken>()))
                .Callback<SaleItem, CancellationToken>((item, ct) => captured = item)
                .ReturnsAsync((SaleItem item, CancellationToken ct) => item);

            await Assert.ThrowsAnyAsync<ArgumentException>(
                () => _saleService.AddItemAsync("4607176832181", 5, sale.Id, default)
            );
        }

        [Fact]
        public async Task AddItemAsync_NotFoundSale_ThrowsArgumentException()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _productRepoMock
                .Setup(x => x.GetByBarcodeAsync(barcode))
                .ReturnsAsync(product);
            _inventoryItemRepoMock
                .Setup(x => x.GetByProductIdAsync(product.Id))
                .ReturnsAsync(inventoryItem);
            _saleRepoMock
                .Setup(x => x.GetByIdAsync(sale.Id))
                .ReturnsAsync(sale);
            _saleItemRepoMock
                .Setup(x => x.AddAsync(It.IsAny<SaleItem>(), It.IsAny<CancellationToken>()))
                .Callback<SaleItem, CancellationToken>((item, ct) => captured = item)
                .ReturnsAsync((SaleItem item, CancellationToken ct) => item);

            await Assert.ThrowsAnyAsync<ArgumentException>(
                () => _saleService.AddItemAsync(barcode, 5, Guid.NewGuid(), default)
            );
        }

        // Товара нет на складе, но пытаються добавить в чек
        [Fact]
        public async Task AddItemAsync_ProductNotInStock_ThrowsArgumentException()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            

            _productRepoMock
                .Setup(x => x.GetByBarcodeAsync(barcode))
                .ReturnsAsync(product);
            _saleRepoMock
                .Setup(x => x.GetByIdAsync(sale.Id))
                .ReturnsAsync(sale);
            _saleItemRepoMock
                .Setup(x => x.AddAsync(It.IsAny<SaleItem>(), It.IsAny<CancellationToken>()))
                .Callback<SaleItem, CancellationToken>((item, ct) => captured = item)
                .ReturnsAsync((SaleItem item, CancellationToken ct) => item);

            await Assert.ThrowsAnyAsync<ArgumentNullException>(
                () => _saleService.AddItemAsync(barcode, 5, sale.Id, default)
            );
        }

        [Fact]
        public async Task AddItemAsync_ExistingItemNull_CountMoreInStock_ThrowsInvalidOperationException()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _productRepoMock
                .Setup(x => x.GetByBarcodeAsync(barcode))
                .ReturnsAsync(product);
            _inventoryItemRepoMock
                .Setup(x => x.GetByProductIdAsync(product.Id))
                .ReturnsAsync(inventoryItem);
            _saleRepoMock
                .Setup(x => x.GetByIdAsync(sale.Id))
                .ReturnsAsync(sale);
            _saleItemRepoMock
                .Setup(x => x.AddAsync(It.IsAny<SaleItem>(), It.IsAny<CancellationToken>()))
                .Callback<SaleItem, CancellationToken>((item, ct) => captured = item)
                .ReturnsAsync((SaleItem item, CancellationToken ct) => item);

            await Assert.ThrowsAnyAsync<InvalidOperationException>(
                () => _saleService.AddItemAsync(barcode, 30, sale.Id, default)
            );
        }

        [Fact]
        public async Task AddItemAsync_ExistingItem_CountMoreInStock_ThrowsInvalidOperationException()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            sale.Items.Add(saleItem);

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _productRepoMock
                .Setup(x => x.GetByBarcodeAsync(barcode))
                .ReturnsAsync(product);
            _inventoryItemRepoMock
                .Setup(x => x.GetByProductIdAsync(product.Id))
                .ReturnsAsync(inventoryItem);
            _saleRepoMock
                .Setup(x => x.GetByIdAsync(sale.Id))
                .ReturnsAsync(sale);
            _saleItemRepoMock
                .Setup(x => x.AddAsync(It.IsAny<SaleItem>(), It.IsAny<CancellationToken>()))
                .Callback<SaleItem, CancellationToken>((item, ct) => captured = item)
                .ReturnsAsync((SaleItem item, CancellationToken ct) => item);

            await Assert.ThrowsAnyAsync<InvalidOperationException>(
                () => _saleService.AddItemAsync(barcode, 30, sale.Id, default)
            );

            Assert.Null( captured );
        }

        [Fact]
        public async Task UpdateQuantity_ValidCode_QuantityFive()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            sale.Items.Add(saleItem);

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _saleItemRepoMock
                .Setup(x => x.GetByIdAsync(saleItem.Id))
                .ReturnsAsync(saleItem);
            _inventoryItemRepoMock
                .Setup(x => x.GetByProductIdAsync(product.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(inventoryItem);
            _inventoryItemRepoMock
                .Setup(x => x.GetByProductIdAsync(product.Id))
                .ReturnsAsync(inventoryItem);

            await _saleService.UpdateQuantityAsync(saleItem.Id, 5, default);

            Assert.Equal(5, saleItem.Quantity);
        }

        [Fact]
        public async Task UpdateQuantity_CountLessOne_ThrowsArgumentException()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            sale.Items.Add(saleItem);

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _saleItemRepoMock
                .Setup(x => x.GetByIdAsync(saleItem.Id))
                .ReturnsAsync(saleItem);

            await Assert.ThrowsAnyAsync<ArgumentException>(
                () => _saleService.UpdateQuantityAsync(saleItem.Id, -25, default)
            );
        }

        [Fact]
        public async Task UpdateQuantity_NotFoundSaleItem_ThrowsArgumentException()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            sale.Items.Add(saleItem);

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _saleItemRepoMock
                .Setup(x => x.GetByIdAsync(saleItem.Id))
                .ReturnsAsync(saleItem);

            await Assert.ThrowsAnyAsync<ArgumentNullException>(
                () => _saleService.UpdateQuantityAsync(Guid.NewGuid(), 3, default)
            );
        }

        [Fact]
        public async Task UpdateQuantity_NotFoundInventoryItem_ThrowsArgumentException()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = Guid.NewGuid(),
                Quantity = 3,
            };

            sale.Items.Add(saleItem);

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _saleItemRepoMock
                .Setup(x => x.GetByIdAsync(saleItem.Id))
                .ReturnsAsync(saleItem);

            await Assert.ThrowsAnyAsync<ArgumentNullException>(
                () => _saleService.UpdateQuantityAsync(saleItem.Id, 3, default)
            );
        }

        [Fact]
        public async Task UpdateQuantity_CountMoreInStock_ThrowsInvalidOperationException()
        {
            SetupTransaction();

            var barcode = "4607176800081";

            var product = new Product
            {
                Id = Guid.NewGuid(),
                Name = "Свеча большая",
                Description = "Свеча из воска",
                Barcode = barcode,
                Price = 100
            };

            var sale = new Sale
            {
                Id = Guid.NewGuid()
            };

            var saleItem = new SaleItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Sale = sale,
                SaleId = sale.Id,
                Quantity = 3,
            };

            sale.Items.Add(saleItem);

            SaleItem? captured = null;

            var inventory = new Inventory
            {
                Id = Guid.NewGuid()
            };

            var inventoryItem = new InventoryItem
            {
                Id = Guid.NewGuid(),
                Product = product,
                ProductId = product.Id,
                Inventory = inventory,
                InventoryId = inventory.Id,
                Quantity = 10
            };

            inventory.Items.Add(inventoryItem);

            _saleItemRepoMock
                .Setup(x => x.GetByIdAsync(saleItem.Id))
                .ReturnsAsync(saleItem);

            await Assert.ThrowsAnyAsync<ArgumentException>(
                () => _saleService.UpdateQuantityAsync(saleItem.Id, 25, default)
            );
        }

        //[Fact]
        //public async Task ConfirmAsync_WriteOff_NoThrows()
        //{
        //    SetupTransaction();

        //    var barcode = "4607176800081";

        //    var product = new Product
        //    {
        //        Id = Guid.NewGuid(),
        //        Name = "Свеча большая",
        //        Description = "Свеча из воска",
        //        Barcode = barcode,
        //        Price = 100
        //    };

        //    var sale = new Sale
        //    {
        //        Id = Guid.NewGuid()
        //    };

        //    var saleItem = new SaleItem
        //    {
        //        Id = Guid.NewGuid(),
        //        Product = product,
        //        ProductId = product.Id,
        //        Sale = sale,
        //        SaleId = sale.Id,
        //        Quantity = 3,
        //    };

        //    sale.Items.Add(saleItem);

        //    var inventory = new Inventory
        //    {
        //        Id = Guid.NewGuid(),
        //    };

        //    var inventoryItem = new InventoryItem
        //    {
        //        Id = Guid.NewGuid(),
        //        InventoryId = inventory.Id,
        //        Inventory = inventory,
        //        ProductId = product.Id,
        //        Product = product,
        //        Quantity = 5
        //    };

        //    inventory.Items.Add(inventoryItem);

        //    _inventoryItemRepoMock
        //        .Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
        //        .ReturnsAsync(inventory.Items);
        //    _saleRepoMock
        //        .Setup(x => x.GetByIdAsync(sale.Id))
        //        .ReturnsAsync(sale);
        //    _inventoryRepoMock
        //        .Setup(x => x.GetByIdAsync(inventory.Id, It.IsAny<CancellationToken>()))
        //        .ReturnsAsync(inventory);

        //    await _saleService.ConfirmAsync(sale.Id, inventory.Id, default);

        //    Assert.Equal(2, inventoryItem.Quantity);
        //}

        //[Fact]
        //public async Task ConfirmAsync_WriteOff_NoThrows2()
        //{
        //    SetupTransaction();

        //    var barcode = "4607176800081";

        //    var product = new Product
        //    {
        //        Id = Guid.NewGuid(),
        //        Name = "Свеча большая",
        //        Description = "Свеча из воска",
        //        Barcode = barcode,
        //        Price = 100
        //    };

        //    var product2 = new Product
        //    {
        //        Id = Guid.NewGuid(),
        //        Name = "Свеча маленькая",
        //        Description = "Свеча из воска",
        //        Barcode = "4607176833381",
        //        Price = 50
        //    };

        //    var sale = new Sale
        //    {
        //        Id = Guid.NewGuid()
        //    };

        //    var saleItem = new SaleItem
        //    {
        //        Id = Guid.NewGuid(),
        //        Product = product,
        //        ProductId = product.Id,
        //        Sale = sale,
        //        SaleId = sale.Id,
        //        Quantity = 3,
        //    };

        //    var saleItem2 = new SaleItem
        //    {
        //        Id = Guid.NewGuid(),
        //        Product = product2,
        //        ProductId = product2.Id,
        //        Sale = sale,
        //        SaleId = sale.Id,
        //        Quantity = 1,
        //    };

        //    sale.Items.Add(saleItem);
        //    sale.Items.Add(saleItem2);

        //    var inventory = new Inventory
        //    {
        //        Id = Guid.NewGuid(),
        //    };

        //    var inventoryItem = new InventoryItem
        //    {
        //        Id = Guid.NewGuid(),
        //        InventoryId = inventory.Id,
        //        Inventory = inventory,
        //        ProductId = product.Id,
        //        Product = product,
        //        Quantity = 5
        //    };

        //    inventory.Items.Add(inventoryItem);

        //    _inventoryItemRepoMock
        //        .Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
        //        .ReturnsAsync(inventory.Items);
        //    _saleRepoMock
        //        .Setup(x => x.GetByIdAsync(sale.Id))
        //        .ReturnsAsync(sale);
        //    _inventoryRepoMock
        //        .Setup(x => x.GetByIdAsync(inventory.Id, It.IsAny<CancellationToken>()))
        //        .ReturnsAsync(inventory);

        //    await Assert.ThrowsAnyAsync<Exception>(
        //        () => _saleService.ConfirmAsync(sale.Id, inventory.Id, default)
        //    );

        //    _unitOfWorkMock.Verify(
        //        x => x.RollbackAsync(It.IsAny<CancellationToken>()),
        //        Times.Once);

        //    _unitOfWorkMock.Verify(
        //        x => x.CommitAsync(It.IsAny<CancellationToken>()),
        //        Times.Never);
        //}
    }
}
