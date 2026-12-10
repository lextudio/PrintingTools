using Xunit;

namespace PrintingTools.Documents.Tests;

/// <summary>Damaged copies of a file, to check that reading one fails in a documented way.</summary>
internal static class Damage
{
    /// <summary>Every truncation, and every byte and aligned 32-bit word replaced by extreme values.</summary>
    public static IEnumerable<byte[]> Variants(byte[] file)
    {
        for (var i = 0; i < file.Length; i++)
        {
            yield return file[..i];
            foreach (var value in new byte[] { 0, 1, 0x7F, 0x80, 0xFF })
            {
                var copy = (byte[])file.Clone();
                copy[i] = value;
                yield return copy;
                if (i % 4 == 0 && i + 4 <= file.Length)
                {
                    copy = (byte[])file.Clone();
                    copy.AsSpan(i, 4).Fill(value);
                    yield return copy;
                }
            }
        }
    }

    public static void AssertDocumented(Action read)
    {
        var error = Record.Exception(read);
        Assert.True(error is null or InvalidDataException or NotSupportedException, error?.ToString());
    }
}
