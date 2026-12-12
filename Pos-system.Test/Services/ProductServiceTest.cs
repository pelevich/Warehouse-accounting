using Domain.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Services.DTOs;
using Services.Exceptions;
using Services.Interfaces.repository;
using Services.Interfaces.service;
using Services.service;

namespace Pos_system.Test.Services
{
    public class ProductServiceTest
    {
        private readonly Mock<IUnitOfWork> _unitOfWorkMock;
        private readonly Mock<IProductRepository> _productRepoMock;
        private readonly ProductService _productService;

        public ProductServiceTest()
        {
            _productRepoMock = new Mock<IProductRepository>();
            _unitOfWorkMock = new Mock<IUnitOfWork>();
            _unitOfWorkMock
                .SetupGet(x => x.ProductRepository)
                .Returns(_productRepoMock.Object);

            _productService = new ProductService(
                _unitOfWorkMock.Object,
                NullLogger<IProductService>.Instance);
        }

        private static ProductDto CreateDto(string name) => new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Barcode = "4607176800081",
            Price = 100m,
            Description = "Описание"
        };

        [Fact]
        public async Task AddProductAsync_DuplicateNameIgnoringCase_Throws()
        {
            // В каталоге уже есть «Свеча», добавляем «сВеЧа».
            _productRepoMock
                .Setup(x => x.ExistsByNameAsync(
                    "сВеЧа", null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            await Assert.ThrowsAsync<DuplicateProductNameException>(
                () => _productService.AddProductAsync(
                    CreateDto("сВеЧа"), Guid.NewGuid()));

            _unitOfWorkMock.Verify(
                x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()),
                Times.Never);

            _productRepoMock.Verify(
                x => x.AddAsync(It.IsAny<Product>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task AddProductAsync_UniqueName_AddsTrimmedProduct()
        {
            _productRepoMock
                .Setup(x => x.ExistsByNameAsync(
                    "Свеча", null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            _unitOfWorkMock
                .Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _unitOfWorkMock
                .Setup(x => x.CommitAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Product? added = null;
            _productRepoMock
                .Setup(x => x.AddAsync(It.IsAny<Product>(), It.IsAny<CancellationToken>()))
                .Callback<Product, CancellationToken>((product, _) => added = product)
                .ReturnsAsync((Product product, CancellationToken _) => product);

            await _productService.AddProductAsync(
                CreateDto("  Свеча  "), Guid.NewGuid());

            Assert.NotNull(added);
            Assert.Equal("Свеча", added.Name);
        }

        [Fact]
        public async Task UpdateProductAsync_RenameToTakenName_Throws()
        {
            var id = Guid.NewGuid();
            var existing = new Product
            {
                Id = id,
                Name = "Свеча",
                Barcode = "4607176800081",
                Price = 100m,
                Description = "Описание"
            };

            _productRepoMock
                .Setup(x => x.GetByIdAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(existing);
            _productRepoMock
                .Setup(x => x.ExistsByNameAsync(
                    "Подсвечник", id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var dto = CreateDto("Подсвечник");
            dto.Id = id;

            await Assert.ThrowsAsync<DuplicateProductNameException>(
                () => _productService.UpdateProductAsync(dto));

            _productRepoMock.Verify(
                x => x.Update(It.IsAny<Product>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task UpdateProductAsync_SameNameDifferentCase_DoesNotCheckUniqueness()
        {
            var id = Guid.NewGuid();
            var existing = new Product
            {
                Id = id,
                Name = "Свеча",
                Barcode = "4607176800081",
                Price = 100m,
                Description = "Описание"
            };

            _productRepoMock
                .Setup(x => x.GetByIdAsync(id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(existing);
            _productRepoMock
                .Setup(x => x.Update(It.IsAny<Product>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _unitOfWorkMock
                .Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _unitOfWorkMock
                .Setup(x => x.CommitAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var dto = CreateDto("сВеЧа");
            dto.Id = id;

            await _productService.UpdateProductAsync(dto);

            Assert.Equal("сВеЧа", existing.Name);

            _productRepoMock.Verify(
                x => x.ExistsByNameAsync(
                    It.IsAny<string>(),
                    It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task IsNameTakenAsync_TrimsName_AndDelegatesToRepository()
        {
            _productRepoMock
                .Setup(x => x.ExistsByNameAsync(
                    "Свеча", null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var taken = await _productService.IsNameTakenAsync("  Свеча  ");

            Assert.True(taken);
        }

        [Fact]
        public async Task AddProductAsync_EmptyDescription_SavesEmptyString()
        {
            _productRepoMock
                .Setup(x => x.ExistsByNameAsync(
                    "Свеча", null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            _unitOfWorkMock
                .Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _unitOfWorkMock
                .Setup(x => x.CommitAsync(It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            Product? added = null;
            _productRepoMock
                .Setup(x => x.AddAsync(It.IsAny<Product>(), It.IsAny<CancellationToken>()))
                .Callback<Product, CancellationToken>((product, _) => added = product)
                .ReturnsAsync((Product product, CancellationToken _) => product);

            var dto = CreateDto("Свеча");
            dto.Description = null;

            await _productService.AddProductAsync(dto, Guid.NewGuid());

            Assert.NotNull(added);
            Assert.Equal(string.Empty, added.Description);
        }
    }
}
