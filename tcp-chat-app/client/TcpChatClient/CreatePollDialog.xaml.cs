using System.Windows;
using System.Windows.Controls;

namespace TcpChatClient;

public partial class CreatePollDialog : Window
{
    private readonly List<TextBox> _optionBoxes = new();

    public string PollQuestion { get; private set; } = string.Empty;
    public List<string> PollOptions { get; private set; } = new();

    public CreatePollDialog()
    {
        InitializeComponent();
        AddOptionRow();
        AddOptionRow();
        AddOptionRow();
        Loaded += (_, _) => QuestionTextBox.Focus();
    }

    private void AddOptionRow()
    {
        if (_optionBoxes.Count >= 6)
            return;

        int index = _optionBoxes.Count + 1;
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var label = new TextBlock
        {
            Text = $"Option {index}",
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
            Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary")
        };

        var box = new TextBox { Height = 32 };
        Grid.SetColumn(box, 1);

        row.Children.Add(label);
        row.Children.Add(box);

        _optionBoxes.Add(box);
        OptionsPanel.Children.Add(row);
    }

    private void AddOption_Click(object sender, RoutedEventArgs e)
    {
        if (_optionBoxes.Count >= 6)
        {
            MessageBox.Show(this, "A poll can have at most 6 options.", "Limit Reached",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        AddOptionRow();
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        string question = QuestionTextBox.Text.Trim();
        var options = _optionBoxes
            .Select(tb => tb.Text.Trim())
            .Where(text => !string.IsNullOrEmpty(text))
            .ToList();

        if (string.IsNullOrEmpty(question))
        {
            MessageBox.Show(this, "Please enter a poll question.", "Validation",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (options.Count < 2)
        {
            MessageBox.Show(this, "Please fill in at least 2 options.", "Validation",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        PollQuestion = question;
        PollOptions = options;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
