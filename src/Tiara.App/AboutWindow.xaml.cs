using System.Runtime.InteropServices;
using System.Windows;

namespace Tiara.App;

/// <summary>
/// The Help menu's About dialog (Step 09): the game's name and prototype status,
/// the dictionary in use (word count from the composition plus the resolved word-list
/// path) and the .NET version the game is running on. Read-only — OK closes it.
/// </summary>
public partial class AboutWindow : Window
{
    /// <summary>
    /// Opens the dialog. <paramref name="wordCount"/> is the composition's
    /// <see cref="GameComposition.WordCount"/>; <paramref name="dictionaryPath"/> is the
    /// resolved path the dictionary was loaded from.
    /// </summary>
    public AboutWindow(int wordCount, string dictionaryPath)
    {
        InitializeComponent();
        ArgumentNullException.ThrowIfNull(dictionaryPath);

        NameText.Text = "TIARA";
        SubtitleText.Text = "prototype";
        DictionaryText.Text = $"Dictionary: {wordCount:N0} words";
        PathText.Text = dictionaryPath;
        RuntimeText.Text = RuntimeInformation.FrameworkDescription;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
