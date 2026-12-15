using EcommerceProduct.API.Repository.Interface;
using EcommerceProduct.API.Services.Interface;
using EcommerceProduct.API.Entities;
using EcommerceProduct.API.Models;
using EcommerceProduct.API.Services;
using Microsoft.EntityFrameworkCore.Storage;

namespace EcommerceProduct.API.Services.Implementation
{
    public class ProductService : IProductService
    {
        private readonly IProductRepository _productRepository;
        private readonly IStockMovementRepository _stockMovements;

        public ProductService(IProductRepository productRepository, IStockMovementRepository stockMovements)
        {
            _productRepository = productRepository ?? throw new ArgumentNullException(nameof(productRepository));
            _stockMovements = stockMovements;
        }

        // Product operations
        public async Task<IEnumerable<Product>> GetProductsAsync()
        {
            return await _productRepository.GetProductsAsync();
        }

        public async Task<(IEnumerable<Product>, PaginationMetadata)> GetProductsAsync(
            string? name, string? searchQuery, int? categoryId,
            decimal? minPrice, decimal? maxPrice, bool? inStock,
            int pageNumber, int pageSize)
        {
            return await _productRepository.GetProductsAsync(
                name, searchQuery, categoryId, minPrice, maxPrice, inStock, pageNumber, pageSize);
        }

        public async Task<Product?> GetProductAsync(int productId, bool includeReviews = false)
        {
            return await _productRepository.GetProductAsync(productId, includeReviews);
        }

        public async Task<bool> ProductExistsAsync(int productId)
        {
            return await _productRepository.ProductExistsAsync(productId);
        }

        public async Task<Product> CreateProductAsync(Product product, int? actorUserId = null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(product.StockQuantity);
            await _productRepository.AddProductAsync(product);
            if (product.StockQuantity > 0)
            {
                _stockMovements.Add(new StockMovement(product.Id, 0, product.StockQuantity,
                    StockMovementReason.InitialStock, actorUserId) { Product = product });
            }
            await _productRepository.SaveChangesAsync();

            // Return the created product with its ID
            var createdProduct = await _productRepository.GetProductAsync(product.Id);
            return createdProduct!;
        }

        public async Task<bool> UpdateProductAsync(int productId, Product updatedProduct, int? actorUserId = null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(updatedProduct.StockQuantity);
            await using var transaction = await _productRepository.BeginTransactionAsync();
            var existingProduct = await _productRepository.GetProductAsync(productId);
            if (existingProduct == null)
            {
                return false;
            }

            // Only update properties that are provided (not null/empty/default)
            var hasChanges = false;

            // Update Name (only if not null or empty)
            if (!string.IsNullOrWhiteSpace(updatedProduct.Name) && existingProduct.Name != updatedProduct.Name)
            {
                existingProduct.Name = updatedProduct.Name.Trim();
                hasChanges = true;
            }

            // Update Description (only if not null, allow empty string to clear description)
            if (updatedProduct.Description != null && existingProduct.Description != updatedProduct.Description)
            {
                existingProduct.Description = string.IsNullOrWhiteSpace(updatedProduct.Description) ? null : updatedProduct.Description.Trim();
                hasChanges = true;
            }

            // Update Price (only if greater than 0 and different)
            if (updatedProduct.Price > 0 && existingProduct.Price != updatedProduct.Price)
            {
                existingProduct.Price = updatedProduct.Price;
                hasChanges = true;
            }

            // Update StockQuantity (allow 0 as valid stock, only if different)
            hasChanges |= SetStock(existingProduct, updatedProduct.StockQuantity, actorUserId);

            // Update CategoryId (only if greater than 0 and different)
            if (updatedProduct.CategoryId > 0 && existingProduct.CategoryId != updatedProduct.CategoryId)
            {
                existingProduct.CategoryId = updatedProduct.CategoryId;
                hasChanges = true;
            }

            // Update ImageUrl (only if not null, allow empty string to clear image)
            if (updatedProduct.ImageUrl != null && existingProduct.ImageUrl != updatedProduct.ImageUrl)
            {
                existingProduct.ImageUrl = string.IsNullOrWhiteSpace(updatedProduct.ImageUrl) ? null : updatedProduct.ImageUrl.Trim();
                hasChanges = true;
            }

            // Update SKU (only if not null or empty)
            if (!string.IsNullOrWhiteSpace(updatedProduct.SKU) && existingProduct.SKU != updatedProduct.SKU)
            {
                existingProduct.SKU = updatedProduct.SKU.Trim();
                hasChanges = true;
            }

            // Update IsActive (always update since it's a boolean)
            if (existingProduct.IsActive != updatedProduct.IsActive)
            {
                existingProduct.IsActive = updatedProduct.IsActive;
                hasChanges = true;
            }

            // Only save if there are actual changes
            if (!hasChanges)
            {
                return true; // No changes needed, but operation is successful
            }

            return await SaveProductChangesAsync(existingProduct, transaction);
        }

