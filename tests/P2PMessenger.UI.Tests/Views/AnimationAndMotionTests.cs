using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using P2PMessenger.Application.Background;
using P2PMessenger.Application.LocalData;
using P2PMessenger.Core.Identity;
using P2PMessenger.UI.Controls;
using P2PMessenger.UI.Services;
using P2PMessenger.UI.ViewModels;
using P2PMessenger.UI.Views;

namespace P2PMessenger.UI.Tests.Views;

public sealed class AnimationAndMotionTests
{
    [Fact]
    public void AppearanceSettings_PersistsThemeAndReducedMotionInStore()
    {
        InMemorySettingsStore store = new();
        AppearanceSettings first = new(store);

        Assert.Equal(AppTheme.System, first.Theme);
        Assert.False(first.ReducedMotion);

        int changes = 0;
        first.Changed += (_, _) => changes++;

        Assert.Equal(AppTheme.Light, first.CycleTheme());
        Assert.Equal(AppTheme.Dark, first.CycleTheme());
        first.ReducedMotion = true;

        AppearanceSettings reloaded = new(store);
        Assert.Equal(AppTheme.Dark, reloaded.Theme);
        Assert.True(reloaded.ReducedMotion);
        Assert.Equal(3, changes);

        Assert.Equal(AppTheme.System, reloaded.CycleTheme());
        Assert.Equal(AppTheme.System, new AppearanceSettings(store).Theme);
    }

    [AvaloniaFact]
    public async Task SettingsMenu_ThemeAndReduceMotionButtons_UpdatePreferencesAndShellClasses()
    {
        ThemeVariant? originalTheme = Avalonia.Application.Current!.RequestedThemeVariant;
        try
        {
            InMemorySettingsStore store = new();
            await using var harness = UiHarness.Create(new InMemoryLocalData(), null, null, null, store, null, reducedMotion: false);
            Assert.True((await harness.Services.OpenLocalDataAsync(CancellationToken.None)).IsOpen);
            Assert.True((await harness.Services.Identities.CreateAsync("Alice", CancellationToken.None)).IsCreated);
            await harness.Shell.StartAsync(CancellationToken.None);

            var main = new MainView { DataContext = harness.Shell };
            harness.Show(main, 800, 760);
            var list = Assert.IsType<ContactListViewModel>(harness.Shell.CurrentPage);

            Assert.Contains("motion", main.Classes);
            Assert.DoesNotContain("reducedMotion", main.Classes);
            Assert.Equal("Theme: System", list.ThemeMenuText);
            Assert.Equal("Disable animations: Off", list.ReduceMotionMenuText);

            list.OpenMenuCommand.Execute(null);
            UiHarness.Flush();
            Assert.True(list.IsMenuOpen);

            var themeButton = UiHarness.Descendant<Button>(main, "ThemeButton");
            var motionButton = UiHarness.Descendant<Button>(main, "ReduceMotionButton");
            Assert.Equal("Theme: System", themeButton.Content);
            Assert.Equal("Disable animations: Off", motionButton.Content);

            list.CycleThemeCommand.Execute(null);
            UiHarness.Flush();
            Assert.Equal(AppTheme.Light, harness.Services.Appearance.Theme);
            Assert.Equal("Theme: Light", list.ThemeMenuText);
            Assert.True(list.IsMenuOpen);

            list.CycleThemeCommand.Execute(null);
            UiHarness.Flush();
            Assert.Equal(AppTheme.Dark, harness.Services.Appearance.Theme);
            Assert.Equal("Theme: Dark", list.ThemeMenuText);

            list.CycleThemeCommand.Execute(null);
            UiHarness.Flush();
            Assert.Equal(AppTheme.System, harness.Services.Appearance.Theme);
            Assert.Equal("Theme: System", list.ThemeMenuText);

            list.ToggleReduceMotionCommand.Execute(null);
            UiHarness.Flush();
            Assert.True(harness.Services.Appearance.ReducedMotion);
            Assert.Equal("Disable animations: On", list.ReduceMotionMenuText);
            Assert.Contains("reducedMotion", main.Classes);
            Assert.DoesNotContain("motion", main.Classes);

            harness.Messenger.Identity.Dispose();
        }
        finally
        {
            Avalonia.Application.Current!.RequestedThemeVariant = originalTheme;
        }
    }

