using Application.Common;
using Contracts.Catalog;
using Contracts.Common;
using Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Catalog;

public interface ICategoryService
{
    Task<IReadOnlyList<CategoryDto>> ListAsync(CancellationToken ct);
    Task<CategoryDto> CreateAsync(SaveCategoryRequest request, CancellationToken ct);
}

public interface ICustomerService
{
    Task<IReadOnlyList<CustomerDto>> ListAsync(CustomerType? type, CancellationToken ct);
}

public sealed class CategoryService(
    IAppDbContext db,
    IPermissionService permissions,
    IValidator<SaveCategoryRequest> validator,
    ICatalogVersion catalogVersion,
    TimeProvider clock) : ICategoryService
{
    public async Task<IReadOnlyList<CategoryDto>> ListAsync(CancellationToken ct) =>
        await db.Categories.AsNoTracking().OrderBy(c => c.Name).Select(c => new CategoryDto(c.Id, c.Name)).ToListAsync(ct);

    public async Task<CategoryDto> CreateAsync(SaveCategoryRequest request, CancellationToken ct)
    {
        await permissions.AuthorizeAsync(PermissionKey.EditProducts, null, ct);
        await validator.ValidateAndThrowAsync(request, ct);

        var name = request.Name.Trim();
        var pattern = SearchPatterns.EscapeLike(name);
        if (await db.Categories.AnyAsync(c => EF.Functions.ILike(c.Name, pattern, SearchPatterns.Escape), ct))
        {
            throw new ConflictException($"A category named \"{name}\" already exists.");
        }

        var category = new Category { Id = Guid.CreateVersion7(), Name = name, CreatedAt = clock.GetUtcNow().UtcDateTime };
        db.Categories.Add(category);
        await catalogVersion.BumpAsync(ct);
        await db.SaveChangesAsync(ct);
        return new CategoryDto(category.Id, category.Name);
    }
}

public sealed class CustomerService(IAppDbContext db) : ICustomerService
{
    public async Task<IReadOnlyList<CustomerDto>> ListAsync(CustomerType? type, CancellationToken ct)
    {
        var query = db.Customers.AsNoTracking().Where(c => c.IsActive);
        if (type is { } t)
        {
            query = query.Where(c => c.Type == t);
        }

        return await query.OrderBy(c => c.Name).Select(c => new CustomerDto(c.Id, c.Name, c.Type)).ToListAsync(ct);
    }
}