        /// <summary>
        /// More efficient update method using DTO that only updates provided fields
        /// </summary>
        public async Task<bool> UpdateProductAsync(int productId, ProductForUpdateDto productDto, int? actorUserId = null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(productDto.StockQuantity);
            await using var transaction = await _productRepository.BeginTransactionAsync();
            var existingProduct = await _productRepository.GetProductAsync(productId);
            if (existingProduct == null)
            {
                return false;
            }

            var hasChanges = false;

            // Update Name - always provided in DTO and required
            if (!string.IsNullOrWhiteSpace(productDto.Name) && existingProduct.Name != productDto.Name.Trim())
            {
                existingProduct.Name = productDto.Name.Trim();
                hasChanges = true;
            }

            // Update Description - can be null to clear, empty string is also valid
            if (productDto.Description != null && existingProduct.Description != productDto.Description)
            {
                existingProduct.Description = string.IsNullOrWhiteSpace(productDto.Description) ? null : productDto.Description.Trim();
                hasChanges = true;
            }

            // Update Price - always check since it's required in DTO
            if (existingProduct.Price != productDto.Price)
            {
                existingProduct.Price = productDto.Price;
                hasChanges = true;
            }

            // Update StockQuantity - always check since it's required in DTO
            hasChanges |= SetStock(existingProduct, productDto.StockQuantity, actorUserId);

            // Update CategoryId - always check since it's required in DTO
            if (existingProduct.CategoryId != productDto.CategoryId)
            {
                existingProduct.CategoryId = productDto.CategoryId;
                hasChanges = true;
            }

            // Update SKU - optional field
            if (!string.IsNullOrEmpty(productDto.SKU) && existingProduct.SKU != productDto.SKU.Trim())
            {
                existingProduct.SKU = productDto.SKU.Trim();
                hasChanges = true;
            }

            // Update ImageUrl - optional field, can be null to clear
            if (productDto.ImageUrl != null && existingProduct.ImageUrl != productDto.ImageUrl)
            {
                existingProduct.ImageUrl = string.IsNullOrWhiteSpace(productDto.ImageUrl) ? null : productDto.ImageUrl.Trim();
                hasChanges = true;
            }

            // Update IsActive - always check since it's in DTO
            if (existingProduct.IsActive != productDto.IsActive)
            {
                existingProduct.IsActive = productDto.IsActive;
                hasChanges = true;
            }

            // Only save if there are actual changes
            if (!hasChanges)
            {
                return true; // No changes needed, but operation is successful
            }

            return await SaveProductChangesAsync(existingProduct, transaction);
        }

        /// <summary>
        /// Ultra-efficient partial update - only updates fields that are explicitly provided (not null)
        /// Perfect for PATCH operations where only specific fields need updating
        /// </summary>
        public async Task<bool> PartialUpdateProductAsync(int productId, ProductPartialUpdateDto productDto, int? actorUserId = null)
        {
            if (productDto.StockQuantity is int stockQuantity)
                ArgumentOutOfRangeException.ThrowIfNegative(stockQuantity);
            await using var transaction = await _productRepository.BeginTransactionAsync();
            var existingProduct = await _productRepository.GetProductAsync(productId);
            if (existingProduct == null)
            {
                return false;
            }

            var hasChanges = false;

            // Only update fields that are explicitly provided (not null)
            
            if (productDto.Name != null && !string.IsNullOrWhiteSpace(productDto.Name) && existingProduct.Name != productDto.Name.Trim())
            {
                existingProduct.Name = productDto.Name.Trim();
                hasChanges = true;
            }

            if (productDto.Description != null && existingProduct.Description != productDto.Description)
            {
                existingProduct.Description = string.IsNullOrWhiteSpace(productDto.Description) ? null : productDto.Description.Trim();
                hasChanges = true;
            }

            if (productDto.Price.HasValue && existingProduct.Price != productDto.Price.Value)
            {
                existingProduct.Price = productDto.Price.Value;
                hasChanges = true;
            }

            if (productDto.StockQuantity is int newStock)
                hasChanges |= SetStock(existingProduct, newStock, actorUserId);

            if (productDto.CategoryId.HasValue && existingProduct.CategoryId != productDto.CategoryId.Value)
            {
                existingProduct.CategoryId = productDto.CategoryId.Value;
                hasChanges = true;
            }

            if (productDto.SKU != null && existingProduct.SKU != productDto.SKU)
            {
                existingProduct.SKU = string.IsNullOrWhiteSpace(productDto.SKU) ? null : productDto.SKU.Trim();
                hasChanges = true;
            }

            if (productDto.ImageUrl != null && existingProduct.ImageUrl != productDto.ImageUrl)
            {
                existingProduct.ImageUrl = string.IsNullOrWhiteSpace(productDto.ImageUrl) ? null : productDto.ImageUrl.Trim();
                hasChanges = true;
            }

            if (productDto.IsActive.HasValue && existingProduct.IsActive != productDto.IsActive.Value)
            {
                existingProduct.IsActive = productDto.IsActive.Value;
                hasChanges = true;
            }

            // Only save if there are actual changes
            if (!hasChanges)
            {
                return true; // No changes needed, but operation is successful
            }

            return await SaveProductChangesAsync(existingProduct, transaction);
        }

