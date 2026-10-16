using CommunityToolkit.Mvvm.ComponentModel;

namespace DoubleShoter.Models
{
    public partial class Table : ObservableObject
    {
        public int Id { get; set; }
        public int Number { get; set; }

        [ObservableProperty]
        private string _status = "Free"; // "Free" or "Occupied"

        [ObservableProperty]
        private int? _currentOrderId;
    }
}
