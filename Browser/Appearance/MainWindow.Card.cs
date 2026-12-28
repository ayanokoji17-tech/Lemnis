using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Lemnis;

// Membership card (like the one Arc hands out): your name, a member number and the date you joined, on a card that wears the
// browser's gradient. Lives in Settings > Card; the first start asks for the name (PromptForNameIfNeeded) and prints it on the card.
// Every card on screen is registered in _cards, so changing the theme (even with Settings open) repaints them all (RefreshMembershipCards).
internal sealed class MembershipCardControl : Border
{
    private const string InfinityPath = "M32,16 C26,6 6,2 6,16 C6,30 26,26 32,16 C38,6 58,2 58,16 C58,30 38,26 32,16 Z";

    private readonly TextBlock _brand;
    private readonly TextBlock _kind;
    private readonly TextBlock _name;
    private readonly TextBlock _since;
    private readonly TextBlock _number;
    private readonly System.Windows.Shapes.Path _mark;
    private readonly System.Windows.Shapes.Path _watermark;
    private readonly Border _sheen;
    private readonly RadialGradientBrush _sheenBrush;

    public MembershipCardControl(double width = 320)
    {
        Width = width;
        Height = Math.Round(width / 1.586);          // credit-card proportions
        CornerRadius = new CornerRadius(Math.Round(width * 0.055));
        BorderThickness = new Thickness(1);
        Background = Brushes.Transparent;
        SnapsToDevicePixels = true;
        Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 8, Direction = 270, Opacity = 0.26, Color = Colors.Black };

        double pad = Math.Round(width * 0.065);
        var root = new Grid();

        // big faint infinity sign in the background
        _watermark = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(InfinityPath),
            Stretch = Stretch.Uniform,
            StrokeThickness = 5,
            StrokeLineJoin = PenLineJoin.Round,
            Width = width * 0.60,
            Height = width * 0.30,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, width * 0.05, 0),
            Opacity = 0.11,
            IsHitTestVisible = false
        };
        root.Children.Add(_watermark);

        var content = new Grid { Margin = new Thickness(pad, pad * 0.85, pad, pad * 0.85) };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // top: sign + "Infinity" on the left, MEMBER on the right
        var top = new DockPanel { LastChildFill = false };
        _kind = new TextBlock { Text = "MEMBER", FontSize = 9.5, FontWeight = FontWeights.SemiBold, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_kind, Dock.Right);
        top.Children.Add(_kind);
        var brandRow = new StackPanel { Orientation = Orientation.Horizontal };
        _mark = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(InfinityPath),
            Stretch = Stretch.Uniform,
            Width = 34,
            Height = 17,
            StrokeThickness = 3,
            StrokeLineJoin = PenLineJoin.Round,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _brand = new TextBlock { Text = "Lemnis", FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        brandRow.Children.Add(_mark);
        brandRow.Children.Add(_brand);
        top.Children.Add(brandRow);
        Grid.SetRow(top, 0);
        content.Children.Add(top);

        // bottom: name, then joined date and number
        var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        _name = new TextBlock
        {
            FontSize = Math.Round(width * 0.068),
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 6)
        };
        var meta = new Grid();
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        meta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _since = new TextBlock { FontSize = 10.5, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center };
        _number = new TextBlock { FontSize = 10.5, Opacity = 0.8, FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_number, 1);
        meta.Children.Add(_since);
        meta.Children.Add(_number);
        bottom.Children.Add(_name);
        bottom.Children.Add(meta);
        Grid.SetRow(bottom, 2);
        content.Children.Add(bottom);
        root.Children.Add(content);

        // soft highlight that follows the pointer
        _sheenBrush = new RadialGradientBrush { RadiusX = 0.75, RadiusY = 0.75 };
        _sheenBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF), 0.0));
        _sheenBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1.0));
        _sheen = new Border { Background = _sheenBrush, CornerRadius = CornerRadius, IsHitTestVisible = false, Opacity = 0 };
        root.Children.Add(_sheen);
        Child = root;

        MouseMove += (_, e) =>
        {
            if (ActualWidth < 1 || ActualHeight < 1) return;
            var p = e.GetPosition(this);
            var c = new Point(Math.Clamp(p.X / ActualWidth, 0.0, 1.0), Math.Clamp(p.Y / ActualHeight, 0.0, 1.0));
            _sheenBrush.Center = c;
            _sheenBrush.GradientOrigin = c;
            _sheen.Opacity = 1;
        };
        MouseLeave += (_, _) => _sheen.Opacity = 0;
    }

    public void Apply(string name, string number, DateTime since, Color a, Color b, double angle)
    {
        var mid = Color.FromRgb((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));
        bool lightCard = (0.2126 * mid.R + 0.7152 * mid.G + 0.0722 * mid.B) / 255.0 > 0.55;
        var ink = lightCard ? Color.FromRgb(0x14, 0x14, 0x16) : Colors.White;
        var inkBrush = new SolidColorBrush(ink);

        Background = new LinearGradientBrush(a, b, angle);
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, ink.R, ink.G, ink.B));
        foreach (var tb in new[] { _brand, _kind, _name, _since, _number }) tb.Foreground = inkBrush;
        _mark.Stroke = inkBrush;
        _watermark.Stroke = inkBrush;

        string shown = name.Trim();
        _name.Text = shown.Length == 0 ? "Your name" : shown;
        _name.Opacity = shown.Length == 0 ? 0.45 : 1.0;
        _since.Text = "Member since " + (since == DateTime.MinValue ? DateTime.Now : since).ToString("MMM yyyy", CultureInfo.InvariantCulture);
        _number.Text = "No. " + number;
    }
}

