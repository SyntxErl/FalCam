using System.Text;
using Falcam.Core.Files;
using Xunit;

namespace Falcam.Core.Tests.Files;

public class TextFileModelTests
{
    // UTF-8 without a BOM: the test controls BOM bytes explicitly, never the encoder.
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    [Theory]
    [InlineData("a\r\nb\r\n")]            // CRLF, trailing newline
    [InlineData("a\r\nb")]                // CRLF, no trailing newline
    [InlineData("a\nb\n")]                // LF
    [InlineData("﻿a\r\n")]           // BOM (U+FEFF encodes to EF BB BF)
    [InlineData("")]                      // empty
    [InlineData("a\r\n\r\n\r\nb\r\n")]    // blank lines preserved
    public void RoundTripIsByteIdentical(string raw)
    {
        byte[] bytes = Utf8NoBom.GetBytes(raw);

        byte[] rendered = TextFileModel.Parse(bytes).Render();

        Assert.Equal(bytes, rendered);
    }

    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF })]                                   // BOM only, no content
    [InlineData(new byte[] { 0x0A })]                                               // a single LF
    [InlineData(new byte[] { 0x0D })]                                               // a single lone CR
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, 0x0D, 0x0A })]                       // BOM then one empty CRLF line
    [InlineData(new byte[] { (byte)'a', 0x0D, 0x0A, 0x0A })]                        // "a\r\n\n"
    [InlineData(new byte[] { (byte)'a', 0x0D, 0x0A, 0x0D, (byte)'b', 0x0D, 0x0A })] // bare CR between CRLFs
    public void RoundTripIsByteIdenticalForRawByteShapes(byte[] bytes)
    {
        // Degenerate shapes the string theory cannot express, pinned so a later change to the
        // byte scanner cannot regress them silently.
        byte[] rendered = TextFileModel.Parse(bytes).Render();

        Assert.Equal(bytes, rendered);
    }

    [Fact]
    public void RoundTripIsByteIdenticalForExplicitBomBytes()
    {
        // The BOM is three real bytes ahead of the content, not a decoded character.
        byte[] bytes = [0xEF, 0xBB, 0xBF, (byte)'a', 0x0D, 0x0A];

        TextFileModel model = TextFileModel.Parse(bytes);

        Assert.True(model.HasBom);
        Assert.Equal("a", Assert.Single(model.Lines).Text);
        Assert.Equal(bytes, model.Render());
    }

    [Fact]
    public void ReplacePreservesEveryOtherLineAndTheLineEnding()
    {
        // given "x\r\ny\r\n", replacing line 0 with "z" yields exactly "z\r\ny\r\n"
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("x\r\ny\r\n"));

        model.Replace(0, "z");

        Assert.Equal(Utf8NoBom.GetBytes("z\r\ny\r\n"), model.Render());
        Assert.Equal(new TextLine("z", "\r\n", true), model.Lines[0]);
        Assert.Equal(new TextLine("y", "\r\n", false), model.Lines[1]);
    }

    [Fact]
    public void MixedLineEndingsArePreservedPerLine()
    {
        // "a\r\nb\nc" survives unchanged
        byte[] bytes = Utf8NoBom.GetBytes("a\r\nb\nc");

        TextFileModel model = TextFileModel.Parse(bytes);

        Assert.Equal(["\r\n", "\n", ""], model.Lines.Select(l => l.Ending));
        Assert.Equal(["a", "b", "c"], model.Lines.Select(l => l.Text));
        Assert.Equal(bytes, model.Render());
    }

    [Fact]
    public void ReplaceOnTheLastLineDoesNotInventATrailingNewline()
    {
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\nb"));

        model.Replace(1, "c");

        Assert.Equal(Utf8NoBom.GetBytes("a\r\nc"), model.Render());
    }

    [Fact]
    public void ALoneCarriageReturnIsNotALineEndingAndSurvives()
    {
        // Real files carry stray \r from two decades of mixed tooling.
        byte[] bytes = Utf8NoBom.GetBytes("a\rb\r\n");

        TextFileModel model = TextFileModel.Parse(bytes);

        Assert.Equal("a\rb", Assert.Single(model.Lines).Text);
        Assert.Equal("\r\n", model.Lines[0].Ending);
        Assert.Equal(bytes, model.Render());
    }

    [Fact]
    public void InvalidUtf8BytesSurviveAnUneditedRoundTrip()
    {
        // 0xFF is not valid UTF-8; decoding must not be what reproduces the bytes.
        byte[] bytes = [(byte)'a', 0xFF, 0x0D, 0x0A, (byte)'b'];

        byte[] rendered = TextFileModel.Parse(bytes).Render();

        Assert.Equal(bytes, rendered);
    }

    [Fact]
    public void ColumnAlignmentAndCommentsAreUntouchedWhenAnotherLineIsEdited()
    {
        const string raw = "// section\r\n  1   2   3   // aligned\r\n//unused: 4\r\nlast\r\n";
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes(raw));

        model.Replace(3, "edited");

        Assert.Equal(
            Utf8NoBom.GetBytes("// section\r\n  1   2   3   // aligned\r\n//unused: 4\r\nedited\r\n"),
            model.Render());
    }

    [Fact]
    public void EmptyInputHasNoLines()
    {
        TextFileModel model = TextFileModel.Parse([]);

        Assert.Empty(model.Lines);
        Assert.False(model.HasBom);
        Assert.Empty(model.Render());
    }

    [Fact]
    public void ReplaceRejectsAnIndexOutsideTheFile()
    {
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\n"));

        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => model.Replace(1, "b")).ParamName);
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => model.Replace(-1, "b")).ParamName);
    }

    [Fact]
    public void ReplaceEncodesNonAsciiTextAsUtf8()
    {
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\n"));

        model.Replace(0, "é");

        Assert.Equal([0xC3, 0xA9, 0x0D, 0x0A], model.Render());
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("b\r\nc")]
    [InlineData("b\nc")]
    public void ReplaceRejectsTextContainingALineEnding(string rendered)
    {
        // A newline inside the replacement would split one line into several, so Lines would no
        // longer describe the rendered bytes. That is silent file corruption, so it must throw.
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\n"));

        ArgumentException error = Assert.Throws<ArgumentException>(() => model.Replace(0, rendered));

        Assert.Equal("rendered", error.ParamName);
        Assert.Equal(Utf8NoBom.GetBytes("a\r\n"), model.Render());
    }

    [Fact]
    public void InsertAddsALineAndLeavesEveryOtherByteAlone()
    {
        // "a\r\nc\r\n", Insert(1, "b", "\r\n") -> exactly "a\r\nb\r\nc\r\n"
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\nc\r\n"));

        model.Insert(1, "b", "\r\n");

        Assert.Equal(Utf8NoBom.GetBytes("a\r\nb\r\nc\r\n"), model.Render());
        Assert.Equal(["a", "b", "c"], model.Lines.Select(l => l.Text));
        Assert.True(model.Lines[1].Edited, "An inserted line has no original bytes, so it renders from its text.");
        Assert.False(model.Lines[2].Edited);
    }

    [Fact]
    public void RemoveAtDeletesALineAndLeavesEveryOtherByteAlone()
    {
        // "a\r\nb\r\nc\r\n", RemoveAt(1) -> exactly "a\r\nc\r\n"
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\nb\r\nc\r\n"));

        model.RemoveAt(1);

        Assert.Equal(Utf8NoBom.GetBytes("a\r\nc\r\n"), model.Render());
        Assert.Equal(["a", "c"], model.Lines.Select(l => l.Text));
    }

    [Fact]
    public void RemoveAtKeepsTheOriginalBytesOfTheRemainingLinesInStep()
    {
        // The removed line must drop its original bytes too, or every later line renders from the
        // wrong ones.
        const string raw = "zero\r\none\r\n  two   aligned\r\nthree\r\n";
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes(raw));

        model.RemoveAt(0);

        Assert.Equal(Utf8NoBom.GetBytes("one\r\n  two   aligned\r\nthree\r\n"), model.Render());
    }

    [Fact]
    public void AppendingAfterALastLineWithNoEndingDoesNotConcatenate()
    {
        // "a\r\nb" (no trailing newline), Insert(2, "c", "\r\n")
        // -> "a\r\nb\r\nc\r\n", NOT "a\r\nbc\r\n".
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\nb"));

        model.Insert(2, "c", "\r\n");

        Assert.Equal(Utf8NoBom.GetBytes("a\r\nb\r\nc\r\n"), model.Render());
        Assert.Equal("\r\n", model.Lines[1].Ending);
        Assert.Equal("b", model.Lines[1].Text);
        Assert.False(model.Lines[1].Edited, "Only the ending was supplied; the line's own bytes are untouched.");
    }

    [Fact]
    public void InsertCanAppendALastLineWithNoEnding()
    {
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\n"));

        model.Insert(1, "b", "");

        Assert.Equal(Utf8NoBom.GetBytes("a\r\nb"), model.Render());
    }

    [Theory]
    [InlineData("a\r\nb", "\r\n")]
    [InlineData("a\nb", "\n")]
    public void AppendingAnEndinglessLineGivesThePreviousOneTheFileSOwnEnding(string raw, string expectedEnding)
    {
        // The new line has no ending either, so the line it displaces takes the file's own ending
        // rather than an invented one.
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes(raw));

        model.Insert(2, "c", "");

        Assert.Equal(Utf8NoBom.GetBytes("a" + expectedEnding + "b" + expectedEnding + "c"), model.Render());
        Assert.Equal(expectedEnding, model.Lines[1].Ending);
    }

    [Fact]
    public void InsertRejectsTextContainingALineEnding()
    {
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\n"));

        ArgumentException error = Assert.Throws<ArgumentException>(() => model.Insert(1, "b\r\nc", "\r\n"));

        Assert.Equal("text", error.ParamName);
        Assert.Equal(Utf8NoBom.GetBytes("a\r\n"), model.Render());
    }

    [Theory]
    [InlineData("\r")]
    [InlineData("x")]
    [InlineData("\n\r")]
    public void InsertRejectsAnEndingThatIsNotALineEnding(string ending)
    {
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\n"));

        Assert.Equal("ending", Assert.Throws<ArgumentException>(() => model.Insert(1, "b", ending)).ParamName);
    }

    [Fact]
    public void InsertRejectsAnEmptyEndingAnywhereButTheEnd()
    {
        // Only the final line may have no ending; anywhere else it would concatenate two lines.
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\nb\r\n"));

        Assert.Equal("ending", Assert.Throws<ArgumentException>(() => model.Insert(0, "z", "")).ParamName);
    }

    [Fact]
    public void InsertAndRemoveAtRejectAnIndexOutsideTheFile()
    {
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\n"));

        // Insert accepts one past the end (append) but no further.
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => model.Insert(2, "b", "\r\n")).ParamName);
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => model.Insert(-1, "b", "\r\n")).ParamName);
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => model.RemoveAt(1)).ParamName);
        Assert.Equal("index", Assert.Throws<ArgumentOutOfRangeException>(() => model.RemoveAt(-1)).ParamName);
        Assert.Equal(Utf8NoBom.GetBytes("a\r\n"), model.Render());
    }

    [Fact]
    public void LinesCannotBeMutatedThroughTheReadOnlyList()
    {
        // A downcasting caller must not be able to desync the lines from their original bytes.
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\nb\r\n"));

        IList<TextLine> lines = Assert.IsAssignableFrom<IList<TextLine>>(model.Lines);

        Assert.True(lines.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => lines.Add(new TextLine("c", "\r\n", true)));
        Assert.Throws<NotSupportedException>(() => lines.RemoveAt(0));
        Assert.Equal(Utf8NoBom.GetBytes("a\r\nb\r\n"), model.Render());
    }

    [Fact]
    public void InsertAndRemoveAtRoundTripBackToTheOriginalBytes()
    {
        byte[] bytes = Utf8NoBom.GetBytes("// section\r\n  1   2   3\r\n//unused: 4\r\n");
        TextFileModel model = TextFileModel.Parse(bytes);

        model.Insert(1, "  9   9   9", "\r\n");
        model.RemoveAt(1);

        Assert.Equal(bytes, model.Render());
    }

    [Fact]
    public void RemovingTheLastLineOfAFileWithNoTrailingNewlineDoesNotAddOne()
    {
        // The mirror of AppendingAfterALastLineWithNoEndingDoesNotConcatenate: "a\r\nb" with no
        // trailing newline, RemoveAt(1) -> "a", NOT "a\r\n". The presence or absence of a
        // trailing newline is part of the shape these files are reviewed in (spec §7.6), so
        // removing the final line must not hand one back that the file never had.
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\nb"));

        model.RemoveAt(1);

        Assert.Equal(Utf8NoBom.GetBytes("a"), model.Render());
        Assert.Equal(string.Empty, model.Lines[0].Ending);
        Assert.Equal("a", model.Lines[0].Text);
        Assert.False(model.Lines[0].Edited, "Only the ending changed; the line's own bytes are untouched.");
    }

    [Fact]
    public void RemovingTheLastLineOfAFileWithATrailingNewlineKeepsIt()
    {
        // The other half of the rule: a file that does end in a newline keeps ending in one.
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\nb\r\n"));

        model.RemoveAt(1);

        Assert.Equal(Utf8NoBom.GetBytes("a\r\n"), model.Render());
    }

    [Fact]
    public void RemovingALineThatIsNotTheLastLeavesTheFinalEndingAlone()
    {
        // Only the removal of the final line can change whether the file ends in a newline.
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a\r\nb\r\nc"));

        model.RemoveAt(0);

        Assert.Equal(Utf8NoBom.GetBytes("b\r\nc"), model.Render());
    }

    [Fact]
    public void RemovingTheOnlyLineOfAFileWithNoTrailingNewlineLeavesNoLines()
    {
        TextFileModel model = TextFileModel.Parse(Utf8NoBom.GetBytes("a"));

        model.RemoveAt(0);

        Assert.Empty(model.Lines);
        Assert.Equal([], model.Render());
    }
}
