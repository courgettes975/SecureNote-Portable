using System.Text;
using SecureNote.Core.Text;

namespace SecureNote.Tests;

public class TextTests
{
    private const string Sample = "Élève à Noël : 10 € — ça va ?\r\nLigne 2";

    [Theory]
    [InlineData(EncodingCatalog.Utf8Id, true)]
    [InlineData(EncodingCatalog.Utf8Id, false)]
    [InlineData(EncodingCatalog.Utf16LeId, true)]
    [InlineData(EncodingCatalog.Utf16BeId, true)]
    [InlineData(EncodingCatalog.Utf32LeId, true)]
    [InlineData(EncodingCatalog.Utf32BeId, true)]
    public void Unicode_roundtrip_with_detection_and_bom_preservation(string id, bool bom)
    {
        var bytes = TextCodec.Encode(Sample, id, bom);
        var detected = TextCodec.Detect(bytes);
        Assert.Equal(id, detected.EncodingId);
        Assert.Equal(bom, detected.HasBom);
        var decoded = TextCodec.DecodeAuto(bytes);
        Assert.Equal(Sample, decoded.Text);
        Assert.Equal(bom, decoded.HasBom);
        Assert.Equal(LineEnding.CrLf, decoded.LineEnding);
        // Re-encoding gives back the exact original bytes.
        Assert.Equal(bytes, TextCodec.Encode(decoded.Text, decoded.EncodingId, decoded.HasBom));
    }

    [Fact]
    public void Utf16_without_bom_is_detected()
    {
        Assert.Equal(EncodingCatalog.Utf16LeId, TextCodec.Detect(TextCodec.Encode("Hello world, plain text", EncodingCatalog.Utf16LeId, false)).EncodingId);
        Assert.Equal(EncodingCatalog.Utf16BeId, TextCodec.Detect(TextCodec.Encode("Hello world, plain text", EncodingCatalog.Utf16BeId, false)).EncodingId);
    }

    [Fact]
    public void Non_utf8_bytes_fall_back_to_ansi()
    {
        var bytes = TextCodec.Encode("Élève à Noël", EncodingCatalog.Windows1252Id, false);
        Assert.Equal(EncodingCatalog.AnsiId, TextCodec.Detect(bytes).EncodingId);
        Assert.Equal("Élève à Noël", TextCodec.Decode(bytes, EncodingCatalog.Windows1252Id).Text);
    }

    [Theory]
    [InlineData(EncodingCatalog.Windows1252Id, "Prix : 10 € — ok", 0)]
    [InlineData(EncodingCatalog.Iso88591Id, "Prix : 10 €", 1)]          // no euro sign in Latin-1
    [InlineData(EncodingCatalog.Iso885915Id, "Prix : 10 € œ", 0)]
    [InlineData(EncodingCatalog.AsciiId, "été", 2)]
    [InlineData(EncodingCatalog.Oem850Id, "été ░", 0)]
    [InlineData(EncodingCatalog.Windows1252Id, "漢字 et 😀", 3)]
    [InlineData(EncodingCatalog.Utf8Id, "漢字 et 😀", 0)]
    public void Unrepresentable_characters_are_listed_before_conversion(string id, string text, int expectedLost)
    {
        var lost = TextCodec.FindUnrepresentable(text, id);
        Assert.Equal(expectedLost, lost.Count);
        if (expectedLost > 0)
        {
            Assert.Throws<EncoderFallbackException>(() => TextCodec.Encode(text, id, false));
            Assert.NotNull(TextCodec.Encode(text, id, false, allowLoss: true)); // explicit user consent
        }
        else
        {
            var bytes = TextCodec.Encode(text, id, false);
            Assert.Equal(text, TextCodec.Decode(bytes, id).Text);
        }
    }

    [Fact]
    public void Lost_character_reports_line_and_column()
    {
        var lost = TextCodec.FindUnrepresentable("abc\r\nxy漢", EncodingCatalog.Windows1252Id);
        var l = Assert.Single(lost);
        Assert.Equal(2, l.Line);
        Assert.Equal(3, l.Column);
        Assert.Equal(0x6F22, l.CodePoint);
    }

    [Fact]
    public void Best_fit_mapping_counts_as_loss()
    {
        // 'Ā' must not silently become 'A' in Windows-1252.
        Assert.Single(TextCodec.FindUnrepresentable("Ā", EncodingCatalog.Windows1252Id));
    }

    [Fact]
    public void Reinterpret_differs_from_convert()
    {
        // "Interpréter comme": UTF-8 bytes of "é" read as Windows-1252 give mojibake; no data is converted.
        Assert.Equal("Ã©", TextCodec.Reinterpret("é", EncodingCatalog.Utf8Id, EncodingCatalog.Windows1252Id));
        // And the reverse operation repairs a wrongly imported text.
        Assert.Equal("é", TextCodec.Reinterpret("Ã©", EncodingCatalog.Windows1252Id, EncodingCatalog.Utf8Id));
    }

    [Fact]
    public void Line_endings_detect_and_convert()
    {
        var mixed = "a\r\nb\nc\rd";
        var stats = LineEndings.Analyze(mixed);
        Assert.True(stats.IsMixed);
        Assert.Equal((1, 1, 1), (stats.CrLf, stats.Lf, stats.Cr));
        Assert.Equal("a\nb\nc\nd", LineEndings.Convert(mixed, LineEnding.Lf));
        Assert.Equal("a\r\nb\r\nc\r\nd", LineEndings.Convert(mixed, LineEnding.CrLf));
        Assert.Equal("a\rb\rc\rd", LineEndings.Convert(mixed, LineEnding.Cr));
        Assert.Equal(LineEnding.Lf, LineEndings.Analyze("x\ny\n").Dominant);
        Assert.Equal(LineEnding.Cr, LineEndings.Analyze("x\ry\r").Dominant);
    }

    [Fact]
    public void Catalog_offers_required_encodings_and_system_code_pages()
    {
        string[] required =
        [
            EncodingCatalog.Utf8Id, EncodingCatalog.Utf16LeId, EncodingCatalog.Utf16BeId, EncodingCatalog.Utf32LeId, EncodingCatalog.Utf32BeId,
            EncodingCatalog.AnsiId, EncodingCatalog.Windows1252Id, EncodingCatalog.Iso88591Id, EncodingCatalog.Iso885915Id,
            EncodingCatalog.AsciiId, EncodingCatalog.Oem850Id,
        ];
        foreach (var id in required) Assert.True(EncodingCatalog.TryGet(id, out _), id);
        Assert.True(EncodingCatalog.All.Count > 50);
        Assert.Equal(EncodingCatalog.All.Count, EncodingCatalog.All.Select(e => e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
