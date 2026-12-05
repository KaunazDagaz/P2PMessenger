using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;

namespace P2PMessenger.UI.Controls;

public static class Motion
{
    public static IPageTransition CreateForwardSlide()
    {
        CompositePageTransition transition = new();
        transition.PageTransitions.Add(new CrossFade(TimeSpan.FromMilliseconds(180))
        {
            FadeInEasing = new CubicEaseOut(),
            FadeOutEasing = new CubicEaseOut(),
        });
        transition.PageTransitions.Add(new PageSlide(TimeSpan.FromMilliseconds(200), PageSlide.SlideAxis.Horizontal)
        {
            SlideInEasing = new CubicEaseOut(),
            SlideOutEasing = new CubicEaseOut(),
        });
        return new ResettingPageTransition(transition);
    }

    public static IPageTransition CreateCrossFade() => new ResettingPageTransition(new CrossFade(TimeSpan.FromMilliseconds(150))
    {
        FadeInEasing = new CubicEaseOut(),
        FadeOutEasing = new CubicEaseOut(),
    });

    public static IPageTransition CreateLockFade() => new ResettingPageTransition(new CrossFade(TimeSpan.FromMilliseconds(160))
    {
        FadeInEasing = new CubicEaseOut(),
        FadeOutEasing = new CubicEaseOut(),
    });

    public static void CancelAndReset(TransitioningContentControl host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.PageTransition is ResettingPageTransition active)
        {
            active.Cancel(host.Content);
        }

        host.PageTransition = null;
        host.IsTransitionReversed = false;
        ResetPresenters(host);
    }

    public static void ResetPresenters(TransitioningContentControl host)
    {
        ArgumentNullException.ThrowIfNull(host);

        foreach (ContentPresenter presenter in host.GetTemplateDescendants().OfType<ContentPresenter>())
        {
            ResetVisual(presenter);
        }
    }

    internal static void ResetVisual(Visual visual)
    {
        visual.ClearValue(Visual.OpacityProperty);
        visual.ClearValue(Visual.RenderTransformProperty);
    }
}

public sealed class ResettingPageTransition(IPageTransition inner) : IPageTransition
{
    private ActiveRun? current;

    public IPageTransition Inner => inner;

    public async Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken)
    {
        if (from is not null)
        {
            Motion.ResetVisual(from);
        }

        if (to is not null)
        {
            Motion.ResetVisual(to);
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ActiveRun run = new(linked.Cancel, from);
        current = run;
        try
        {
            await inner.Start(from, to, forward, linked.Token);
        }
        finally
        {
            if (ReferenceEquals(current, run))
            {
                current = null;
            }

            if (!linked.IsCancellationRequested)
            {
                if (from is not null)
                {
                    from.IsVisible = false;
                    Motion.ResetVisual(from);
                }

                if (to is not null)
                {
                    Motion.ResetVisual(to);
                }
            }
        }
    }

    internal void Cancel(object? activeContent)
    {
        ActiveRun? run = current;
        if (run is null)
        {
            return;
        }

        current = null;
        run.Cancel(activeContent);
    }

    private sealed class ActiveRun(Action cancel, Visual? from)
    {
        public void Cancel(object? activeContent)
        {
            cancel();
            if (from is ContentPresenter presenter && !ReferenceEquals(presenter.Content, activeContent))
            {
                presenter.IsVisible = false;
            }
        }
    }
}
