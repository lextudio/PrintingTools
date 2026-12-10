using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace PrintingTools.Windows.Tests;

/// <summary>Reads the size of the first page of a PDF that another program wrote.</summary>
internal static class PdfPageSize
{
    private const string Number = @"([-+]?[\d.]+)";
    private static readonly Regex MediaBox = new($@"/MediaBox\s*\[\s*{Number}\s+{Number}\s+{Number}\s+{Number}\s*\]");
    private static readonly Regex Stream = new(@"(?<!end)stream\r?\n(.*?)endstream", RegexOptions.Singleline);

    public static (double Width, double Height) Read(byte[] pdf)
    {
        // Latin-1 keeps every byte. Writers may put the page objects into compressed object streams.
        var text = Encoding.Latin1.GetString(pdf);
        var unpacked = Stream.Matches(text).Select(m => Inflate(Encoding.Latin1.GetBytes(m.Groups[1].Value)));
        var box = unpacked.Prepend(text).Select(t => MediaBox.Match(t)).FirstOrDefault(m => m.Success);
        if (box is null)
        {
            var outline = Regex.Replace(Stream.Replace(text, "stream"), @"[^\x20-\x7e]+", " ");
            Assert.Fail($"The PDF ({pdf.Length} bytes) has no readable page size: {outline[..Math.Min(outline.Length, 3000)]}");
        }

        return (Value(3) - Value(1), Value(4) - Value(2));

        double Value(int group) => double.Parse(box.Groups[group].Value, CultureInfo.InvariantCulture);
    }

    private static string Inflate(byte[] data)
    {
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
            using var result = new MemoryStream();
            zlib.CopyTo(result);
            return Encoding.Latin1.GetString(result.ToArray());
        }
        catch (InvalidDataException)
        {
            return string.Empty; // not compressed, or not with deflate
        }
    }
}

public class PdfPageSizeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsPlainAndCompressedPages(bool compressed)
    {
        var page = Encoding.Latin1.GetBytes("<</Type/Page/MediaBox[ 0 0 419.52 595.32] >>");
        using var pdf = new MemoryStream();
        pdf.Write("%PDF-1.7\n1 0 obj\n"u8);
        if (compressed)
        {
            pdf.Write("<</Type/ObjStm/Filter/FlateDecode>>\nstream\r\n"u8);
            using (var zlib = new ZLibStream(pdf, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(page);
            }

            pdf.Write("\nendstream"u8);
        }
        else
        {
            pdf.Write(page);
        }

        pdf.Write("\nendobj\n%%EOF"u8);
        Assert.Equal((419.52, 595.32), PdfPageSize.Read(pdf.ToArray()));
    }
}
