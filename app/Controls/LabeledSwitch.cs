using Microsoft.Maui.Controls.Shapes;

namespace Wardrobe.Controls;

/// <summary>
/// Pill switch with ON/OFF text inside. On: filled accent, knob right. Off: accent outline, knob left.
/// </summary>
public sealed class LabeledSwitch : ContentView
{
	const double TrackWidth = 84, TrackHeight = 36, Stroke = 2, Inset = 4;
	const double KnobSize = TrackHeight - 2 * Stroke - 2 * Inset;
	const double KnobTravel = TrackWidth - 2 * Stroke - 2 * Inset - KnobSize;

	readonly Border _track;
	readonly Border _knob;
	readonly Label _onText;
	readonly Label _offText;
	bool _isOn;

	public event EventHandler<bool>? Toggled;

	public LabeledSwitch()
	{
		_onText = MakeText("ON", LayoutOptions.Start, new Thickness(12, 0, 0, 0));
		_offText = MakeText("OFF", LayoutOptions.End, new Thickness(0, 0, 10, 0));
		_knob = new Border
		{
			WidthRequest = KnobSize,
			HeightRequest = KnobSize,
			StrokeThickness = 0,
			StrokeShape = new RoundRectangle { CornerRadius = KnobSize / 2 },
			HorizontalOptions = LayoutOptions.Start,
			VerticalOptions = LayoutOptions.Center,
			Margin = new Thickness(Inset, 0),
		};
		_track = new Border
		{
			WidthRequest = TrackWidth,
			HeightRequest = TrackHeight,
			StrokeThickness = Stroke,
			StrokeShape = new RoundRectangle { CornerRadius = TrackHeight / 2 },
			Padding = 0,
			HorizontalOptions = LayoutOptions.End,
			VerticalOptions = LayoutOptions.Center,
			Content = new Grid { Children = { _onText, _offText, _knob } },
		};
		_track.SetColor(Border.StrokeProperty, Theme.Accent);
		_track.OnTapped(() =>
		{
			SetState(!_isOn, animate: true);
			Toggled?.Invoke(this, _isOn);
		});
		Content = _track;
		SetState(false, animate: false);
	}

	public bool IsOn
	{
		get => _isOn;
		set => SetState(value, animate: false);
	}

	static Label MakeText(string text, LayoutOptions position, Thickness margin) => new()
	{
		Text = text,
		FontFamily = Theme.FontSemibold,
		FontSize = 13,
		HorizontalOptions = position,
		VerticalOptions = LayoutOptions.Center,
		Margin = margin,
		InputTransparent = true,
	};

	void SetState(bool on, bool animate)
	{
		_isOn = on;
		SemanticProperties.SetDescription(_track, on ? "On" : "Off");

		_track.SetColor(BackgroundColorProperty, on ? Theme.Accent : Theme.Surface);
		_knob.SetColor(BackgroundColorProperty, on ? Theme.OnAccent : Theme.Accent);
		_onText.SetColor(Label.TextColorProperty, Theme.OnAccent);
		_offText.SetColor(Label.TextColorProperty, Theme.Accent);
		_onText.IsVisible = on;
		_offText.IsVisible = !on;

		double x = on ? KnobTravel : 0;
		if (animate)
			_ = _knob.TranslateToAsync(x, 0, 160, Easing.CubicOut);
		else
			_knob.TranslationX = x;
	}
}
