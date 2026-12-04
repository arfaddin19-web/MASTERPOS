using MasterPOS.Domain.Common;

namespace MasterPOS.Application.Masters;

public interface IProductService
{
    Task<IReadOnlyList<ProductDto>> ListAsync(string? search = null, Guid? categoryId = null, ProductType? productType = null, CancellationToken ct = default);
    Task<ProductDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<ProductDto> CreateAsync(UpsertProductRequest request, CancellationToken ct = default);

    /// <summary>Full field edit — rejected once the product has any transaction history
    /// (an Order/Purchase line, a stock movement, ...). Use <see cref="SetActiveAsync"/> to
    /// retire a transacted product instead; that's always allowed.</summary>
    Task<ProductDto> UpdateAsync(Guid id, UpsertProductRequest request, CancellationToken ct = default);

    /// <summary>Toggles IsActive only — the one edit still allowed on a product with
    /// transaction history, since it changes nothing a past transaction depended on.</summary>
    Task<ProductDto> SetActiveAsync(Guid id, bool isActive, CancellationToken ct = default);

    /// <summary>Replaces the POS card order in one call: <paramref name="productIds"/> is
    /// read as the new top-to-bottom sequence and each item is numbered 1..N. Presentation
    /// only — no past document reads it, so it is allowed on products with transaction
    /// history too. Items not in the list keep their serial.</summary>
    Task SetOrderAsync(IReadOnlyList<Guid> productIds, CancellationToken ct = default);

    /// <summary>Soft-deletes the product (sets IsDeleted) — rejected if the product has any
    /// transaction history (deactivate it instead) or is still used as a recipe ingredient.</summary>
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    /// <summary>The Recipe's ingredient list — throws <see cref="Common.AppException"/> if the product isn't a Recipe.</summary>
    Task<IReadOnlyList<ProductBomLineDto>> GetBomAsync(Guid productId, CancellationToken ct = default);

    /// <summary>Replaces the Recipe's whole ingredient list in one call — the Masters screen's "Save Changes" saves the BOM card as a unit, not line by line.</summary>
    Task<IReadOnlyList<ProductBomLineDto>> SetBomAsync(Guid productId, SetProductBomRequest request, CancellationToken ct = default);

    /// <summary>Stores the product's picture on disk (under the app's base directory so the
    /// built-in SPA's wwwroot is never overwritten by a deploy) and points
    /// <see cref="Product.ImagePath"/> at it. Replaces any previous picture. Rejects
    /// non-image content types and anything over 2 MB.</summary>
    Task<ProductDto> SetImageAsync(Guid id, string fileName, string contentType, Stream content, CancellationToken ct = default);

    /// <summary>Absolute path of the stored picture, for serving. Throws when the product has no picture.</summary>
    Task<string> GetImagePathAsync(Guid id, CancellationToken ct = default);

    /// <summary>Deletes the stored picture and clears <see cref="Product.ImagePath"/> (no-op when
    /// there is no picture).</summary>
    Task<ProductDto> DeleteImageAsync(Guid id, CancellationToken ct = default);
}
