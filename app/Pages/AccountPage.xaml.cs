using System.Globalization;
using Wardrobe.Controls;
using Wardrobe.Services;

namespace Wardrobe.Pages;

/// <summary>Log in / create account, back up and restore (same flows as the TodoLists app).</summary>
public partial class AccountPage : ContentPage
{
	readonly CloudSync _sync;
	readonly WardrobeStore _store;
	bool _registerMode;

	public AccountPage(CloudSync sync, WardrobeStore store)
	{
		_sync = sync;
		_store = store;
		InitializeComponent();
		SystemThemeSwitch.IsOn = ColorSchemes.Current == ColorSchemes.SystemTheme;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		_sync.StateChanged += Refresh;
		Refresh();
		await _sync.InitializeAsync();
		Refresh();
	}

	protected override void OnDisappearing()
	{
		_sync.StateChanged -= Refresh;
		base.OnDisappearing();
	}

	protected override bool OnBackButtonPressed() => Sheet.HandleBack() || base.OnBackButtonPressed();

	void Refresh()
	{
		LoggedOutPanel.IsVisible = !_sync.IsLoggedIn;
		LoggedInPanel.IsVisible = _sync.IsLoggedIn;

		if (!_sync.IsLoggedIn)
		{
			if (_sync.LastError != null) ShowError(ErrorLabel, _sync.LastError);
			return;
		}

		UserLabel.Text = $"Logged in as {_sync.Username}";
		var last = _sync.LastBackup is { } t ? t.ToString("d MMM, HH:mm", CultureInfo.InvariantCulture) : null;
		StatusLabel.Text = _sync.State switch
		{
			SyncState.Uploading => "Backing up…",
			SyncState.Offline => "Offline. Changes will be backed up later.",
			SyncState.Conflict => "The backup was changed from another phone. Choose below which data to keep.",
			SyncState.Error => _sync.LastError ?? "Backup failed.",
			_ => last == null ? "Not backed up yet" : $"Last backup: {last}",
		};
		StatusDot.SetColor(BackgroundColorProperty, _sync.State switch
		{
			SyncState.UpToDate => Theme.Accent,
			SyncState.Conflict or SyncState.Error => Theme.Danger,
			_ => Theme.TextSecondary,
		});
		BackupButton.Text = _sync.State == SyncState.Conflict ? "Keep this phone's data" : "Back up now";
	}

	// ---------------- logged out ----------------

	void OnModeClicked(object? sender, EventArgs e)
	{
		_registerMode = !_registerMode;
		InvitePanel.IsVisible = _registerMode;
		ConfirmPanel.IsVisible = _registerMode;
		ConfirmPasswordEntry.Text = "";
		LoginButton.Text = _registerMode ? "Create account" : "Log in";
		ModeButton.Text = _registerMode ? "I already have an account" : "Create a new account";
		ErrorLabel.IsVisible = false;
	}

	async void OnLoginClicked(object? sender, EventArgs e)
	{
		var user = UsernameEntry.Text?.Trim() ?? "";
		var pass = PasswordEntry.Text ?? "";
		if (user.Length < 3) { ShowError(ErrorLabel, "Enter your username."); return; }
		if (pass.Length < 8) { ShowError(ErrorLabel, "The password has at least 8 characters."); return; }
		if (_registerMode && pass != (ConfirmPasswordEntry.Text ?? ""))
		{ ShowError(ErrorLabel, "The passwords don't match. Type the same password in both fields."); return; }

		UnfocusAll();
		string? error;
		using (BusyScope())
			error = _registerMode
				? await _sync.RegisterAsync(user, pass, InviteEntry.Text?.Trim() ?? "")
				: await _sync.LoginAsync(user, pass);
		if (error != null) { ShowError(ErrorLabel, error); return; }

		PasswordEntry.Text = ConfirmPasswordEntry.Text = InviteEntry.Text = "";
		ErrorLabel.IsVisible = false;
		Refresh();
		await AfterLoginAsync();
	}

	/// <summary>New phone with no data → restore. Data on both sides → ask. Nothing on the server → first backup.</summary>
	async Task AfterLoginAsync()
	{
		bool? hasBackup;
		using (BusyScope()) hasBackup = await _sync.HasBackupAsync();

		if (hasBackup == false) { await _sync.UploadAsync(); return; }
		if (hasBackup == null) { await Sheet.ShowMessageAsync("Can't reach the server", "Logged in, but the backup could not be checked. Try again later."); return; }

		if (_store.IsEmpty) { await RestoreAndReloadAsync(); return; }
		await AskWhichDataAsync("Backup found",
			"This account already has a backup, and this phone has clothes too. Which one do you want to keep?");
	}