public partial class MainWindow
{
    private readonly List<MembershipCardControl> _cards = new();
    private MembershipCardControl? _nameCard;
    private Border? _nameOverlay;
    private TextBox? _nameBox;
    private readonly List<TextBlock> _nameTexts = new();
    private Button? _nameSkipBtn;
    private TextBox? _cardNameBox;
    private TextBlock? _cardSinceText;
    private TextBlock? _cardNumberText;

    // The card's colours follow the browser: theme gradient when one is on, otherwise a soft teal (light) or charcoal-to-teal (dark).
    private (Color Start, Color End, double Angle) CardGradient()
    {
        var (start, end, angle, dark) = BrowserGradientColors();
        if (_settings.UseGradient) return (start, end, angle);
        if (dark) return (start, end, 135);
        return (Color.FromRgb(0xDD, 0xF1, 0xF7), Color.FromRgb(0x7F, 0xC3, 0xDA), 135);
    }

    // Member number and join date are created once, the first time they are needed, and then kept.
    private void EnsureCardIdentity()
    {
        bool changed = false;
        if (string.IsNullOrEmpty(_settings.CardNumber))
        {
            _settings.CardNumber = Random.Shared.Next(1000, 1000000).ToString("D6", CultureInfo.InvariantCulture);
            changed = true;
        }
        if (_settings.CardSince == DateTime.MinValue)
        {
            _settings.CardSince = DateTime.Now;
            changed = true;
        }
        if (changed) QueueSave();
    }

    private void ApplyCard(MembershipCardControl card, string name)
    {
        var (a, b, angle) = CardGradient();
        card.Apply(name, _settings.CardNumber, _settings.CardSince, a, b, angle);
    }

    private MembershipCardControl NewMembershipCard(double width)
    {
        EnsureCardIdentity();
        var card = new MembershipCardControl(width);
        _cards.Add(card);
        ApplyCard(card, _settings.CardName);
        return card;
    }

    /// <summary>Repaints every card (theme change, new name). Called at the end of ApplyTheme.</summary>
    private void RefreshMembershipCards()
    {
        EnsureCardIdentity();
        foreach (var card in _cards)
        {
            bool isPrompt = ReferenceEquals(card, _nameCard) && _nameBox != null;
            ApplyCard(card, isPrompt ? _nameBox!.Text : _settings.CardName);
        }
        if (_cardNameBox != null && !_cardNameBox.IsKeyboardFocusWithin && _cardNameBox.Text != _settings.CardName)
            _cardNameBox.Text = _settings.CardName;   // TextChanged handler writes the same value back: harmless
        if (_cardSinceText != null) _cardSinceText.Text = _settings.CardSince.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        if (_cardNumberText != null) _cardNumberText.Text = "No. " + _settings.CardNumber;
    }

    // ---------------------------------------------------------------- Settings > Card

    private void AddCardSettingsRows()
    {
        var preview = NewMembershipCard(300);
        preview.HorizontalAlignment = HorizontalAlignment.Center;
        preview.Margin = new Thickness(0, 6, 0, 18);   // room for the card's shadow
        var previewHost = new Grid();
        previewHost.Children.Add(preview);
        AddRow("Card", "card", "Your card", "\uE77B", "\uE77B",
            "Membership card", "Your name, member number and the day you joined. Move the pointer over it.",
            previewHost, wide: true, extraWords: "card membership member id profile name");

        _cardNameBox = new TextBox { MaxLength = 28, Text = _settings.CardName };
        _cardNameBox.TextChanged += (_, _) =>
        {
            _settings.CardName = _cardNameBox.Text;
            _settings.CardNameAsked = true;
            RefreshMembershipCards();
            QueueSave();
        };
        AddRow("Card", "card", "Your card", "\uE77B", "\uE70F",
            "Name on the card", "Printed on your card. It is only stored on this computer.",
            _cardNameBox, extraWords: "card name your name member");

        _cardSinceText = new TextBlock { FontSize = 12.5, Text = _settings.CardSince.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) };
        AddRow("Card", "card", "Your card", "\uE77B", "\uE787",
            "Member since", "The day this card was issued.",
            _cardSinceText, extraWords: "card joined date since");

