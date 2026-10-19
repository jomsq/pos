using Contracts.Inventory;

namespace UI.Features.Inventory;

public enum CountScope
{
    Category,
    Products,
    Everything,
}

/// <summary>Fields of the Start count dialog; names match <see cref="StartStockCountRequest"/>.</summary>
public sealed class StartCountForm
{
    public string Name { get; set; } = "";

    public CountScope Scope { get; set; } = CountScope.Category;

    public Guid? CategoryId { get; set; }

    public List<(Guid Id, string Name)> Products { get; } = [];

    public StartStockCountRequest ToRequest() => new(
        Name.Trim(),
        Scope == CountScope.Category ? CategoryId : null,
        Scope == CountScope.Products ? Products.Select(p => p.Id).ToList() : null);

    public IEnumerable<(string Field, string Key)> Problems()
    {
        if (Scope == CountScope.Category && CategoryId is null)
        {
            yield return (nameof(CategoryId), "Count.CategoryRequired");
        }

        if (Scope == CountScope.Products && Products.Count == 0)
        {
            yield return (nameof(Products), "Count.ProductsRequired");
        }
    }
}
