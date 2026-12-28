using AgTerm.Core.Install;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AgTerm.App;

/// <summary>The dialog of the first launch: one checkbox for each optional installer.</summary>
internal static class WelcomeDialog
{
    public static ContentDialog Create(XamlRoot xamlRoot)
    {
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock { Text = FirstRunWelcome.Message, TextWrapping = TextWrapping.Wrap });
        foreach (var option in FirstRunWelcome.Options)
            content.Children.Add(Row(option));

        return new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = FirstRunWelcome.Title,
            Content = new ScrollViewer { Content = content },
            PrimaryButtonText = "Install",
            CloseButtonText = "Later",
            DefaultButton = ContentDialogButton.Primary,
        };
    }

    /// <summary>The ids of the checked installers, in the order they run.</summary>
    public static IReadOnlyList<string> Checked(ContentDialog dialog) =>
        ((StackPanel)((ScrollViewer)dialog.Content).Content).Children.OfType<CheckBox>()
            .Where(box => box.IsChecked == true)
            .Select(box => (string)box.Tag)
            .ToArray();

    private static CheckBox Row(WelcomeOption option)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = option.Label, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock
        {
            Text = option.Description,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7,
        });
        var box = new CheckBox
        {
            Content = text,
            IsChecked = true,
            Tag = option.InstallerId,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetAutomationId(box, option.AutomationId);
        AutomationProperties.SetName(box, option.Label);
        AutomationProperties.SetHelpText(box, option.Description);
        return box;
    }
}
