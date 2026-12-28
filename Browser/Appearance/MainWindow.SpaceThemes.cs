namespace Lemnis;

// Each Space keeps its own theme (preset, colours, gradient dots, angle, text colour).
// The theme boxes and ApplyTheme() still work on the global _settings fields, so nothing else had to change:
//  - ApplyTheme() first copies those fields into the active Space (StoreThemeInCurrentSpace), so every edit is saved for that Space only.
//  - Switching Space (SwitchSpaceAsync) copies that Space's saved theme back into _settings (LoadSpaceTheme) before ApplyTheme() paints it.
//  - A Space with no saved theme yet starts from the theme currently in use; after that it changes on its own.
public partial class MainWindow
{
    private void StoreThemeInCurrentSpace()
    {
        if (_current == null) return;
        _current.Theme = new SpaceTheme
        {
            ThemePreset = _settings.ThemePreset,
            PrimaryColor = _settings.PrimaryColor,
            SecondaryColor = _settings.SecondaryColor,
            AccentColor = _settings.AccentColor,
            TextColor = _settings.TextColor,
            UseGradient = _settings.UseGradient,
            GradientStops = new List<string>(_settings.GradientStops ?? new List<string>()),
            GradientAngle = _settings.GradientAngle,
        };
    }

    private void LoadSpaceTheme(SpaceInfo space)
    {
        var t = space.Theme;
        if (t == null) { StoreThemeInCurrentSpace(); return; }   // first time for this Space: keep the theme in use now, saved as its own
        _settings.ThemePreset = t.ThemePreset;
        _settings.PrimaryColor = t.PrimaryColor;
        _settings.SecondaryColor = t.SecondaryColor;
        _settings.AccentColor = t.AccentColor;
        _settings.TextColor = t.TextColor ?? "";
        _settings.UseGradient = t.UseGradient;
        _settings.GradientStops = new List<string>(t.GradientStops ?? new List<string>());
        _settings.GradientAngle = t.GradientAngle;
        LoadSettingsToUi();   // theme boxes, preset list, gradient angle show this Space's values
        foreach (var refresh in _gradientEditorRefreshers.ToArray()) refresh();   // colour dots
    }
}
