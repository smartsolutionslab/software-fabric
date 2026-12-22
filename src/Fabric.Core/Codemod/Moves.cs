using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>Where the code of a file stands after its edits.</summary>
internal static class Moves
{
    /// <summary>Where code that no edit touches starts.</summary>
    public static int Start(int start, IEnumerable<TextChange> edits) =>
        start + edits.Where(edit => edit.Span.End <= start).Sum(edit => edit.NewText!.Length - edit.Span.Length);

    /// <summary>Where the code of <paramref name="span"/> stands, with all of every edit that touches it.</summary>
    public static TextSpan Around(TextSpan span, IEnumerable<TextChange> edits)
    {
        var (start, end, shift, grown) = (span.Start, span.End, 0, 0);
        foreach (var edit in edits)
        {
            var added = edit.NewText!.Length - edit.Span.Length;
            if (edit.Span.End < span.Start)
            {
                shift += added;
            }
            else if (edit.Span.Start <= span.End)
            {
                (start, end, grown) = (Math.Min(start, edit.Span.Start), Math.Max(end, edit.Span.End), grown + added);
            }
        }

        return TextSpan.FromBounds(start + shift, end + shift + grown);
    }
}
