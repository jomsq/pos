using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;

namespace UI.Services.Api;

public sealed record ProductQuery(string? Search = null, Guid? CategoryId = null, bool LowStockOnly = false, int Page = 1, int PageSize = 25);

public interface ICatalogClient
{
    Task<ApiResult<IReadOnlyList<CategoryDto>>> GetCategoriesAsync(CancellationToken ct = default);

    Task<ApiResult<CategoryDto>> CreateCategoryAsync(SaveCategoryRequest request, CancellationToken ct = default);

    Task<ApiResult<PagedResult<ProductListItemDto>>> GetProductsAsync(ProductQuery query, CancellationToken ct = default);

    Task<ApiResult<ProductDto>> GetProductAsync(Guid id, CancellationToken ct = default);

    Task<ApiResult<ProductDto>> CreateProductAsync(SaveProductRequest request, CancellationToken ct = default);

    Task<ApiResult<ProductDto>> UpdateProductAsync(Guid id, SaveProductRequest request, CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<CounterProductDto>>> LookupAsync(string query, CancellationToken ct = default);

    Task<ApiResult<BarcodeLookupDto>> ByBarcodeAsync(string code, CancellationToken ct = default);

    Task<ApiResult<GeneratedBarcodeDto>> GenerateBarcodeAsync(CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<CustomerDto>>> GetCustomersAsync(CustomerType? type, CancellationToken ct = default);

    /// <summary>Products for the label screen (at most 200 ids).</summary>
    Task<ApiResult<IReadOnlyList<LabelProductDto>>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);

    Task<ApiResult<BulkResultDto>> BulkCategoryAsync(BulkCategoryRequest request, CancellationToken ct = default);

    /// <summary>"Did you mean": up to 3 active products whose name is close to <paramref name="query"/> (3+ characters).</summary>
    Task<ApiResult<IReadOnlyList<CounterProductDto>>> SuggestAsync(string query, CancellationToken ct = default);

    Task<ApiResult<FileDownload>> DownloadImportTemplateAsync(CancellationToken ct = default);

    Task<ApiResult<FileDownload>> ExportProductsAsync(CancellationToken ct = default);

    /// <summary>Checks a products CSV without saving anything.</summary>
    Task<ApiResult<ImportPreviewDto>> PreviewImportAsync(FileUpload file, CancellationToken ct = default);

    /// <summary>All-or-nothing: any row error returns 400 with errors keyed "line N".</summary>
    Task<ApiResult<ImportResultDto>> ImportAsync(FileUpload file, CancellationToken ct = default);
}

public sealed class CatalogClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), ICatalogClient
{
    public Task<ApiResult<IReadOnlyList<CategoryDto>>> GetCategoriesAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<CategoryDto>>("api/categories", ct);

    public Task<ApiResult<CategoryDto>> CreateCategoryAsync(SaveCategoryRequest request, CancellationToken ct = default) =>
        PostAsync<CategoryDto>("api/categories", request, ct);

    public Task<ApiResult<PagedResult<ProductListItemDto>>> GetProductsAsync(ProductQuery query, CancellationToken ct = default)
    {
        var parts = new List<string> { $"page={query.Page}", $"pageSize={query.PageSize}" };
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            parts.Add("search=" + Uri.EscapeDataString(query.Search.Trim()));
        }

        if (query.CategoryId is { } category)
        {
            parts.Add($"categoryId={category}");
        }

        if (query.LowStockOnly)
        {
            parts.Add("lowStockOnly=true");
        }

        return GetAsync<PagedResult<ProductListItemDto>>("api/products?" + string.Join('&', parts), ct);
    }

    public Task<ApiResult<ProductDto>> GetProductAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<ProductDto>($"api/products/{id}", ct);

    public Task<ApiResult<ProductDto>> CreateProductAsync(SaveProductRequest request, CancellationToken ct = default) =>
        PostAsync<ProductDto>("api/products", request, ct);

    public Task<ApiResult<ProductDto>> UpdateProductAsync(Guid id, SaveProductRequest request, CancellationToken ct = default) =>
        PutAsync<ProductDto>($"api/products/{id}", request, ct);

    public Task<ApiResult<IReadOnlyList<CounterProductDto>>> LookupAsync(string query, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<CounterProductDto>>("api/products/lookup?q=" + Uri.EscapeDataString(query), ct);

    public Task<ApiResult<BarcodeLookupDto>> ByBarcodeAsync(string code, CancellationToken ct = default) =>
        GetAsync<BarcodeLookupDto>("api/products/by-barcode/" + Uri.EscapeDataString(code), ct);

    public Task<ApiResult<GeneratedBarcodeDto>> GenerateBarcodeAsync(CancellationToken ct = default) =>
        GetAsync<GeneratedBarcodeDto>("api/products/barcodes/generate", ct);

    public Task<ApiResult<IReadOnlyList<CustomerDto>>> GetCustomersAsync(CustomerType? type, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<CustomerDto>>("api/customers" + (type is null ? "" : "?type=" + type), ct);

    public Task<ApiResult<IReadOnlyList<LabelProductDto>>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<LabelProductDto>>("api/products/by-ids?ids=" + string.Join(',', ids), ct);

    public Task<ApiResult<BulkResultDto>> BulkCategoryAsync(BulkCategoryRequest request, CancellationToken ct = default) =>
        PostAsync<BulkResultDto>("api/products/bulk/category", request, ct);

    public Task<ApiResult<IReadOnlyList<CounterProductDto>>> SuggestAsync(string query, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<CounterProductDto>>("api/products/suggest?q=" + Uri.EscapeDataString(query.Trim()), ct);

    public Task<ApiResult<FileDownload>> DownloadImportTemplateAsync(CancellationToken ct = default) =>
        GetFileAsync("api/products/import/template", "products-template.csv", ct);

    public Task<ApiResult<FileDownload>> ExportProductsAsync(CancellationToken ct = default) =>
        GetFileAsync("api/products/export", "products.csv", ct);

    public Task<ApiResult<ImportPreviewDto>> PreviewImportAsync(FileUpload file, CancellationToken ct = default) =>
        PostFileAsync<ImportPreviewDto>("api/products/import/preview", "file", file, ct);

    public Task<ApiResult<ImportResultDto>> ImportAsync(FileUpload file, CancellationToken ct = default) =>
        PostFileAsync<ImportResultDto>("api/products/import", "file", file, ct);
}
