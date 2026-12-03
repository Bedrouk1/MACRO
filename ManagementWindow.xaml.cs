using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using BedroukMacroController.Services;

namespace BedroukMacroController;

public partial class ManagementWindow : Window
{
    private readonly AppDataService _data;
    private readonly Func<MacroProfile> _getCurrentProfile;
    private readonly Action<AppSettings> _applySettings;
    private readonly Action<MacroProfile> _applyProfile;
    private readonly Func<bool> _canApplyProfile;
    private AppSettings _settings;
    private List<MacroProfile> _profiles;

    public ManagementWindow(
        AppDataService data,
        AppSettings settings,
        Func<MacroProfile> getCurrentProfile,
        Action<AppSettings> applySettings,
        Action<MacroProfile> applyProfile,
        Func<bool> canApplyProfile,
        Window owner)
    {
        InitializeComponent();
        Owner = owner;
        _data = data;
        _settings = CopySettings(settings);
        _getCurrentProfile = getCurrentProfile;
        _applySettings = applySettings;
        _applyProfile = applyProfile;
        _canApplyProfile = canApplyProfile;
        _profiles = _data.LoadProfiles();

        PopulateSettings();
        RefreshProfiles();
        RefreshActivity();

        SaveSettingsButton.Click += SaveSettings_Click;
        ResetSettingsButton.Click += ResetSettings_Click;
        CreateProfileButton.Click += CreateProfile_Click;
        ApplyProfileButton.Click += ApplyProfile_Click;
        UpdateProfileButton.Click += UpdateProfile_Click;
        RenameProfileButton.Click += RenameProfile_Click;
        DuplicateProfileButton.Click += DuplicateProfile_Click;
        DeleteProfileButton.Click += DeleteProfile_Click;
        ImportProfileButton.Click += ImportProfile_Click;
        ExportProfileButton.Click += ExportProfile_Click;
        RefreshActivityButton.Click += (_, _) => RefreshActivity();
        ExportActivityButton.Click += ExportActivity_Click;
        ClearActivityButton.Click += ClearActivity_Click;
        ProfilesList.SelectionChanged += (_, _) => UpdateProfileSummary();
        ActivitySearchBox.TextChanged += (_, _) => RefreshActivity();
        ActivityCategoryCombo.SelectionChanged += (_, _) => RefreshActivity();

        PopulateActivityCategories();
        LocalizationService.Apply(this, string.Equals(_settings.Language, "Persian", StringComparison.OrdinalIgnoreCase));
        ApplyWorkspaceTheme();
    }

    public void SelectTab(int index)
    {
        if (index >= 0 && index < WorkspaceTabs.Items.Count)
            WorkspaceTabs.SelectedIndex = index;
    }

    private void PopulateSettings()
    {
        bool isPersian = _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase);
        ThemeCombo.ItemsSource = new[]
        {
            Option("Midnight", isPersian ? "نیمه‌شب" : "Midnight"),
            Option("Obsidian", isPersian ? "ابسیدین" : "Obsidian")
        };
        AccentCombo.ItemsSource = new[]
        {
            Option("Violet", isPersian ? "بنفش" : "Violet"), Option("Cyan", isPersian ? "فیروزه‌ای" : "Cyan"),
            Option("Emerald", isPersian ? "زمردی" : "Emerald"), Option("Rose", isPersian ? "صورتی" : "Rose")
        };
        LanguageCombo.ItemsSource = new[]
        {
            Option("English", isPersian ? "انگلیسی" : "English"), Option("Persian", isPersian ? "فارسی" : "Persian")
        };
        ThemeCombo.SelectedValuePath = AccentCombo.SelectedValuePath = LanguageCombo.SelectedValuePath = "Tag";
        string[] keys = Enumerable.Range(1, 12).Select(i => $"F{i}").ToArray();
        ClickHotkeyCombo.ItemsSource = keys;
        HoldHotkeyCombo.ItemsSource = keys;
        StopHotkeyCombo.ItemsSource = keys;
        FarmHotkeyCombo.ItemsSource = keys;

