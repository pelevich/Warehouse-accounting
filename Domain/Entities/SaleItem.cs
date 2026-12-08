namespace Domain.Entities
{
    public class SaleItem
    {
        public Guid Id { get; set; }
        public Guid SaleId { get; set; }
        public Sale Sale { get; set; }

        public Guid ProductId { get; set; }
        public Product Product { get; set; }

        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal EffectiveUnitPrice => UnitPrice > 0m ? UnitPrice : (Product?.Price ?? 0m);
        public decimal FullPrice => EffectiveUnitPrice * Quantity;
    }
}