    [AvaloniaFact]
    public async Task MainView_WithMotionEnabled_AppliesDirectionalPageTransitionsAndClearsWhenReduced()
    {
        await using var harness = UiHarness.Create(new InMemoryLocalData(), null, null, null, null, null, reducedMotion: false);
        Assert.True((await harness.Services.OpenLocalDataAsync(CancellationToken.None)).IsOpen);
        Assert.True((await harness.Services.Identities.CreateAsync("Alice", CancellationToken.None)).IsCreated);
        await harness.Shell.StartAsync(CancellationToken.None);

        var main = new MainView { DataContext = harness.Shell };
        harness.Show(main, 700, 760);

        var pageHost = Assert.IsType<TransitioningContentControl>(UiHarness.Find<ContentControl>(main, "PageHost"));
        var lockHost = Assert.IsType<TransitioningContentControl>(UiHarness.Find<ContentControl>(main, "LockHost"));
        Assert.NotNull(lockHost.PageTransition);
        Assert.Contains("motion", main.Classes);

        var list = Assert.IsType<ContactListViewModel>(harness.Shell.CurrentPage);
        list.MyCodeCommand.Execute(null);
        UiHarness.Flush();
        Assert.Equal(NavigationMotion.Forward, harness.Shell.LastNavigationMotion);
        Assert.IsType<CompositePageTransition>(Assert.IsType<ResettingPageTransition>(pageHost.PageTransition).Inner);
        Assert.False(pageHost.IsTransitionReversed);

        harness.Shell.GoBack();
        UiHarness.Flush();
        Assert.Equal(NavigationMotion.Backward, harness.Shell.LastNavigationMotion);
        Assert.IsType<CompositePageTransition>(Assert.IsType<ResettingPageTransition>(pageHost.PageTransition).Inner);
        Assert.True(pageHost.IsTransitionReversed);

        harness.Shell.IsWide = true;
        UiHarness.Flush();
        list.MyCodeCommand.Execute(null);
        UiHarness.Flush();
        Assert.Equal(NavigationMotion.CrossFade, harness.Shell.LastNavigationMotion);
        Assert.IsType<CrossFade>(Assert.IsType<ResettingPageTransition>(pageHost.PageTransition).Inner);
        Assert.False(pageHost.IsTransitionReversed);

        harness.Services.Appearance.ReducedMotion = true;
        UiHarness.Flush();
        Assert.Null(pageHost.PageTransition);
        Assert.Null(lockHost.PageTransition);
        Assert.False(pageHost.IsTransitionReversed);
        Assert.Contains("reducedMotion", main.Classes);
        Assert.DoesNotContain("motion", main.Classes);

        harness.Messenger.Identity.Dispose();
    }

