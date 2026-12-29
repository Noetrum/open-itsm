using Noetrum.Modules.EmailIntake.Application;

namespace Noetrum.Modules.EmailIntake.Tests;

public sealed class HtmlTextTests
{
    [Theory]
    [InlineData("<div>One</div><div>Two</div>", "One\nTwo")]
    [InlineData("<p>One</p>\r\n<p>Two</p>", "One\n\nTwo")]
    [InlineData("One<br>Two<br/><br>Three", "One\nTwo\n\nThree")]
    [InlineData("<ul><li>a</li><li>b</li></ul>", "a\nb")]
    [InlineData("<table><tr><td>Host</td><td>pc-1</td></tr><tr><td>OS</td><td>11</td></tr></table>", "Host pc-1\nOS 11")]
    [InlineData("a\r\n   b&nbsp;c &lt;d&gt;", "a b c <d>")]
    [InlineData("<html><head><title>T</title><style>p { color: red }</style></head><body><script>alert('<p>x</p>')</script>Hi<!-- no --></body></html>", "Hi")]
    [InlineData("", "")]
    public void Keeps_the_readable_text(string html, string expected) => Assert.Equal(expected, HtmlText.Convert(html));

    [Fact]
    public void Quoted_threads_are_still_recognised()
    {
        var outlook = HtmlText.Convert("<div><p>Still broken.</p></div><div><p><b>From:</b> Desk<br><b>Sent:</b> Monday<br><b>Subject:</b> x</p><p>old</p></div>");
        var gmail = HtmlText.Convert("<div>Still broken.</div><div class=\"gmail_quote\"><div>On Mon, Desk &lt;desk@contoso.com&gt; wrote:<br></div><blockquote>old</blockquote></div>");

        Assert.Equal("Still broken.", IntakeRules.NewText(outlook));
        Assert.Equal("Still broken.", IntakeRules.NewText(gmail));
    }
}
