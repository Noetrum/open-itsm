using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class AttachmentTests
{
    [Theory]
    [InlineData("screenshot.png", "screenshot.png")]
    [InlineData("C:\\Users\\alice\\log.txt", "log.txt")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("setup.exe. . ", "setup.exe")]
    [InlineData("a\r\nb\u0000.txt", "ab.txt")]
    [InlineData("annex\u202Efdp.exe", "annexfdp.exe")]
    [InlineData("Übersicht 2026.pdf", "Übersicht 2026.pdf")]
    public void Names_lose_folders_and_characters_that_hide_what_the_file_is(string given, string expected) =>
        Assert.Equal(expected, Attachment.CleanFileName(given));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" . ")]
    [InlineData("folder/")]
    public void Names_with_nothing_left_are_refused(string? given) => Assert.Null(Attachment.CleanFileName(given));

    [Fact]
    public void Names_that_are_too_long_are_refused() => Assert.Null(Attachment.CleanFileName(new string('a', Attachment.FileNameMaxLength + 1)));

    [Fact]
    public void Programs_are_blocked_unless_configured_otherwise()
    {
        Assert.Equal(".exe", new AttachmentOptions().BlockedEnding("Setup.EXE"));
        Assert.Null(new AttachmentOptions().BlockedEnding("exe.txt"));

        var own = new AttachmentOptions { BlockedExtensions = ".zip, .tar.gz" };
        Assert.True(own.IsValid());
        Assert.Equal(".tar.gz", own.BlockedEnding("logs.tar.gz"));
        Assert.Null(own.BlockedEnding("setup.exe"));

        Assert.Null(new AttachmentOptions { BlockedExtensions = "" }.BlockedEnding("setup.exe"));
        Assert.False(new AttachmentOptions { BlockedExtensions = "exe" }.IsValid());
    }
}
