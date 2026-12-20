using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PoE2PriceTool.Filters;

namespace PoE2PriceTool.App.Filter;

/// <summary>
/// The sounds beside the game's sixteen: its own voice, FilterBlade's nine, his files, and the voices FilterBlade offers. Dillon 12-17 06:53 UTC: "There's a
/// bunch of default sounds too that it should be in filter Blake. Can we take those so that we have them?" The voices on the left, what each says on the
/// right: the triangle plays one, a click on its name takes it.
/// </summary>
public sealed class SoundPick : Border
{
    /// <summary>A sound by the game's number, or by its file in the filter folder.</summary>
    public sealed record Sound(string Name, int? Number, string? File);
    sealed record Voice(string Name, IReadOnlyList<Sound> Sounds, string Note);

    const string His = "Your own files";
    readonly List<Voice> _voices;
    readonly StackPanel _left = new(), _right = new();
    readonly ScrollViewer _scroll;
    readonly TextBlock _note;
    readonly (int? Number, string? File) _now;
    string _voice;

    /// <summary>He wants to hear one, or takes one.</summary>
    public event Action<Sound>? Hear;
    public event Action<Sound>? Take;

    public SoundPick(int? number, string? file, IReadOnlyList<string> own)
    {
        (Background, BorderBrush) = (Res<Brush>("Surface"), Res<Brush>("OutlineStrong"));
        (BorderThickness, CornerRadius, Padding) = (new Thickness(1), new CornerRadius(18), new Thickness(10, 10, 6, 10));
        (Width, Height) = (470, 400);
        _now = (number, file);
        _voices = [new("The game's voice", FilterStyles.Voices.Select(v => new Sound(v.Says, v.Number, null)).ToList(), "")];
        foreach (var (voice, files) in FilterSounds.Voices)
        {
            var sounds = files.Select(f => new Sound(f.Name, null, f.File)).ToList();
            _voices.Add(new(voice, sounds, voice == FilterSounds.Own ? "FilterBlade's own nine. They come with the app." : "Fetched from FilterBlade the first time you play or take one."));
            if (voice == FilterSounds.Own)
                _voices.Add(new(His, own.Where(f => FilterSounds.Of(f) == null).Select(f => new Sound(System.IO.Path.GetFileNameWithoutExtension(f), null, f)).ToList(), "The .mp3, .wav and .ogg files in your filter folder."));
        }
        _voice = (_voices.FirstOrDefault(v => v.Sounds.Any(IsNow)) ?? _voices[file != null ? 2 : number > FilterStyles.Sounds ? 0 : 1]).Name;

        _scroll = new ScrollViewer { Content = _right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) };
        _note = new TextBlock { Style = Res<Style>("SmallText"), FontWeight = FontWeights.Normal, Foreground = Res<Brush>("OnSurfaceFaint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 8, 6, 0) };
        var right = new DockPanel { Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(_note, Dock.Bottom);
        right.Children.Add(_note);
        right.Children.Add(_scroll);
        var left = new ScrollViewer { Content = _left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Width = 156 };
        DockPanel.SetDock(left, Dock.Left);
        Child = new DockPanel { Children = { left, right } };
        Show();
    }

    static T Res<T>(string key) => (T)Application.Current.FindResource(key);
    bool IsNow(Sound s) => s.File != null ? s.File.Equals(_now.File, StringComparison.OrdinalIgnoreCase) : _now.File == null && s.Number == _now.Number;

    /// <summary>Shows another voice's sounds, as a click on its name does.</summary>
    public void Open(string voice)
    {
        _voice = voice;
        _scroll.ScrollToTop();
        Show();
    }

    void Show()
    {
        _left.Children.Clear();
        foreach (var v in _voices)
        {
            var line = Line(v.Name, v.Name == _voice, () => Open(v.Name));
            // The app's and the game's own first, his files, then the voices, a little apart.
            if (v.Name == _voices[3].Name) line.Margin = new Thickness(0, 10, 0, 1);
            _left.Children.Add(line);
        }
        var voice = _voices.First(v => v.Name == _voice);
        _right.Children.Clear();
        foreach (var s in voice.Sounds)
        {
            var d = new DockPanel();
            var play = new Button { Style = Res<Style>("IconButton"), Content = "\uE768", Width = 28, Height = 28, FontSize = 10, Margin = new Thickness(0, 0, 4, 0), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, ToolTip = "Hear it", VerticalAlignment = VerticalAlignment.Center };
            play.Click += (_, _) => Hear?.Invoke(s);
            d.Children.Add(play);
            d.Children.Add(Line(s.Name, IsNow(s), () => Take?.Invoke(s)));
            _right.Children.Add(d);
        }
        if (voice.Sounds.Count == 0) _right.Children.Add(new TextBlock { Text = "None yet. Put a sound file in your filter folder and it shows here.", Style = Res<Style>("MutedText"), Margin = new Thickness(10, 6, 10, 0) });
        (_note.Text, _note.Visibility) = (voice.Note, voice.Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed);
    }

    static Button Line(string text, bool picked, Action click)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis }, HorizontalContentAlignment = HorizontalAlignment.Left, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(11, 5, 11, 6), Margin = new Thickness(0, 0, 0, 1),
            FontSize = 12.5, FontWeight = picked ? FontWeights.SemiBold : FontWeights.Normal, Background = picked ? Res<Brush>("PickedFill") : Brushes.Transparent, BorderBrush = Brushes.Transparent,
        };
        b.Click += (_, _) => click();
        return b;
    }
}