        public Task<AdminPage<Product>> GetAdminProductsAsync(AdminProductQuery query) =>
            _productRepository.GetAdminProductsAsync(query);

        public async Task<bool> DeleteProductAsync(int productId)
        {
            await using var transaction = await _productRepository.BeginTransactionAsync();
            var product = await _productRepository.GetProductAsync(productId);
            if (product == null)
            {
                return false;
            }

            if (await _productRepository.ProductHasOrdersAsync(productId))
                throw new ResourceConflictException("Desativa o produto para preservar o histórico de encomendas.");

            if (await _stockMovements.HasMovementsAsync(productId))
                throw new ResourceConflictException("Desativa o produto para preservar o histórico de stock.");

            _productRepository.DeleteProduct(product);
            await _productRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        public async Task<bool> UpdateProductStockAsync(int productId, int stockQuantity, int? actorUserId = null,
            int? expectedStockQuantity = null, string? note = null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(stockQuantity);
            await using var transaction = await _productRepository.BeginTransactionAsync();
            var product = await _productRepository.GetProductAsync(productId);
            if (product == null)
            {
                return false;
            }

            if (expectedStockQuantity is int expected && product.StockQuantity != expected)
                throw new ResourceConflictException("O stock mudou entretanto. Atualiza o histórico antes de repetir o ajuste.");

            if (!SetStock(product, stockQuantity, actorUserId, note))
                return true;

            return await SaveProductChangesAsync(product, transaction);
        }

        public async Task<StockHistoryDto?> GetStockHistoryAsync(int productId, StockHistoryQuery query)
        {
            await using var transaction = await _productRepository.BeginTransactionAsync();
            var summary = await _stockMovements.GetSummaryAsync(productId);
            if (summary == null)
                return null;

            var page = await _stockMovements.GetPageAsync(productId, query);
            await transaction.CommitAsync();
            return new StockHistoryDto(summary, page.Map(movement => new StockMovementDto(
                movement.Id, movement.Reason, movement.StockAfter - movement.StockBefore, movement.StockBefore,
                movement.StockAfter, DateTime.SpecifyKind(movement.OccurredAtUtc, DateTimeKind.Utc),
                movement.ActorUserId, movement.ActorUser?.Username, movement.OrderId, movement.OrderNumber, movement.Note)));
        }

        private bool SetStock(Product product, int stockQuantity, int? actorUserId, string? note = null)
        {
            if (product.StockQuantity == stockQuantity)
                return false;

            _stockMovements.Add(new StockMovement(product.Id, product.StockQuantity, stockQuantity,
                StockMovementReason.Adjustment, actorUserId, note: string.IsNullOrWhiteSpace(note) ? null : note.Trim()));
            product.StockQuantity = stockQuantity;
            return true;
        }

        private async Task<bool> SaveProductChangesAsync(Product product, IDbContextTransaction transaction)
        {
            _productRepository.UpdateProduct(product);
            var saved = await _productRepository.SaveChangesAsync();
            if (saved)
                await transaction.CommitAsync();
            return saved;
        }

        // Category validation
        public async Task<bool> ProductCategoryExistsAsync(int categoryId)
        {
            return await _productRepository.ProductCategoryExistsAsync(categoryId);
        }
    }
}