    [AvaloniaFact]
    public async Task DisablingAnimations_AfterAnimatedNavigation_KeepsEverySubsequentPageVisible()
    {
        await using var harness = UiHarness.Create(new InMemoryLocalData(), null, null, null, null, null, reducedMotion: false);
        Assert.True((await harness.Services.OpenLocalDataAsync(CancellationToken.None)).IsOpen);
        Assert.True((await harness.Services.Identities.CreateAsync("Alice", CancellationToken.None)).IsCreated);
        await harness.Shell.StartAsync(CancellationToken.None);

        using KeySet bobKeys = KeySet.Create();
        using KeySet carolKeys = KeySet.Create();
        _ = await harness.AddContactAsync(bobKeys, "Bob");
        _ = await harness.AddContactAsync(carolKeys, "Carol");

        var main = new MainView { DataContext = harness.Shell };
        Window window = harness.Show(main, 1100, 760);
        var pageHost = Assert.IsType<TransitioningContentControl>(UiHarness.Find<ContentControl>(main, "PageHost"));
        var list = Assert.IsType<ContactListViewModel>(harness.Shell.CurrentPage);

        await RunTransitionAsync(pageHost, () => list.Contacts.Single(static contact => contact.Name == "Bob").OpenCommand.Execute(null));
        AssertHostClean(pageHost, harness.Shell.DetailPage);

        list.ToggleReduceMotionCommand.Execute(null);
        UiHarness.Flush();
        Assert.True(harness.Services.Appearance.ReducedMotion);
        Assert.Null(pageHost.PageTransition);

        list.Contacts.Single(static contact => contact.Name == "Carol").OpenCommand.Execute(null);
        UiHarness.Flush();
        var carolChat = Assert.IsType<ConversationViewModel>(harness.Shell.DetailPage);
        AssertHostClean(pageHost, carolChat);
        Assert.Contains(carolChat.Fingerprint, UiHarness.Texts(main));

        list.Contacts.Single(static contact => contact.Name == "Bob").OpenCommand.Execute(null);
        UiHarness.Flush();
        var bobChat = Assert.IsType<ConversationViewModel>(harness.Shell.DetailPage);
        AssertHostClean(pageHost, bobChat);
        Assert.Contains(bobChat.Fingerprint, UiHarness.Texts(main));

        list.MyCodeCommand.Execute(null);
        UiHarness.Flush();
        AssertHostClean(pageHost, harness.Shell.DetailPage);
        Assert.Contains("Your contact code", UiHarness.Texts(main));

        harness.Shell.GoBack();
        UiHarness.Flush();
        AssertHostClean(pageHost, null);

        list.Contacts.Single(static contact => contact.Name == "Carol").OpenCommand.Execute(null);
        UiHarness.Flush();
        var carolAgain = Assert.IsType<ConversationViewModel>(harness.Shell.DetailPage);
        AssertHostClean(pageHost, carolAgain);
        Assert.Contains(carolAgain.Fingerprint, UiHarness.Texts(main));

        list.AddContactCommand.Execute(null);
        UiHarness.Flush();
        AssertHostClean(pageHost, harness.Shell.DetailPage);
        Assert.Contains("Contact code", UiHarness.Texts(main));

        harness.Shell.GoBack();
        UiHarness.Flush();

        window.Width = 700;
        UiHarness.Flush();
        harness.Services.Appearance.ReducedMotion = false;
        UiHarness.Flush();

        await RunTransitionAsync(pageHost, () => list.MyCodeCommand.Execute(null));
        AssertHostClean(pageHost, harness.Shell.DetailPage);

        await RunTransitionAsync(pageHost, () => harness.Shell.GoBack());
        AssertHostClean(pageHost, list);

        harness.Services.Appearance.ReducedMotion = true;
        UiHarness.Flush();

        list.MyCodeCommand.Execute(null);
        UiHarness.Flush();
        AssertHostClean(pageHost, harness.Shell.DetailPage);
        Assert.Contains("Your contact code", UiHarness.Texts(main));

        harness.Shell.GoBack();
        UiHarness.Flush();
        AssertHostClean(pageHost, list);

        list.Contacts.Single(static contact => contact.Name == "Bob").OpenCommand.Execute(null);
        UiHarness.Flush();
        var narrowBob = Assert.IsType<ConversationViewModel>(harness.Shell.DetailPage);
        AssertHostClean(pageHost, narrowBob);
        Assert.Contains(narrowBob.Fingerprint, UiHarness.Texts(main));

        harness.Shell.GoBack();
        UiHarness.Flush();
        AssertHostClean(pageHost, list);

        harness.Messenger.Identity.Dispose();
    }

    [AvaloniaFact]
    public async Task DisablingAnimations_MidTransition_CancelsAndKeepsPagesVisible()
    {
        await using var harness = UiHarness.Create(new InMemoryLocalData(), null, null, null, null, null, reducedMotion: false);
        Assert.True((await harness.Services.OpenLocalDataAsync(CancellationToken.None)).IsOpen);
        Assert.True((await harness.Services.Identities.CreateAsync("Alice", CancellationToken.None)).IsCreated);
        await harness.Shell.StartAsync(CancellationToken.None);

        var main = new MainView { DataContext = harness.Shell };
        harness.Show(main, 700, 760);
        var pageHost = Assert.IsType<TransitioningContentControl>(UiHarness.Find<ContentControl>(main, "PageHost"));
        var list = Assert.IsType<ContactListViewModel>(harness.Shell.CurrentPage);

        list.MyCodeCommand.Execute(null);
        UiHarness.Flush();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        UiHarness.Flush();

        harness.Services.Appearance.ReducedMotion = true;
        UiHarness.Flush();
        await Task.Delay(250, TestContext.Current.CancellationToken);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(4);
        UiHarness.Flush();

        var profile = Assert.IsType<ProfileViewModel>(harness.Shell.DetailPage);
        AssertHostClean(pageHost, profile);
        Assert.Contains("Your contact code", UiHarness.Texts(main));

        harness.Shell.GoBack();
        UiHarness.Flush();
        AssertHostClean(pageHost, list);

        list.AddContactCommand.Execute(null);
        UiHarness.Flush();
        AssertHostClean(pageHost, harness.Shell.DetailPage);
        Assert.Contains("Contact code", UiHarness.Texts(main));

        harness.Messenger.Identity.Dispose();
    }