        ThemeCombo.SelectedValue = _settings.Theme;
        AccentCombo.SelectedValue = _settings.Accent;
        LanguageCombo.SelectedValue = _settings.Language;
        ClickHotkeyCombo.SelectedItem = _settings.ClickHotkey;
        HoldHotkeyCombo.SelectedItem = _settings.HoldHotkey;
        StopHotkeyCombo.SelectedItem = _settings.EmergencyHotkey;
        FarmHotkeyCombo.SelectedItem = _settings.FarmHotkey;
    }

    private static ComboBoxItem Option(string value, string display) => new() { Tag = value, Content = display };

    private void ApplyWorkspaceTheme()
    {
        Background = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(
            _settings.Theme == "Obsidian" ? "#07080B" : "#090B15"));
    }

    private void PopulateActivityCategories()
    {
        bool isPersian = _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase);
        ActivityCategoryCombo.ItemsSource = new[]
        {
            Option("All categories", isPersian ? "همه دسته‌ها" : "All categories"),
            Option("Info", isPersian ? "اطلاعات" : "Info"),
            Option("Warning", isPersian ? "هشدار" : "Warning"),
            Option("Error", isPersian ? "خطا" : "Error")
        };
        ActivityCategoryCombo.SelectedValuePath = "Tag";
        ActivityCategoryCombo.SelectedValue = "All categories";
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        var hotkeys = new[]
        {
            ClickHotkeyCombo.SelectedItem?.ToString(), HoldHotkeyCombo.SelectedItem?.ToString(),
            StopHotkeyCombo.SelectedItem?.ToString(), FarmHotkeyCombo.SelectedItem?.ToString()
        };
        if (hotkeys.Any(string.IsNullOrWhiteSpace) || hotkeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != hotkeys.Length)
        {
            MessageBox.Show(this, "Choose four different function keys. Duplicate shortcuts are not allowed.", "Shortcut conflict", MessageBoxButton.OK, MessageBoxImage.Warning);
            WorkspaceTabs.SelectedIndex = 0;
            return;
        }

        _settings.Theme = ThemeCombo.SelectedValue?.ToString() ?? "Midnight";
        _settings.Accent = AccentCombo.SelectedValue?.ToString() ?? "Violet";
        _settings.Language = LanguageCombo.SelectedValue?.ToString() ?? "English";
        _settings.ClickHotkey = hotkeys[0]!;
        _settings.HoldHotkey = hotkeys[1]!;
        _settings.EmergencyHotkey = hotkeys[2]!;
        _settings.FarmHotkey = hotkeys[3]!;

        try
        {
            _data.SaveSettings(_settings);
            _data.AppendActivity("Appearance and global shortcut settings were updated.", "Info");
            _applySettings(CopySettings(_settings));
            LocalizationService.Apply(this, _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase));
            PopulateSettings();
            PopulateActivityCategories();
            ApplyWorkspaceTheme();
            WorkspaceStatus.Text = LocalizationService.Translate("Settings saved successfully.", _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Settings could not be saved.\n\n" + ex.Message, "Save error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Restore appearance and shortcuts to their defaults?", "Restore defaults", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _settings = new AppSettings { ActiveProfileName = _settings.ActiveProfileName };
        PopulateSettings();
        SaveSettings_Click(sender, e);
    }

    private void RefreshProfiles(string? selectName = null)
    {
        ProfilesList.ItemsSource = null;
        ProfilesList.ItemsSource = _profiles;
        MacroProfile? target = _profiles.FirstOrDefault(p => string.Equals(p.Name, selectName, StringComparison.OrdinalIgnoreCase));
        ProfilesList.SelectedItem = target ?? _profiles.FirstOrDefault();
        UpdateProfileSummary();
    }

    private MacroProfile? SelectedProfile => ProfilesList.SelectedItem as MacroProfile;
    private bool IsPersian => _settings.Language.Equals("Persian", StringComparison.OrdinalIgnoreCase);
    private string Tr(string text) => LocalizationService.Translate(text, IsPersian);

    private void UpdateProfileSummary()
    {
        if (SelectedProfile is not { } profile)
        {
            ProfileSummary.Text = Tr("No profile selected.");
            return;
        }
        ProfileNameBox.Text = profile.Name;
        ProfileSummary.Text = IsPersian
            ? $"کلیک‌گر: فاصله {profile.ClickIntervalMs} میلی‌ثانیه / فشردن {profile.ClickDurationMs} میلی‌ثانیه · {Tr(profile.MouseButton)}\n" +
              $"کلید نگه‌داشتن: {profile.HoldKey} · فارم: {profile.FarmForwardKey} + {profile.FarmLeftKey}/{profile.FarmRightKey}\n" +
              $"حرکت کناری: {Tr(profile.FarmSideSweep ? "On" : "Off")} · زمان حرکت: {profile.FarmSweepMs} میلی‌ثانیه"
            : $"Clicker: {profile.ClickIntervalMs} ms interval / {profile.ClickDurationMs} ms press · {profile.MouseButton}\n" +
              $"Hold key: {profile.HoldKey} · Farm: {profile.FarmForwardKey} + {profile.FarmLeftKey}/{profile.FarmRightKey}\n" +
              $"Side sweep: {(profile.FarmSideSweep ? "On" : "Off")} · Sweep time: {profile.FarmSweepMs} ms";
    }

    private void CreateProfile_Click(object sender, RoutedEventArgs e)
    {
        string name = ProfileNameBox.Text.Trim();
        if (!ValidateNewName(name)) return;
        MacroProfile created = _getCurrentProfile().Copy(name);
        try { ValidateImportedProfile(created); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Invalid profile values", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        _profiles.Add(created);
        SaveProfilesAndRefresh(name);
    }

    private void ApplyProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } selected) return;
        try { ValidateImportedProfile(selected); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "The selected profile contains invalid values and cannot be applied.\n\n" + ex.Message,
                "Invalid profile", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!_canApplyProfile())
        {
            MessageBox.Show(this, "Stop all active macros and release held inputs before switching profiles.", "Macro is active", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _settings.ActiveProfileName = selected.Name;
        _data.SaveSettings(_settings);
        _applyProfile(selected.Copy());
        WorkspaceStatus.Text = IsPersian ? $"پروفایل «{selected.Name}» اعمال شد." : $"Profile '{selected.Name}' applied.";
    }

    private void UpdateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } selected) return;
        if (MessageBox.Show(this, $"Replace the saved settings in '{selected.Name}' with the current dashboard settings?", "Update profile", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        string name = selected.Name;
        MacroProfile updated = _getCurrentProfile().Copy(name);
        try { ValidateImportedProfile(updated); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Invalid profile values", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        int index = _profiles.IndexOf(selected);
        _profiles[index] = updated;
        SaveProfilesAndRefresh(name);
    }

    private void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } selected) return;
        string name = ProfileNameBox.Text.Trim();
        if (!AppDataService.IsValidProfileName(name))
        {
            MessageBox.Show(this, "Use a name of 1–32 characters without invalid filename characters.", "Invalid profile name", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_profiles.Any(p => !ReferenceEquals(p, selected) && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "A profile with that name already exists.", "Duplicate name", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string oldName = selected.Name;
        string oldActiveName = _settings.ActiveProfileName;
        bool wasActive = oldActiveName.Equals(oldName, StringComparison.OrdinalIgnoreCase);
        selected.Name = name;
        if (wasActive) _settings.ActiveProfileName = name;
        try
        {
            _data.SaveProfiles(_profiles);
            if (wasActive) _data.SaveSettings(_settings);
            _data.AppendActivity($"Profile '{oldName}' renamed to '{name}'.", "Info");
            RefreshProfiles(name);
            WorkspaceStatus.Text = IsPersian ? "نام پروفایل تغییر کرد و ذخیره شد." : "Profile renamed and saved.";
        }
        catch (Exception ex)
        {
            selected.Name = oldName;
            _settings.ActiveProfileName = oldActiveName;
            try
            {
                _data.SaveProfiles(_profiles);
                if (wasActive) _data.SaveSettings(_settings);
            }
            catch { /* Preserve the original error; the next app launch will sanitize the data. */ }
            RefreshProfiles(oldName);
            MessageBox.Show(this, "The profile could not be renamed. The previous name was restored where possible.\n\n" + ex.Message,
                "Rename error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DuplicateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } selected) return;
        string name = ProfileNameBox.Text.Trim();
        if (!ValidateNewName(name)) return;
        _profiles.Add(selected.Copy(name));
        SaveProfilesAndRefresh(name);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } selected) return;
        if (_profiles.Count <= 1)
        {
            MessageBox.Show(this, "At least one profile must remain.", "Cannot delete", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        bool wasActive = _settings.ActiveProfileName.Equals(selected.Name, StringComparison.OrdinalIgnoreCase);
        if (wasActive && !_canApplyProfile())
        {
            MessageBox.Show(this, "Stop all active macros and release held inputs before deleting the active profile.", "Macro is active", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (MessageBox.Show(this, $"Delete profile '{selected.Name}'? This cannot be undone.", "Delete profile", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        int removedIndex = _profiles.IndexOf(selected);
        string previousActive = _settings.ActiveProfileName;
        _profiles.Remove(selected);
        if (wasActive) _settings.ActiveProfileName = _profiles[0].Name;
        try
        {
            _data.SaveProfiles(_profiles);
            if (wasActive) _data.SaveSettings(_settings);
            if (wasActive) _applyProfile(_profiles[0].Copy());
            _data.AppendActivity($"Profile '{selected.Name}' deleted.", "Warning");
            RefreshProfiles(_settings.ActiveProfileName);
            WorkspaceStatus.Text = IsPersian ? "پروفایل حذف شد." : "Profile deleted.";
        }
        catch (Exception ex)
        {
            _profiles.Insert(Math.Clamp(removedIndex, 0, _profiles.Count), selected);
            _settings.ActiveProfileName = previousActive;
            try
            {
                _data.SaveProfiles(_profiles);
                if (wasActive) _data.SaveSettings(_settings);
            }
            catch { /* The original save error is more useful to the user. */ }
            RefreshProfiles(selected.Name);
            MessageBox.Show(this, "The profile could not be deleted. The previous state was restored where possible.\n\n" + ex.Message,
                "Delete error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "BEDROUK profile (*.json)|*.json|All files (*.*)|*.*", Title = "Import profile" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            MacroProfile? profile = JsonSerializer.Deserialize<MacroProfile>(File.ReadAllText(dialog.FileName));
            if (profile is null) throw new InvalidDataException("The selected file does not contain a profile.");
            string baseName = Path.GetFileNameWithoutExtension(profile.Name ?? string.Empty);
            if (!AppDataService.IsValidProfileName(baseName)) baseName = Path.GetFileNameWithoutExtension(dialog.FileName);
            if (!AppDataService.IsValidProfileName(baseName)) baseName = "Imported Profile";
            string name = MakeUniqueName(baseName);
            profile.Name = name;
            ValidateImportedProfile(profile);
            _profiles.Add(profile);
            SaveProfilesAndRefresh(name);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "The profile could not be imported.\n\n" + ex.Message, "Import error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } selected) return;
        var dialog = new SaveFileDialog
        {
            Filter = "BEDROUK profile (*.json)|*.json",
            FileName = selected.Name + ".json",
            Title = "Export profile"
        };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(selected, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { MessageBox.Show(this, "Export failed.\n\n" + ex.Message, "Export error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private bool ValidateNewName(string name)
    {
        if (!AppDataService.IsValidProfileName(name))
        {
            MessageBox.Show(this, "Enter a profile name from 1 to 32 characters.", "Invalid profile name", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (_profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "A profile with that name already exists.", "Duplicate name", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        return true;
    }

    private string MakeUniqueName(string baseName)
    {
        string candidate = baseName;
        int suffix = 2;
        while (_profiles.Any(p => p.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
        {
            string tail = " (" + suffix++ + ")";
            candidate = baseName[..Math.Min(baseName.Length, 32 - tail.Length)] + tail;
        }
        return candidate;
    }

    private static void ValidateImportedProfile(MacroProfile profile)
    {
        if (profile.ClickIntervalMs is < 10 or > 3_600_000 || profile.ClickDurationMs is < 1 or > 5000 ||
            profile.ClickDurationMs >= profile.ClickIntervalMs || profile.ClickStartDelaySeconds is < 0 or > 60 ||
            profile.ClickMaxCount is < 0 or > 1_000_000 || profile.FarmSweepMs is < 40 or > 3000 ||
            profile.FarmStartDelaySeconds is < 0 or > 60)
            throw new InvalidDataException("The imported profile contains values outside supported limits.");
        if (profile.MouseButton is not ("Left" or "Right" or "Middle"))
            throw new InvalidDataException("The profile has an unsupported mouse button.");
        if (!IsUsableMacroKey(profile.HoldKey) || !IsUsableMacroKey(profile.FarmForwardKey)
            || !IsUsableMacroKey(profile.FarmLeftKey) || !IsUsableMacroKey(profile.FarmRightKey))
            throw new InvalidDataException("The profile contains an unsupported or reserved keyboard binding.");
        if (profile.FarmForwardKey.Equals(profile.FarmLeftKey, StringComparison.OrdinalIgnoreCase)
            || profile.FarmForwardKey.Equals(profile.FarmRightKey, StringComparison.OrdinalIgnoreCase)
            || profile.FarmLeftKey.Equals(profile.FarmRightKey, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Farming movement keys must be three different keys.");
    }

    private static bool IsUsableMacroKey(string? value)
    {
        if (!Enum.TryParse(value, true, out Key key)) return false;
        if (key is Key.None or Key.LWin or Key.RWin or Key.Sleep
            or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift)
            return false;
        return key is not (>= Key.F1 and <= Key.F12);
    }

    private void SaveProfilesAndRefresh(string? selectedName)
    {
        List<MacroProfile> previous = _data.LoadProfiles();
        try
        {
            _data.SaveProfiles(_profiles);
            _data.AppendActivity("Profile collection updated.", "Info");
            RefreshProfiles(selectedName);
            WorkspaceStatus.Text = Tr("Profiles saved locally.");
        }
        catch (Exception ex)
        {
            _profiles = previous;
            RefreshProfiles(selectedName);
            MessageBox.Show(this, "Profiles could not be saved. The previous saved list was reloaded.\n\n" + ex.Message,
                "Save error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshActivity()
    {
        string search = ActivitySearchBox?.Text?.Trim() ?? string.Empty;
        string category = ActivityCategoryCombo?.SelectedValue?.ToString() ?? "All categories";
        var entries = _data.ReadActivity();
        if (!category.Equals("All categories", StringComparison.OrdinalIgnoreCase))
            entries = entries.Where(e => e.Category.Equals(category, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!string.IsNullOrWhiteSpace(search))
            entries = entries.Where(e => e.Message.Contains(search, StringComparison.OrdinalIgnoreCase)
                || e.Category.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        ActivityList.ItemsSource = null;
        ActivityList.ItemsSource = entries.Select(entry => entry.DisplayText).ToList();
    }

    private void ExportActivity_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Text file (*.txt)|*.txt", FileName = "BEDROUK-MacroStudio-Activity.txt", Title = "Export activity log" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _data.ExportActivity(dialog.FileName);
            WorkspaceStatus.Text = Tr("Activity log exported.");
        }
        catch (Exception ex) { MessageBox.Show(this, "Export failed.\n\n" + ex.Message, "Export error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void ClearActivity_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Permanently clear the local activity log?", "Clear activity", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        try
        {
            _data.ClearActivity();
            RefreshActivity();
            WorkspaceStatus.Text = Tr("Activity log cleared.");
        }
        catch (Exception ex) { MessageBox.Show(this, "The log could not be cleared.\n\n" + ex.Message, "Clear error", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static AppSettings CopySettings(AppSettings s) => new()
    {
        Theme = s.Theme, Accent = s.Accent, Language = s.Language,
        ClickHotkey = s.ClickHotkey, HoldHotkey = s.HoldHotkey,
        EmergencyHotkey = s.EmergencyHotkey, FarmHotkey = s.FarmHotkey,
        ActiveProfileName = s.ActiveProfileName
    };
}
