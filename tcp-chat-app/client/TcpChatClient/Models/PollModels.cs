using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace TcpChatClient.Models;

public sealed class PollOptionViewModel : INotifyPropertyChanged
{
    private static readonly SolidColorBrush SelectedBorder = Freeze(new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)));
    private static readonly SolidColorBrush DefaultBorder = Freeze(new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55)));
    private static readonly SolidColorBrush SelectedFill = Freeze(new SolidColorBrush(Color.FromRgb(0x02, 0x84, 0xC7)));
    private static readonly SolidColorBrush DefaultFill = Freeze(new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69)));

    private string _text = string.Empty;
    private int _votes;
    private double _percentage;
    private bool _isSelected;

    public int PollId { get; init; }
    public int Index { get; init; }

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            OnPropertyChanged();
        }
    }

    public int Votes
    {
        get => _votes;
        set
        {
            if (_votes == value) return;
            _votes = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatsText));
        }
    }

    public double Percentage
    {
        get => _percentage;
        set
        {
            if (Math.Abs(_percentage - value) < 0.0001) return;
            _percentage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatsText));
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(BorderBrush));
            OnPropertyChanged(nameof(BarBrush));
            OnPropertyChanged(nameof(VotePrefix));
        }
    }

    public string VotePrefix => IsSelected ? "✓ " : string.Empty;
    public string StatsText => $"{Votes} {(Votes == 1 ? "vote" : "votes")} · {Percentage:F0}%";
    public Brush BorderBrush => IsSelected ? SelectedBorder : DefaultBorder;
    public Brush BarBrush => IsSelected ? SelectedFill : DefaultFill;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}

public sealed class PollViewModel : INotifyPropertyChanged
{
    private int _totalVotes;
    private int _selectedOptionIndex = -1;

    public int PollId { get; init; }
    public string Room { get; init; } = string.Empty;
    public string Creator { get; init; } = string.Empty;
    public string Question { get; init; } = string.Empty;
    public ObservableCollection<PollOptionViewModel> Options { get; } = new();

    public string MetaText => $"Poll #{PollId} · by {Creator} · {TotalVotes} total {(TotalVotes == 1 ? "vote" : "votes")}";

    public int TotalVotes
    {
        get => _totalVotes;
        set
        {
            _totalVotes = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MetaText));
        }
    }

    public int SelectedOptionIndex
    {
        get => _selectedOptionIndex;
        set
        {
            _selectedOptionIndex = value;
            foreach (var opt in Options)
                opt.IsSelected = opt.Index == value;
            OnPropertyChanged();
        }
    }

    public void UpdateOptions(IReadOnlyList<(string Text, int Votes)> optionData, int totalVotes)
    {
        TotalVotes = totalVotes;

        bool rebuild = Options.Count != optionData.Count;
        if (rebuild)
            Options.Clear();

        for (int i = 0; i < optionData.Count; i++)
        {
            double pct = totalVotes > 0 ? optionData[i].Votes * 100.0 / totalVotes : 0.0;
            if (rebuild)
            {
                Options.Add(new PollOptionViewModel
                {
                    PollId = PollId,
                    Index = i,
                    Text = optionData[i].Text,
                    Votes = optionData[i].Votes,
                    Percentage = pct,
                    IsSelected = i == _selectedOptionIndex
                });
            }
            else
            {
                var option = Options[i];
                option.Text = optionData[i].Text;
                option.Votes = optionData[i].Votes;
                option.Percentage = pct;
                option.IsSelected = i == _selectedOptionIndex;
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
