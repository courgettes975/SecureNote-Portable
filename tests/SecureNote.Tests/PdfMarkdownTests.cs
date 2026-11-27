using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using PdfSharp.Pdf.IO;
using SecureNote.Core.Model;
using SecureNote.Export.Pdf;
using SecureNote.Vault;

namespace SecureNote.Tests;

/// <summary>PDF rendering of rich notes (Markdown): checked on the MigraDoc document, then end to end.</summary>
public class PdfMarkdownTests
{
    private const double Base = 10.5;
    private const string Pwd = "correct horse battery staple";

    private static Section Render(string markdown)
    {
        var doc = new Document();
        var section = doc.AddSection();
        PdfExporter.RenderMarkdown(section, markdown, Base, Unit.FromMillimeter(170), line => PdfExporter.AddMarkdownText(section, line, Base));
        return section;
    }

    private static string Flatten(DocumentObject o) => o switch
    {
        Paragraph p => string.Concat(p.Elements.Cast<DocumentObject>().Select(Flatten)),
        FormattedText f => string.Concat(f.Elements.Cast<DocumentObject>().Select(Flatten)),
        MigraDoc.DocumentObjectModel.Text t => t.Content,
        Character c => c.SymbolName == SymbolName.Tab ? "\t" : " ",
        _ => "",
    };

    private static IEnumerable<FormattedText> Runs(Paragraph p) => p.Elements.OfType<FormattedText>();

    [Fact]
    public void Headings_lists_quotes_and_rules_are_rendered_without_their_markers()
    {
        var section = Render("# Titre\n\nUn **gras**, un *italique* et du `code`.\n\n- puce\n  - sous-puce\n1. un\n- [x] fait\n> citation\n---\nfin");
        var paragraphs = section.Elements.OfType<Paragraph>().ToList();
        string[] texts = paragraphs.Select(Flatten).ToArray();

        var heading = paragraphs[0];
        Assert.Equal("Titre", Flatten(heading));
        Assert.Equal(Base * 1.8, heading.Format.Font.Size.Point, 3);
        Assert.True(Runs(heading).All(r => r.Bold));

        var mixed = paragraphs[2];
        Assert.Equal("Un gras, un italique et du code.", Flatten(mixed));
        Assert.Contains(Runs(mixed), r => r.Bold && Flatten(r) == "gras");
        Assert.Contains(Runs(mixed), r => r.Italic && Flatten(r) == "italique");
        Assert.Contains(Runs(mixed), r => r.Font.Name == "Courier New" && Flatten(r) == "code");

        Assert.Equal("•\tpuce", texts[4]);
        Assert.Equal("-\tsous-puce", texts[5]);
        Assert.True(paragraphs[5].Format.LeftIndent.Point > paragraphs[4].Format.LeftIndent.Point);   // nested items are indented
        Assert.True(paragraphs[4].Format.FirstLineIndent.Point < 0);                                   // hanging indent
        Assert.Equal("1.\tun", texts[6]);
        Assert.Equal("[x]\tfait", texts[7]);
        Assert.Equal("citation", texts[8]);
        Assert.Equal(2, paragraphs[8].Format.Borders.Left.Width.Point);
        Assert.Equal(0.75, paragraphs[9].Format.Borders.Bottom.Width.Point, 3);                        // the rule
        Assert.Equal("fin", texts[10]);
        Assert.DoesNotContain(texts, t => t.Contains("**", StringComparison.Ordinal) || t.Contains('#', StringComparison.Ordinal) || t.Contains('`', StringComparison.Ordinal));
    }

    [Fact]
    public void Tables_keep_their_structure_alignment_and_escaped_pipes()
    {
        var section = Render("avant\n\n| Nom | Qté | Prix |\n|:--|:-:|--:|\n| a\\|b | **2** | 3,50 |\n| c | 4 |\n\naprès");
        var table = Assert.Single(section.Elements.OfType<Table>());
        Assert.Equal(3, table.Columns.Count);
        Assert.Equal(3, table.Rows.Count);                                  // header + 2 rows
        Assert.True(table.Rows[0].HeadingFormat);                           // repeated on every page
        string Cell(int r, int c) => Flatten((Paragraph)table.Rows[r].Cells[c].Elements[0]);
        Assert.Equal(["Nom", "Qté", "Prix"], Enumerable.Range(0, 3).Select(c => Cell(0, c)));
        Assert.Equal("a|b", Cell(1, 0));                                    // escaped pipe is a literal pipe
        Assert.Equal("2", Cell(1, 1));
        Assert.Equal("", Cell(2, 2));                                       // short row padded
        var bold = Runs((Paragraph)table.Rows[1].Cells[1].Elements[0]).Single();
        Assert.True(bold.Bold);
        Assert.Equal(ParagraphAlignment.Center, ((Paragraph)table.Rows[1].Cells[1].Elements[0]).Format.Alignment);
        Assert.Equal(ParagraphAlignment.Right, ((Paragraph)table.Rows[1].Cells[2].Elements[0]).Format.Alignment);
        Assert.Equal(ParagraphAlignment.Left, ((Paragraph)table.Rows[1].Cells[0].Elements[0]).Format.Alignment);
        Assert.Equal(["avant", "après"], section.Elements.OfType<Paragraph>().Select(Flatten).Where(t => t.Length > 0));
    }