	async Task AskWhichDataAsync(string title, string message)
	{
		var choice = await Sheet.ShowChoiceAsync(title, message,
			["Use the backup (replace this phone's data)", "Keep this phone's data (replace the backup)"],
			"Decide later");

		if (choice == 0) await RestoreAndReloadAsync();
		else if (choice == 1) using (BusyScope()) await _sync.UploadAsync(overwrite: true);
	}

	// ---------------- logged in ----------------

	async void OnBackupClicked(object? sender, EventArgs e)
	{
		if (_sync.State == SyncState.Conflict)
		{
			if (!await Sheet.ShowConfirmAsync("Replace the backup?",
					"The backup will be replaced with what is on this phone. Changes made on the other phone will be lost.",
					"Replace", destructive: true))
				return;
			using (BusyScope()) await _sync.UploadAsync(overwrite: true);
			return;
		}
		using (BusyScope()) await _sync.UploadAsync();
	}

	async void OnSystemThemeToggled(object? sender, bool useSystem)
	{
		var scheme = useSystem ? ColorSchemes.SystemTheme : ColorSchemes.Red;
		if (scheme == ColorSchemes.Current)
			return;
		await Task.Delay(200);                       // let the knob finish sliding
		await _store.SetColorSchemeAsync(scheme);   // also backs it up
		App.Reload("account");                     // rebuilds the tabs in the new colors, back on this one
	}

	async void OnRestoreClicked(object? sender, EventArgs e)
	{
		if (!_store.IsEmpty && !await Sheet.ShowConfirmAsync("Restore from backup?",
				"Everything on this phone will be replaced with the backup.", "Restore", destructive: true))
			return;
		await RestoreAndReloadAsync();
	}

	async Task RestoreAndReloadAsync()
	{
		string? error;
		using (BusyScope()) error = await _sync.RestoreAsync();
		if (error != null) { await Sheet.ShowMessageAsync("Restore failed", error); return; }
		App.Reload();   // every tab shows the restored data
	}

	void OnChangePasswordClicked(object? sender, EventArgs e)
	{
		PasswordPanel.IsVisible = !PasswordPanel.IsVisible;
		PasswordErrorLabel.IsVisible = false;
	}

	async void OnSavePasswordClicked(object? sender, EventArgs e)
	{
		var current = CurrentPasswordEntry.Text ?? "";
		var next = NewPasswordEntry.Text ?? "";
		if (next.Length < 8) { ShowError(PasswordErrorLabel, "The new password needs at least 8 characters."); return; }
		if (next != (ConfirmNewPasswordEntry.Text ?? ""))
		{ ShowError(PasswordErrorLabel, "The new passwords don't match. Type the same password in both fields."); return; }

		UnfocusAll();
		string? error;
		using (BusyScope()) error = await _sync.ChangePasswordAsync(current, next);
		if (error != null) { ShowError(PasswordErrorLabel, error); return; }

		CurrentPasswordEntry.Text = NewPasswordEntry.Text = ConfirmNewPasswordEntry.Text = "";
		PasswordPanel.IsVisible = false;
		await Sheet.ShowMessageAsync("Password changed", "Other phones using this account will need to log in again.");
	}

	async void OnLogoutClicked(object? sender, EventArgs e)
	{
		if (!await Sheet.ShowConfirmAsync("Log out?",
				"Your clothes stay on this phone, but changes will no longer be backed up.", "Log out", destructive: true))
			return;
		_sync.Logout();
		Refresh();
	}

	// ---------------- helpers ----------------

	IDisposable BusyScope()
	{
		Busy.IsVisible = true;
		return new Scope(() => Busy.IsVisible = false);
	}

	sealed class Scope(Action onDispose) : IDisposable
	{
		public void Dispose() => onDispose();
	}

	static void ShowError(Label label, string text)
	{
		label.Text = text;
		label.IsVisible = true;
	}

	void UnfocusAll()
	{
		foreach (var entry in new[] { UsernameEntry, PasswordEntry, ConfirmPasswordEntry, InviteEntry, CurrentPasswordEntry, NewPasswordEntry, ConfirmNewPasswordEntry })
			entry.Unfocus();
	}

	void OnFieldFocusChanged(object? sender, FocusEventArgs e)
	{
		ViewHelpers.OutlineParentOnFocus(sender, e);
		if (e.IsFocused)
		{
			ErrorLabel.IsVisible = false;
			PasswordErrorLabel.IsVisible = false;
		}
	}
}
