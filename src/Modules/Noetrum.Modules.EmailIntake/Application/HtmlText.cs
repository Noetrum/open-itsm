using System.Text;
using System.Text.RegularExpressions;
using MimeKit.Text;

namespace Noetrum.Modules.EmailIntake.Application;

/// <summary>
/// The readable text of an HTML-only email. Line breaks follow the layout, so that a quoted thread below a reply is
/// still recognised (<see cref="IntakeRules.NewText"/>).
/// </summary>
internal static partial class HtmlText
{
    public static string Convert(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var tokenizer = new HtmlTokenizer(new StringReader(html));
        var text = new StringBuilder();
        var pendingSpace = false;
        var hidden = HtmlTagId.Unknown;
        while (tokenizer.ReadNextToken(out var token))
        {
            if (token is HtmlTagToken tag)
            {
                // Everything inside these is skipped until their own end tag.
                if (hidden != HtmlTagId.Unknown)
                {
                    hidden = tag.IsEndTag && tag.Id == hidden ? HtmlTagId.Unknown : hidden;
                    continue;
                }

                if (tag is { IsEndTag: false, IsEmptyElement: false, Id: HtmlTagId.Style or HtmlTagId.Script or HtmlTagId.Title })
                {
                    hidden = tag.Id;
                }
                else if (tag.Id == HtmlTagId.Br ? !tag.IsEndTag : IsBlock(tag.Id))
                {
                    // Adjacent blocks (</div><div>) share one line break; each <br> adds its own.
                    if (tag.Id == HtmlTagId.Br || (text.Length > 0 && text[^1] != '\n'))
                    {
                        text.Append('\n');
                    }

                    // Paragraphs are set apart by an empty line.
                    if (tag is { Id: HtmlTagId.P, IsEndTag: true })
                    {
                        text.Append('\n');
                    }

                    pendingSpace = false;
                }
                else if (tag.Id is HtmlTagId.TD or HtmlTagId.TH)
                {
                    pendingSpace = true;
                }
            }
            else if (token is HtmlDataToken { Kind: HtmlTokenKind.Data } data && hidden == HtmlTagId.Unknown)
            {
                foreach (var c in data.Data)
                {
                    if (char.IsWhiteSpace(c))
                    {
                        pendingSpace = true;
                        continue;
                    }

                    if (pendingSpace && text.Length > 0 && text[^1] != '\n')
                    {
                        text.Append(' ');
                    }

                    pendingSpace = false;
                    text.Append(c);
                }
            }
        }

        return ExtraBreaks().Replace(text.ToString(), "\n\n").Trim();
    }

    private static bool IsBlock(HtmlTagId id) => id is HtmlTagId.P or HtmlTagId.Div or HtmlTagId.TR or HtmlTagId.Table or HtmlTagId.LI
        or HtmlTagId.UL or HtmlTagId.OL or HtmlTagId.BlockQuote or HtmlTagId.Pre or HtmlTagId.HR
        or HtmlTagId.H1 or HtmlTagId.H2 or HtmlTagId.H3 or HtmlTagId.H4 or HtmlTagId.H5 or HtmlTagId.H6;

    [GeneratedRegex("\n{3,}")]
    private static partial Regex ExtraBreaks();
}