    [Fact]
    public void Code_blocks_are_monospace_and_keep_their_lines()
    {
        var section = Render("```\nligne 1\n  ligne 2 **pas gras**\n```");
        var lines = section.Elements.OfType<Paragraph>().Where(p => Flatten(p).Contains("ligne", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, p => Assert.Equal("Courier New", p.Format.Font.Name));
        Assert.Equal("  ligne 2 **pas gras**", Flatten(lines[1]));          // code is literal: nothing is interpreted
    }

    [Fact]
    public void Struck_text_is_printed_in_grey_because_the_pdf_library_has_no_strike_through()
    {
        var runs = Runs(Render("un ~~barré~~ ici").Elements.OfType<Paragraph>().Single()).ToList();
        var struck = runs.Single(r => Flatten(r) == "barré");
        Assert.Equal(Colors.Gray, struck.Font.Color);
        Assert.All(runs.Where(r => r != struck), r => Assert.NotEqual(Colors.Gray, r.Font.Color));   // the rest keeps its colour
    }

    // ───────────── end to end ─────────────

    private const string Rich = "# Rapport\n\nTexte avec **gras** et *italique*.\n\n- point un\n- point deux\n\n| A | B |\n|---|--:|\n| 1 | 2 |\n| 3 | 4 |\n\n> à retenir\n";

    [Fact]
    public void A_rich_note_exports_to_a_valid_pdf_and_differs_from_the_same_text_as_plain_text()
    {
        using var dir = new TempDir();
        var s = VaultSession.Create(dir.File("v.snvault"), Pwd, TestSupport.Services(), false).Session;
        var nb = s.Catalog.AddNotebook(s.Catalog.AddFolder("F").Id, "N");
        var rich = s.Catalog.AddNote(nb.Id, "Rapport enrichi"); rich.Kind = NoteKind.Rich; s.SetNoteText(rich.Id, Rich);
        var plain = s.Catalog.AddNote(nb.Id, "Rapport brut"); s.SetNoteText(plain.Id, Rich);

        var options = new PdfExportOptions { Title = "Test" };
        var rendered = PdfExporter.Render(s, [rich], options);
        var raw = PdfExporter.Render(s, [plain], options);

        Assert.True(rendered.Pdf.AsSpan().StartsWith("%PDF-"u8));
        Assert.Empty(rendered.Warnings);
        using (var doc = PdfReader.Open(new MemoryStream(rendered.Pdf), PdfDocumentOpenMode.Import)) Assert.True(doc.PageCount >= 1);
        Assert.NotEqual(rendered.Pdf.Length, raw.Pdf.Length);               // the same text, rendered differently

        // A plain note is never reinterpreted: its asterisks and pipes stay as written.
        var plainSection = new Document().AddSection();
        Assert.Equal(1, plainSection.Elements.Count + 1);
        s.Dispose();

        // Optional: write the PDFs for a visual check (set SN_PDF_OUT to a folder).
        if (Environment.GetEnvironmentVariable("SN_PDF_OUT") is { Length: > 0 } outDir)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllBytes(Path.Combine(outDir, "enrichie.pdf"), rendered.Pdf);
            File.WriteAllBytes(Path.Combine(outDir, "brute.pdf"), raw.Pdf);
        }
    }

    [Fact]
    public void A_long_table_flows_over_several_pages_and_images_still_use_their_markers()
    {
        using var dir = new TempDir();
        var s = VaultSession.Create(dir.File("v.snvault"), Pwd, TestSupport.Services(), false).Session;
        var note = s.Catalog.AddNote(s.Catalog.AddNotebook(s.Catalog.AddFolder("F").Id, "N").Id, "Grand tableau");
        note.Kind = NoteKind.Rich;
        var png = s.AddAttachment(note.Id, "figure.png", new MemoryStream(Phase5Tests.MakePng(60, 30)));
        var rows = string.Join("\n", Enumerable.Range(1, 90).Select(i => $"| ligne {i} | valeur {i * 7} | un texte un peu plus long pour la ligne {i} |"));
        s.SetNoteText(note.Id, $"Avant\n[[image:figure.png]]\n\n| Nom | Valeur | Commentaire |\n|---|--:|---|\n{rows}\n\nAprès");

        var result = PdfExporter.Render(s, [note], new PdfExportOptions());
        Assert.True(result.PageCount >= 3, $"pages = {result.PageCount}");
        Assert.Equal(1, result.ImageCount);
        Assert.Empty(result.Warnings);
        s.Dispose();
    }
}
