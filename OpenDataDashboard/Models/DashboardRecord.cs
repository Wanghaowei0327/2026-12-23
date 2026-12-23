using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace OpenDataDashboard.Models;

public sealed class DashboardRecord : INotifyPropertyChanged
{
    private bool _isSelected;
    private bool _isFavorite;

    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Area { get; init; } = "";
    public string County { get; init; } = "";
    public string Metric { get; init; } = "";
    public double Value { get; init; }
    public string SecondaryMetric { get; init; } = "";
    public string SecondaryValue { get; init; } = "";
    public string UpdatedAt { get; init; } = "";
    public string Note { get; init; } = "";

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; OnPropertyChanged(); }
    }

    public bool IsFavorite
    {
        get => _isFavorite;
        set { _isFavorite = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
