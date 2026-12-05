using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using P2PMessenger.Core.Identity;
using P2PMessenger.UI.Controls;
using P2PMessenger.UI.ViewModels;
using P2PMessenger.UI.Views;

namespace P2PMessenger.UI.Tests.Views;

public sealed class AccessibilityTests
{
    [AvaloniaFact]
    public async Task Dialog_UsesCycleTabNavigationAndRestoresFocusWhenClosed()
    {
        await using var harness = UiHarness.Create();
        var trigger = new Button { Content = "Open", Focusable = true };
        var dialog = new Dialog { Content = new Button { Content = "Confirm" } };
        var root = new Grid { Children = { trigger, dialog } };
        harness.Show(root);

        trigger.Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.True(trigger.IsFocused);

        dialog.IsOpen = true;
        Dispatcher.UIThread.RunJobs();
        var card = dialog.GetVisualDescendants().OfType<Border>().Single(static border => border.Name == "PART_Card");
        Assert.Equal(KeyboardNavigationMode.Cycle, KeyboardNavigation.GetTabNavigation(card));
        Assert.True(card.IsFocused);

        dialog.IsOpen = false;
        Dispatcher.UIThread.RunJobs();
        Assert.True(trigger.IsFocused);
    }

    [AvaloniaFact]
    public async Task MainView_AutomationMetadata_SetsHeadingsAndLiveRegions()
    {
        await using var harness = await UiHarness.StartAsync("Alice");
        var main = new MainView { DataContext = harness.Shell };
        harness.Show(main, 1100, 760);

        Assert.Equal(1, AutomationProperties.GetHeadingLevel(UiHarness.Find<TextBlock>(main, "MasterTitleText")));
        Assert.Equal(1, AutomationProperties.GetHeadingLevel(UiHarness.Find<TextBlock>(main, "TitleText")));
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(UiHarness.Find<ItemsControl>(main, "ToastHost")));
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(UiHarness.Find<TextBlock>(main, "ErrorText")));

        harness.Messenger.Identity.Dispose();
    }

    [AvaloniaFact]
    public async Task MainView_KeyboardShortcuts_FocusSearchNavigateBackAndLock()
    {
        using SavedData saved = new();
        await using var harness = UiHarness.Create(saved.Open());
        Assert.True((await harness.Services.CreateLocalDataAsync(SavedData.Passphrase, CancellationToken.None)).IsOpen);
        Assert.True((await harness.Services.Identities.CreateAsync("Alice", CancellationToken.None)).IsCreated);
        await harness.Shell.StartAsync(CancellationToken.None);
        using KeySet bobKeys = KeySet.Create();
        _ = await harness.AddContactAsync(bobKeys, "Bob");

        var main = new MainView { DataContext = harness.Shell };
        Window window = harness.Show(main, 700, 760);
        var list = Assert.IsType<ContactListViewModel>(harness.Shell.CurrentPage);
        var searchBox = UiHarness.Descendant<TextBox>(main, "SearchBox");
        Assert.False(searchBox.IsFocused);

        window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, null);
        UiHarness.Flush();
        Assert.True(searchBox.IsFocused);

        list.MyCodeCommand.Execute(null);
        UiHarness.Flush();
        Assert.IsType<ProfileViewModel>(harness.Shell.CurrentPage);

        window.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
        UiHarness.Flush();
        Assert.Same(list, harness.Shell.CurrentPage);

        list.DeleteAllDataCommand.Execute(null);
        UiHarness.Flush();
        window.KeyPress(Key.L, RawInputModifiers.Control, PhysicalKey.L, null);
        UiHarness.Flush();
        Assert.False(harness.Shell.IsLocked);

        list.DeleteAll.CancelCommand.Execute(null);
        UiHarness.Flush();
        window.KeyPress(Key.L, RawInputModifiers.Control, PhysicalKey.L, null);
        UiHarness.Flush();
        Assert.True(harness.Shell.IsLocked);

        harness.Messenger.Identity.Dispose();
    }
}
