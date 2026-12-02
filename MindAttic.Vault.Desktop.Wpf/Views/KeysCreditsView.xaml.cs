using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using MindAttic.Vault.Credentials;
using MindAttic.Vault.Desktop.ViewModels;

namespace MindAttic.Vault.Desktop.Views;

/// <summary>
/// The Keys and credits tab. The curl with the real key goes from <see cref="ProviderCreditsViewModel.CurlWithKey"/>
/// straight into the clipboard on Copy with key, never through a binding.
/// </summary>
public partial class KeysCreditsView : UserControl
{
    public KeysCreditsView() => InitializeComponent();

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ProviderCreditsViewModel row }) SetClipboard(row.Curl);
    }

    private void CopyWithKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ProviderCreditsViewModel row }) SetClipboard(row.CurlWithKey());
    }

    private void CopyRemoval_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: StrayKey stray }) SetClipboard(stray.RemovalCommand);
    }

    private static void SetClipboard(string text)
    {
        if (text.Length == 0) return;
        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException)
        {
            // Another app holds the clipboard; the click does nothing rather than crash the window.
        }
    }
}
