namespace Wardrobe;

/// <summary>The palette from Colors.xaml, with the chosen color scheme applied on top.</summary>
public partial class Palette : ResourceDictionary
{
	public Palette()
	{
		InitializeComponent();
		ColorSchemes.ApplyTo(this);
	}
}
