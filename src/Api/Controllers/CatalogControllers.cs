using Application.Catalog;
using Application.Common;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/categories")]
public sealed class CategoriesController(ICategoryService categories) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<CategoryDto>> List(CancellationToken ct) => categories.ListAsync(ct);

    [HttpPost]
    public async Task<ActionResult<CategoryDto>> Create(SaveCategoryRequest request, CancellationToken ct)
    {
        var category = await categories.CreateAsync(request, ct);
        return Created($"/api/categories/{category.Id}", category);
    }
}

[ApiController]
[Route("api/products")]
public sealed class ProductsController(IProductService products, IProductImportService imports) : ControllerBase
{
    /// <summary>Upload limit for the CSV import: the 2 MB file plus room for the multipart envelope.</summary>
    private const long MaxUploadBytes = ProductCsv.MaxBytes + 64 * 1024;

    [HttpGet]
    public Task<PagedResult<ProductListItemDto>> List(
        [FromQuery] string? search,
        [FromQuery] Guid? categoryId,
        [FromQuery] bool lowStockOnly = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        products.ListAsync(search, categoryId, lowStockOnly, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public Task<ProductDto> Get(Guid id, CancellationToken ct) => products.GetAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<ProductDto>> Create(SaveProductRequest request, CancellationToken ct)
    {
        var product = await products.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = product.Id }, product);
    }

    [HttpPut("{id:guid}")]
    public Task<ProductDto> Update(Guid id, SaveProductRequest request, CancellationToken ct) => products.UpdateAsync(id, request, ct);

    [HttpGet("lookup")]
    public Task<IReadOnlyList<CounterProductDto>> Lookup([FromQuery] string? q, CancellationToken ct) => products.LookupAsync(q, ct);

    /// <summary>"Did you mean": up to 3 active products with a name like q (at least 3 characters).</summary>
    [HttpGet("suggest")]
    public Task<IReadOnlyList<CounterProductDto>> Suggest([FromQuery] string? q, CancellationToken ct) => products.SuggestAsync(q, ct);

    [HttpGet("import/template")]
    public IActionResult ImportTemplate() => this.Csv(imports.Template());

    [HttpGet("export")]
    public async Task<IActionResult> Export(CancellationToken ct) => this.Csv(await imports.ExportAsync(ct));

    [HttpPost("import/preview")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
    public async Task<ImportPreviewDto> ImportPreview(IFormFile? file, CancellationToken ct)
    {
        await using var stream = Upload(file);
        return await imports.PreviewAsync(stream, ct);
    }

    [HttpPost("import")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
    public async Task<ImportResultDto> Import(IFormFile? file, CancellationToken ct)
    {
        await using var stream = Upload(file);
        return await imports.ImportAsync(stream, ct);
    }

    private static Stream Upload(IFormFile? file) =>
        file is { Length: > 0 } ? file.OpenReadStream() : throw new BadRequestException("file", "Choose a CSV file to upload.");

    [HttpGet("by-barcode/{code}")]
    public Task<BarcodeLookupDto> ByBarcode(string code, CancellationToken ct) => products.ByBarcodeAsync(code, ct);

    [HttpGet("barcodes/generate")]
    public Task<GeneratedBarcodeDto> GenerateBarcode(CancellationToken ct) => products.GenerateBarcodeAsync(ct);

    /// <summary>Label data for up to 200 products: ?ids=a,b,c.</summary>
    [HttpGet("by-ids")]
    public Task<IReadOnlyList<LabelProductDto>> ByIds([FromQuery] string? ids, CancellationToken ct) => products.ByIdsAsync(ids, ct);

    [HttpPost("bulk/category")]
    public Task<BulkResultDto> BulkCategory(BulkCategoryRequest request, CancellationToken ct) => products.SetCategoryAsync(request, ct);
}

[ApiController]
[Route("api/customers")]
public sealed class CustomersController(ICustomerService customers) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<CustomerDto>> List([FromQuery] CustomerType? type, CancellationToken ct) => customers.ListAsync(type, ct);
}