        _cardNumberText = new TextBlock { FontSize = 12.5, FontFamily = new FontFamily("Consolas"), Text = "No. " + _settings.CardNumber };
        AddRow("Card", "card", "Your card", "\uE77B", "\uE8EC",
            "Member number", "Yours alone; it never changes.",
            _cardNumberText, extraWords: "card number member id");
    }

    // ---------------------------------------------------------------- first start: "What should we call you?"

    /// <summary>Asks for the name once (first start, or after an update that added the card). Closing it with Esc counts as "not now".</summary>
    private void PromptForNameIfNeeded()
    {
        EnsureCardIdentity();
        if (_settings.CardNameAsked || !string.IsNullOrWhiteSpace(_settings.CardName)) return;
        if (!BuildNamePrompt()) return;

        _settings.CardNameAsked = true;   // asked: never nag again, Settings > Card stays available
        QueueSave();

        var (gs, ge, angle, _) = BrowserGradientColors();
        _nameOverlay!.Background = new LinearGradientBrush(gs, ge, angle);
        var ink = new SolidColorBrush(Luma(BlendColor(gs, ge, 0.5)) > 0.55 ? Color.FromRgb(0x14, 0x14, 0x16) : Colors.White);
        foreach (var tb in _nameTexts) tb.Foreground = ink;
        if (_nameSkipBtn != null) _nameSkipBtn.Foreground = ink;

        _nameBox!.Text = "";
        RefreshMembershipCards();
        ShowOverlay(_nameOverlay);
        FocusLater(_nameBox);
    }

    private bool BuildNamePrompt()
    {
        if (_nameOverlay != null) return true;
        if (SettingsOverlay.Parent is not Panel host) return false;

        var overlay = new Border
        {
            Visibility = Visibility.Collapsed,
            Padding = new Thickness(24),
            RenderTransform = new TranslateTransform()
        };
        _nameOverlay = overlay;

        var stack = new StackPanel { Width = 340, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        var hello = new TextBlock { Text = "Welcome to Lemnis", FontSize = 13, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 16) };
        _nameCard = new MembershipCardControl(300) { HorizontalAlignment = HorizontalAlignment.Center };
        _cards.Add(_nameCard);
        var title = new TextBlock { Text = "What should we call you?", FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 26, 0, 4) };
        var sub = new TextBlock
        {
            Text = "Your name goes on your membership card. You can change it any time in Settings > Card.",
            FontSize = 12,
            Opacity = 0.75,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 14)
        };
        _nameTexts.AddRange(new[] { hello, title, sub });

        _nameBox = new TextBox
        {
            MaxLength = 28,
            FontSize = 14,
            Padding = new Thickness(12, 8, 12, 8),
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)),
            Foreground = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16)),
            CaretBrush = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0))
        };
        _nameBox.TextChanged += (_, _) => { if (_nameCard != null) ApplyCard(_nameCard, _nameBox.Text); };
        _nameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; FinishNamePrompt(true); }
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        var go = new Button { Content = "Continue", Style = (Style)FindResource("PrimaryPillButton"), Margin = new Thickness(2) };
        go.Click += (_, _) => FinishNamePrompt(true);
        var skip = new Button { Content = "Not now", Style = (Style)FindResource("ToolButton"), Background = Brushes.Transparent };
        skip.Click += (_, _) => FinishNamePrompt(false);
        _nameSkipBtn = skip;
        buttons.Children.Add(go);
        buttons.Children.Add(skip);

        stack.Children.Add(hello);
        stack.Children.Add(_nameCard);
        stack.Children.Add(title);
        stack.Children.Add(sub);
        stack.Children.Add(_nameBox);
        stack.Children.Add(buttons);
        overlay.Child = stack;
        host.Children.Add(overlay);

        // however it is closed (buttons, Esc), a blank tab gets its start page back instead of an empty page
        overlay.IsVisibleChanged += (_, _) =>
        {
            if (overlay.Visibility == Visibility.Visible) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (overlay.Visibility != Visibility.Visible && !AnyOverlayOpen() && _active != null && string.IsNullOrEmpty(_active.Url))
                    ShowStartPage();
            }));
        };
        return true;
    }

    private void FinishNamePrompt(bool save)
    {
        string name = _nameBox?.Text.Trim() ?? "";
        if (save && name.Length > 0)
        {
            _settings.CardName = name;
            _settings.CardNameAsked = true;
            RefreshMembershipCards();
            QueueSave();
            ShowToast($"Welcome, {name}");
        }
        CloseOverlays();
    }
}
