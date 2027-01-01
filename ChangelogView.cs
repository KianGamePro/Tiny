using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.RegularExpressions;

namespace Tiny;

/// <summary>Turns release notes (Markdown, from the GitHub release) into readable, scrollable text for a dialog.</summary>
internal static partial class ChangelogView
{
    public static FrameworkElement Build(string markdown)
    {
        var panel = new StackPanel { Spacing = 3, Width = 440 };
        if (string.IsNullOrWhiteSpace(markdown))
        {
            panel.Children.Add(Text("No release notes were provided for this version.", null, 0));
            return Wrap(panel);
        }

        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0) { panel.Children.Add(new Border { Height = 4 }); continue; }
            if (line.StartsWith("---", StringComparison.Ordinal) || line.StartsWith("<!--", StringComparison.Ordinal)) continue;

            var indent = line.Length - line.TrimStart().Length;
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("#### ") || trimmed.StartsWith("### "))
                panel.Children.Add(Text(Clean(trimmed.TrimStart('#', ' ')), "BodyStrongTextBlockStyle", 0, topGap: 6));
            else if (trimmed.StartsWith("## "))
                panel.Children.Add(Text(Clean(trimmed.TrimStart('#', ' ')), "SubtitleTextBlockStyle", 0, topGap: 4));
            else if (trimmed.StartsWith("# "))
                panel.Children.Add(Text(Clean(trimmed.TrimStart('#', ' ')), "SubtitleTextBlockStyle", 0));
            else if (trimmed.StartsWith("- ") || trimmed.StartsWith("* "))
                panel.Children.Add(Text("\u2022  " + Clean(trimmed[2..]), null, 4 + indent * 6));
            else
                panel.Children.Add(Text(Clean(trimmed), null, 0));
        }
        return Wrap(panel);
    }

    static FrameworkElement Wrap(FrameworkElement content) => new ScrollViewer
    {
        Content = content,
        MaxHeight = 340,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    static TextBlock Text(string text, string? styleKey, double indent, double topGap = 0)
    {
        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Margin = new Thickness(indent, topGap, 0, 0),
        };
        if (styleKey is not null && Application.Current.Resources.TryGetValue(styleKey, out var style) && style is Style s)
            block.Style = s;
        return block;
    }

    // Plain-text version of the Markdown we use: [text](url) -> text, **bold** / `code` markers removed.
    static string Clean(string s)
    {
        s = Link().Replace(s, "$1");
        return s.Replace("**", "").Replace("`", "").Replace("__", "");
    }

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")]
    private static partial Regex Link();
}
