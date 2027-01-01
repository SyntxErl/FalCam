using System.Text;

namespace Falcam.Core.Files;

/// <summary>
/// One line of a text file: its decoded text, its own line ending, and whether it has been replaced.
/// </summary>
/// <param name="Text">The line content, UTF-8 decoded, without the line ending.</param>
/// <param name="Ending">"\r\n", "\n", or "" for a last line with no trailing newline.</param>
/// <param name="Edited">True once <see cref="TextFileModel.Replace"/> has set this line's text.</param>
public sealed record TextLine(string Text, string Ending, bool Edited);

/// <summary>
/// A text file held as a list of lines, each keeping its original bytes and its own line ending,
/// so that rendering a file nobody edited gives back the exact bytes that were parsed.
/// <para>
/// BMS data files are hand-maintained, column-aligned and reviewed in diff tools. Any whitespace
/// or line ending this model changed on its own would destroy that workflow, so unedited lines are
/// re-emitted from their original bytes rather than re-encoded from decoded text.
/// </para>
/// </summary>
public sealed class TextFileModel
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Latin-1 maps every byte to one character and back. A line that is not UTF-8 is read and
    // written with it, so editing one field cannot respell an accented comment beside it.
    private static readonly Encoding AnyByte = Encoding.Latin1;

    private readonly List<TextLine> _lines;

    // The original text bytes of each line, excluding its line ending, index-parallel to _lines.
    private readonly List<byte[]> _originalText;

    // Which encoding each line was read with, index-parallel to _lines.
    private readonly List<Encoding> _encodings;

    // A read-only view over the live list, built once: the lines themselves are immutable records.
    private readonly IReadOnlyList<TextLine> _readOnlyLines;

    private TextFileModel(bool hasBom, List<TextLine> lines, List<byte[]> originalText, List<Encoding> encodings)
    {
        _encodings = encodings;
        HasBom = hasBom;
        _lines = lines;
        _originalText = originalText;
        _readOnlyLines = lines.AsReadOnly();
    }

    /// <summary>True when the file began with a UTF-8 byte order mark, which <see cref="Render"/> re-emits.</summary>
    public bool HasBom { get; }

    /// <summary>
    /// The file's lines, in order. A file with no bytes after the BOM has no lines. The list is a
    /// read-only view: lines are added or removed only through this class, which keeps them paired
    /// with their original bytes.
    /// </summary>
    public IReadOnlyList<TextLine> Lines => _readOnlyLines;

    /// <summary>
    /// Splits <paramref name="bytes"/> into lines by scanning for line feeds, so each line keeps
    /// whichever ending it originally had.
    /// </summary>
    public static TextFileModel Parse(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        bool hasBom = bytes.Length >= 3 && bytes[0] == Bom[0] && bytes[1] == Bom[1] && bytes[2] == Bom[2];
        int position = hasBom ? 3 : 0;

        List<TextLine> lines = [];
        List<byte[]> originalText = [];
        List<Encoding> encodings = [];

        while (position < bytes.Length)
        {
            int feed = Array.IndexOf(bytes, (byte)'\n', position);

            int textEnd;
            string ending;
            int next;
            if (feed < 0)
            {
                // Last line, no trailing newline. A lone '\r' is not a line ending, so it stays in the text.
                textEnd = bytes.Length;
                ending = string.Empty;
                next = bytes.Length;
            }
            else
            {
                bool crlf = feed > position && bytes[feed - 1] == (byte)'\r';
                textEnd = crlf ? feed - 1 : feed;
                ending = crlf ? "\r\n" : "\n";
                next = feed + 1;
            }

            byte[] text = bytes[position..textEnd];
            originalText.Add(text);
            Encoding encoding = Utf8NoBom;
            string decoded;
            try
            {
                decoded = encoding.GetString(text);
            }
            catch (DecoderFallbackException)
            {
                encoding = AnyByte;
                decoded = encoding.GetString(text);
            }

            encodings.Add(encoding);
            lines.Add(new TextLine(decoded, ending, Edited: false));

            position = next;
        }

        return new TextFileModel(hasBom, lines, originalText, encodings);
    }

    /// <summary>
    /// Sets the text of the line at <paramref name="index"/> and marks it edited. The line keeps its
    /// original ending, and every other line keeps its original bytes.
    /// </summary>
    public void Replace(int index, string rendered)
    {
        ArgumentNullException.ThrowIfNull(rendered);
        if (index < 0 || index >= _lines.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Line index is outside the file.");
        }

        ThrowIfLineEnding(rendered, nameof(rendered));
        if (_encodings[index] == AnyByte && rendered.Any(c => c > 0xFF))
        {
            throw new ArgumentException(
                "This line is not UTF-8. The new text has a character its encoding cannot hold.", nameof(rendered));
        }

        _lines[index] = _lines[index] with { Text = rendered, Edited = true };
    }

    /// <summary>
    /// Inserts a new line at <paramref name="index"/> (which may be <see cref="Lines"/>.Count to append)
    /// with the given <paramref name="ending"/>. An inserted line has no original bytes, so it is
    /// rendered from its text; every existing line keeps its own bytes and ending.
    /// </summary>
    public void Insert(int index, string text, string ending)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(ending);
        if (index < 0 || index > _lines.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Line index is outside the file.");
        }

        ThrowIfLineEnding(text, nameof(text));

        if (ending is not ("\r\n" or "\n" or ""))
        {
            throw new ArgumentException("A line ending must be \"\\r\\n\", \"\\n\", or \"\" on the last line.", nameof(ending));
        }

        if (ending.Length == 0 && index != _lines.Count)
        {
            throw new ArgumentException("Only the last line may have no ending.", nameof(ending));
        }

        // Appending after a final line that has no ending would concatenate the two, so that line
        // has to acquire an ending first. Only its ending changes; its own bytes stay original.
        if (index == _lines.Count && _lines.Count > 0 && _lines[^1].Ending.Length == 0)
        {
            _lines[^1] = _lines[^1] with { Ending = EndingForTheNewlyFinalLine(ending) };
        }

        // An inserted line is not from the file, so it is marked edited and carries no original bytes.
        _lines.Insert(index, new TextLine(text, ending, Edited: true));
        _originalText.Insert(index, []);
        _encodings.Insert(index, Utf8NoBom);
    }

    /// <summary>
    /// Deletes the line at <paramref name="index"/>, dropping its original bytes with it so that the
    /// remaining lines stay paired with their own.
    /// <para>
    /// Removing the final line of a file that had no trailing newline takes the newline with it: the
    /// line before it was ending the line that has gone, and leaving its ending in place would hand
    /// back a file that ends in a newline where the original did not. Only that line's ending
    /// changes; its own bytes stay original.
    /// </para>
    /// </summary>
    public void RemoveAt(int index)
    {
        if (index < 0 || index >= _lines.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Line index is outside the file.");
        }

        // Read before the removal: the file has no trailing newline exactly when its last line has
        // no ending, and after the removal there is a different last line.
        bool wasLast = index == _lines.Count - 1;
        bool hadNoTrailingNewline = _lines[^1].Ending.Length == 0;

        _lines.RemoveAt(index);
        _originalText.RemoveAt(index);
        _encodings.RemoveAt(index);

        if (wasLast && hadNoTrailingNewline && _lines.Count > 0)
        {
            _lines[^1] = _lines[^1] with { Ending = string.Empty };
        }
    }

    /// <summary>
    /// Chooses the ending for a line that was last and had none, now that another line follows it.
    /// The inserted line's own ending is the best guide; if it has none either, the nearest earlier
    /// ending in the file is used, so a CRLF file does not acquire a lone line feed. BMS files are
    /// CRLF, which is the fallback for a file that has no ending anywhere.
    /// </summary>
    internal TextFileModel Copy() => new(HasBom, [.. _lines], [.. _originalText], [.. _encodings]);

    private string EndingForTheNewlyFinalLine(string insertedEnding)
    {
        if (insertedEnding.Length > 0)
        {
            return insertedEnding;
        }

        for (int i = _lines.Count - 1; i >= 0; i--)
        {
            if (_lines[i].Ending.Length > 0)
            {
                return _lines[i].Ending;
            }
        }

        return "\r\n";
    }

    /// <summary>
    /// Rejects line text that contains a carriage return or line feed. Such text would render as more
    /// than one line, so <see cref="Lines"/> would stop describing the rendered bytes and the lines
    /// would no longer line up with their original bytes — silent corruption rather than an error.
    /// </summary>
    private static void ThrowIfLineEnding(string value, string parameterName)
    {
        if (value.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            throw new ArgumentException("Line text cannot contain a carriage return or line feed.", parameterName);
        }
    }

    /// <summary>
    /// Writes the file back out: the BOM if there was one, then each line — unedited lines from their
    /// original bytes, edited lines from their replacement text encoded as UTF-8 — plus its own ending.
    /// No trailing newline is invented.
    /// </summary>
    public byte[] Render()
    {
        using MemoryStream output = new();

        if (HasBom)
        {
            output.Write(Bom);
        }

        for (int i = 0; i < _lines.Count; i++)
        {
            TextLine line = _lines[i];
            output.Write(line.Edited ? _encodings[i].GetBytes(line.Text) : _originalText[i]);
            if (line.Ending.Length > 0)
            {
                output.Write(Utf8NoBom.GetBytes(line.Ending));
            }
        }

        return output.ToArray();
    }
}
