using CommunityToolkit.Mvvm.ComponentModel;

namespace App.Model.Trade
{
    public partial class SaleItemModel : ObservableObject
    {
        public Guid Id { get; set; }
        public string Barcode { get; set; }
        [ObservableProperty] public string name;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TotalAmount))]
        public int quantity;

        public int totalQuantity;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TotalAmount))]
        public decimal price;

        public decimal TotalAmount => Price * Quantity;
    }
}
