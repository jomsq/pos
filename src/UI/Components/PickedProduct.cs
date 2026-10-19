using Contracts.Catalog;

namespace UI.Components;

/// <summary>A product chosen in a <see cref="ProductPicker"/>. A scanned unit barcode carries that unit and its pack size.</summary>
public sealed record PickedProduct(CounterProductDto Product, string UnitName, decimal QtyInBase, bool FromScan);
