using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using RosterControl.Core.Rules;

namespace RosterControl.UI.Controls;

/// <summary>
/// Shows text before → after on one TextBlock: removed words struck through in the bad colour, new words in the good
/// colour on a soft background, the rest as it is. Usage: <c>&lt;TextBlock c:WordDiff.Parts="{Binding TextParts}" /&gt;</c>.
/// </summary>
public static class WordDiff
{
    public static readonly AttachedProperty<IReadOnlyList<WordPart>?> PartsProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, IReadOnlyList<WordPart>?>("Parts", typeof(WordDiff));

    static WordDiff()
    {
        PartsProperty.Changed.AddClassHandler<TextBlock>((tb, e) => Apply(tb, e.NewValue as IReadOnlyList<WordPart>));
    }

    public static IReadOnlyList<WordPart>? GetParts(TextBlock element) => element.GetValue(PartsProperty);
    public static void SetParts(TextBlock element, IReadOnlyList<WordPart>? value) => element.SetValue(PartsProperty, value);

    private static void Apply(TextBlock tb, IReadOnlyList<WordPart>? parts)
    {
        var inlines = new InlineCollection();
        if (parts is not null)
        {
            WordChange? previous = null;
            foreach (var part in parts)
            {
                // "old new" reads as two words, not "oldnew", when a removal meets an addition.
                if (previous == WordChange.Removed && part.Kind == WordChange.Added && !char.IsWhiteSpace(part.Text.FirstOrDefault(' ')))
                    inlines.Add(new Run(" "));
                var run = new Run(part.Text);
                switch (part.Kind)
                {
                    case WordChange.Removed:
                        run.TextDecorations = TextDecorations.Strikethrough;
                        run.Bind(TextElement.ForegroundProperty, tb.GetResourceObservable("Brush.Bad"));
                        break;
                    case WordChange.Added:
                        run.FontWeight = FontWeight.SemiBold;
                        run.Bind(TextElement.ForegroundProperty, tb.GetResourceObservable("Brush.Good"));
                        run.Bind(TextElement.BackgroundProperty, tb.GetResourceObservable("Brush.GoodSoft"));
                        break;
                }
                inlines.Add(run);
                previous = part.Kind;
            }
        }
        tb.Inlines = inlines;
    }
}
