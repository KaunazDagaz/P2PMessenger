using P2PMessenger.Application.Background;

namespace P2PMessenger.UI.Services;

public sealed class AppearanceSettings
{
    public const string CustomThemeKey = "ui.theme.custom";
    public const string DarkThemeKey = "ui.theme.dark";
    public const string ReducedMotionKey = "ui.motion.reduced";

    private readonly ISettingsStore store;
    private readonly bool defaultReducedMotion;

    public AppearanceSettings(ISettingsStore store, bool defaultReducedMotion = false)
    {
        ArgumentNullException.ThrowIfNull(store);

        this.store = store;
        this.defaultReducedMotion = defaultReducedMotion;
    }

    public event EventHandler? Changed;

    public AppTheme Theme
    {
        get
        {
            if (!store.ReadFlag(CustomThemeKey, false))
            {
                return AppTheme.System;
            }

            return store.ReadFlag(DarkThemeKey, false) ? AppTheme.Dark : AppTheme.Light;
        }
        set
        {
            if (value == Theme)
            {
                return;
            }

            store.WriteFlag(CustomThemeKey, value != AppTheme.System);
            store.WriteFlag(DarkThemeKey, value == AppTheme.Dark);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool ReducedMotion
    {
        get => store.ReadFlag(ReducedMotionKey, defaultReducedMotion);
        set
        {
            if (value == ReducedMotion)
            {
                return;
            }

            store.WriteFlag(ReducedMotionKey, value);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public AppTheme CycleTheme()
    {
        AppTheme next = Theme switch
        {
            AppTheme.System => AppTheme.Light,
            AppTheme.Light => AppTheme.Dark,
            _ => AppTheme.System,
        };
        Theme = next;
        return next;
    }

    public void NotifyReset() => Changed?.Invoke(this, EventArgs.Empty);
}
