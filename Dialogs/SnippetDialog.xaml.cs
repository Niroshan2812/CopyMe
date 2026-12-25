using System.Windows;

namespace ClipVault.Dialogs;

public partial class SnippetDialog : Window
{
    public string ResultTitle { get; private set; } = string.Empty;
    public string ResultContent { get; private set; } = string.Empty;
    public List<string> ResultTags { get; private set; } = [];
    public bool ResultIsSnippet { get; private set; } = true;

    public SnippetDialog(
        string dialogTitle = "New Reusable Snippet",
        string initialTitle = "",
        string initialContent = "",
        IEnumerable<string>? initialTags = null,
        bool isSnippet = true)
    {
        InitializeComponent();
        HeaderText.Text = dialogTitle;
        TitleBox.Text = initialTitle;
        ContentBox.Text = initialContent;
        TagsBox.Text = initialTags is null ? string.Empty : string.Join(", ", initialTags);
        SnippetCheck.IsChecked = isSnippet;

        Loaded += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(TitleBox.Text))
                TitleBox.Focus();
            else
                ContentBox.Focus();
        };
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ContentBox.Text))
        {
            System.Windows.MessageBox.Show(this, "Please enter some content for the snippet.", "ClipVault",
                MessageBoxButton.OK, MessageBoxImage.Information);
            ContentBox.Focus();
            return;
        }

        ResultTitle = TitleBox.Text.Trim();
        ResultContent = ContentBox.Text;
        ResultTags = TagsBox.Text
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.TrimStart('#'))
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        ResultIsSnippet = SnippetCheck.IsChecked == true;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
