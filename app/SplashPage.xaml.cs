namespace Wardrobe;

/// <summary>Launch screen: the logo pops in on black with the version below, then fades into the app. Tap to skip.</summary>
public partial class SplashPage : ContentPage
{
    const double TotalMs = 4000;
    bool _started, _done;

    public SplashPage()
    {
        InitializeComponent();
        VersionLabel.Text = $"Version {AppInfo.Current.VersionString}";
    }

    void OnSizeChanged(object? sender, EventArgs e)
    {
        if (_started || Root.Width <= 0 || Root.Height <= 0) return;
        _started = true;

        Logo.WidthRequest = Logo.HeightRequest = Math.Min(Root.Width * 0.94, Root.Height * 0.7);

        bool dark = Application.Current?.RequestedTheme == AppTheme.Dark;
        Wipe.Color = Controls.Theme.Get(Controls.Theme.Background, dark);

        Logo.Scale = 0.85;
        Play();
    }

    void Play()
    {
        var timeline = new Animation();
        void At(double start, double dur, Action<double> step, Easing? ease = null)
            => timeline.Add(start / TotalMs, (start + dur) / TotalMs, new Animation(step, 0, 1, ease ?? Easing.Linear));

        At(0, 400, v => Logo.Opacity = v, Easing.CubicOut);
        At(0, 600, v => Logo.Scale = 0.85 + 0.15 * v, Easing.SpringOut);
        At(0, 400, v => VersionLabel.Opacity = v);
        At(TotalMs - 300, 300, v => Wipe.Opacity = v, Easing.CubicIn);   // always the last 300 ms

        timeline.Commit(this, "Splash", 16, (uint)TotalMs, Easing.Linear, (_, _) => GoToApp());
    }

    void OnTapped(object? sender, TappedEventArgs e)
    {
        this.AbortAnimation("Splash");
        GoToApp();
    }

    async void GoToApp()
    {
        if (_done) return;
        _done = true;
        // the data file holds the color scheme (it may differ from the cached one, e.g. after a restore elsewhere)
        var store = IPlatformApplication.Current?.Services.GetService<Services.WardrobeStore>();
        if (store is not null) await store.InitializeAsync();
        App.Reload();
    }
}