    [AvaloniaFact]
    public async Task DisablingAnimations_AfterLockScreenFade_KeepsNextLockScreenVisible()
    {
        using SavedData saved = new();
        await using var harness = UiHarness.Create(saved.Open(), null, null, null, null, null, reducedMotion: false);
        Assert.True((await harness.Services.CreateLocalDataAsync(SavedData.Passphrase, CancellationToken.None)).IsOpen);
        Assert.True((await harness.Services.Identities.CreateAsync("Alice", CancellationToken.None)).IsCreated);
        await harness.Shell.StartAsync(CancellationToken.None);

        var main = new MainView { DataContext = harness.Shell };
        harness.Show(main, 800, 760);
        var lockHost = Assert.IsType<TransitioningContentControl>(UiHarness.Find<ContentControl>(main, "LockHost"));

        harness.Shell.LockCommand.Execute(null);
        UiHarness.Flush();
        Assert.True(harness.Shell.IsLocked);
        AssertHostClean(lockHost, harness.Shell.LockPage);

        Assert.True(await harness.Services.Lock.UnlockAsync(SavedData.Passphrase, CancellationToken.None));
        UiHarness.Flush();

        await RunTransitionAsync(lockHost, () => harness.Shell.LockCommand.Execute(null));
        Assert.True(harness.Shell.IsLocked);
        AssertHostClean(lockHost, harness.Shell.LockPage);

        Assert.True(await harness.Services.Lock.UnlockAsync(SavedData.Passphrase, CancellationToken.None));
        UiHarness.Flush();
        Assert.False(harness.Shell.IsLocked);

        harness.Services.Appearance.ReducedMotion = true;
        UiHarness.Flush();

        harness.Shell.LockCommand.Execute(null);
        UiHarness.Flush();
        var unlock = Assert.IsType<UnlockViewModel>(harness.Shell.LockPage);
        Assert.True(harness.Shell.IsLocked);
        AssertHostClean(lockHost, unlock);

        Assert.True(await harness.Services.Lock.UnlockAsync(SavedData.Passphrase, CancellationToken.None));
        UiHarness.Flush();
        harness.Shell.LockCommand.Execute(null);
        UiHarness.Flush();
        AssertHostClean(lockHost, Assert.IsType<UnlockViewModel>(harness.Shell.LockPage));

        harness.Messenger.Identity.Dispose();
    }

    [AvaloniaFact]
    public async Task Dialog_OpeningAndClosing_TogglesOpenPseudoClass()
    {
        await using var harness = UiHarness.Create();
        var dialog = new Dialog { Content = new Border { Height = 20 } };
        harness.Show(dialog);
        Assert.DoesNotContain(":open", dialog.Classes);

        dialog.IsOpen = true;
        UiHarness.Flush();
        Assert.Contains(":open", dialog.Classes);

        dialog.IsOpen = false;
        UiHarness.Flush();
        Assert.DoesNotContain(":open", dialog.Classes);
    }

    private static async Task RunTransitionAsync(TransitioningContentControl host, Action navigate)
    {
        bool completed = false;
        void OnCompleted(object? sender, TransitionCompletedEventArgs e)
        {
            if (e.HasRunToCompletion && ReferenceEquals(e.To, host.Content))
            {
                completed = true;
            }
        }

        host.TransitionCompleted += OnCompleted;
        try
        {
            navigate();
            UiHarness.Flush();
            DateTime deadline = DateTime.UtcNow.AddSeconds(2);
            while (!completed && DateTime.UtcNow < deadline)
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
                UiHarness.Flush();
                await Task.Delay(25, TestContext.Current.CancellationToken);
            }

            Assert.True(completed, "The page transition did not run to completion.");
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
            UiHarness.Flush();
        }
        finally
        {
            host.TransitionCompleted -= OnCompleted;
        }
    }

    private static void AssertHostClean(TransitioningContentControl host, object? expectedContent)
    {
        ContentPresenter[] presenters = [.. host.GetTemplateDescendants().OfType<ContentPresenter>()];
        Assert.Equal(2, presenters.Length);
        foreach (ContentPresenter presenter in presenters)
        {
            Assert.Equal(1.0, presenter.Opacity);
            Assert.Null(presenter.RenderTransform);
        }

        if (expectedContent is not null)
        {
            ContentPresenter active = Assert.Single(presenters, static presenter => presenter.IsVisible);
            Assert.Same(expectedContent, active.Content);
            Assert.Equal(1.0, active.Opacity);
            Assert.Null(active.RenderTransform);
        }
    }
}
