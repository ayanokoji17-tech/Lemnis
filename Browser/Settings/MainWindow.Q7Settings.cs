namespace Lemnis;

// Settings rows of queue 7 (0.14.98 - 0.14.110), kept together: text-only mode, screenshot editor, tab archive, download scan,
// copied-links history and Windows Hello. Chained from AddMoreSettingsRowsLater27 (declared in MainWindow.ErrorPage.cs).
public partial class MainWindow
{
    private static readonly string[] ArchiveChoices = { "Off", "After 1 hour", "After 4 hours", "After 12 hours", "After 1 day", "After 3 days" };
    private static readonly int[] ArchiveHoursMap = { 0, 1, 4, 12, 24, 72 };

    partial void AddMoreSettingsRowsLater27()
    {
        AddRow("Tabs", "textonly", "Text-only mode", "\uE8B9", "\uE8B9",
            "Text-only mode", "Do not load images on any site (saves data and memory). Reload pages after changing. Per-site rule: page menu > Site settings",
            SettingCheck(_settings.BlockImages, v => _settings.BlockImages = v),
            extraWords: "text only images block pictures data saver low memory slow connection");
        AddRow("Tabs", "archive", "Archive tabs", "\uE7B8", "\uE7B8",
            "Archive tabs not used for", "Unused tabs are closed and filed under page menu > Archived tabs. Never the active tab, pinned sites or tabs playing sound",
            SettingCombo(ArchiveChoices, ArchiveChoices[Math.Max(0, Array.IndexOf(ArchiveHoursMap, _settings.ArchiveHours))],
                v => _settings.ArchiveHours = ArchiveHoursMap[Math.Max(0, Array.IndexOf(ArchiveChoices, v))]),
            extraWords: "archive tabs auto close unused old inactive clean");
        AddRow("Tabs", "shotedit", "Screenshots", "\uE722", "\uE722",
            "Edit screenshots after capture", "The toast after a screenshot offers Edit (draw, highlight, pixelate, crop) instead of Save",
            SettingCheck(_settings.EditShots, v => _settings.EditShots = v),
            extraWords: "screenshot editor annotate draw crop blur pixelate");
        AddRow("Privacy", "scan", "Downloads", "\uE72E", "\uE72E",
            "Scan downloads with Windows Security", "Checks each finished download with Microsoft Defender and warns about program and script files",
            SettingCheck(_settings.ScanDownloads, v => _settings.ScanDownloads = v),
            extraWords: "download protection scan virus malware defender antivirus safe");
        AddRow("Privacy", "clips", "Copied links", "\uE8C8", "\uE8C8",
            "Remember links I copy", "Keeps the web addresses you copy in a list in memory only (page menu > Copied links). Never saved to disk",
            SettingCheck(_settings.LinkClipboard, v => { _settings.LinkClipboard = v; UpdateClipboardListener(); }),
            extraWords: "clipboard history copied links urls remember");
        AddMoreSettingsRowsLater28();
    }

    partial void AddMoreSettingsRowsLater28();
}
