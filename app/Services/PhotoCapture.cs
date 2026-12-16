using Wardrobe.Controls;

namespace Wardrobe.Services;

/// <summary>Opens the camera (asking for permission first). Problems are shown in the page's bottom sheet.</summary>
public static class PhotoCapture
{
	/// <summary>Returns the photo, or null if there is no camera, permission was refused or the user cancelled.</summary>
	public static async Task<FileResult?> TakePhotoAsync(BottomSheet sheet)
	{
		try
		{
			if (!MediaPicker.Default.IsCaptureSupported)
			{
				await sheet.ShowMessageAsync("No camera", "This device has no camera.");
				return null;
			}
			if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
				return null;
			return await MediaPicker.Default.CapturePhotoAsync();
		}
		catch (Exception ex)
		{
			await sheet.ShowMessageAsync("Couldn't take photo", ex.Message);
			return null;
		}
	}
}
