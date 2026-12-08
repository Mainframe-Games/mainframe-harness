using System.Buffers.Binary;

namespace MainframeHarness.Core.Terminal;

/// <summary>The cell width of a monospace TrueType font (.ttf or the first face of a .ttc), in ems.</summary>
public static class FontMetrics
{
    /// <summary>hhea.advanceWidthMax / head.unitsPerEm (every glyph of a monospace font has that advance); null if unreadable.</summary>
    public static float? MonoAdvanceEm(ReadOnlySpan<byte> font)
    {
        try
        {
            var offset = font[..4].SequenceEqual("ttcf"u8) ? (int)BinaryPrimitives.ReadUInt32BigEndian(font[12..]) : 0;
            int tables = BinaryPrimitives.ReadUInt16BigEndian(font[(offset + 4)..]);
            int head = -1, hhea = -1;
            for (var i = 0; i < tables; i++)
            {
                var record = font[(offset + 12 + 16 * i)..];
                var at = (int)BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
                if (record[..4].SequenceEqual("head"u8)) head = at;
                else if (record[..4].SequenceEqual("hhea"u8)) hhea = at;
            }

            if (head < 0 || hhea < 0) return null;
            float unitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(font[(head + 18)..]);
            float advance = BinaryPrimitives.ReadUInt16BigEndian(font[(hhea + 10)..]);
            return unitsPerEm > 0 && advance > 0 ? advance / unitsPerEm : null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
