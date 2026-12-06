using SecureNote.Core.Markdown;

namespace SecureNote.Tests;

public class MarkdownTests
{
    private const string Eol = "\n";

    /// <summary>Renders runs as [text] for content and &lt;marker&gt; for syntax, with style letters B I S C.</summary>
    private static string Show(string text) => string.Concat(InlineMarkdown.Parse(text).Select(r =>
    {
        var s = text.Substring(r.Start, r.Length);
        if (r.IsMarker) return $"<{s}>";
        var tags = (r.Style.HasFlag(InlineStyle.Bold) ? "B" : "") + (r.Style.HasFlag(InlineStyle.Italic) ? "I" : "")
                   + (r.Style.HasFlag(InlineStyle.Strike) ? "S" : "") + (r.Style.HasFlag(InlineStyle.Code) ? "C" : "");
        return tags.Length == 0 ? s : $"[{tags}:{s}]";
    }));

    // ───────────── inline ─────────────

    // Audit 2026-12, point 5: unmatched openers used to cost O(n²) on one long line.
    [Theory]
    [InlineData("*a ")]
    [InlineData("**a ")]
    [InlineData("~~a ")]
    [InlineData("***a ")]
    public void Long_line_of_unmatched_openers_parses_quickly(string unit)
    {
        var line = string.Concat(Enumerable.Repeat(unit, 300_000));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var runs = InlineMarkdown.Parse(line);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"Parse a pris {sw.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(line.Length, runs.Sum(r => r.Length));   // runs still cover the whole line
        // ("***a ***a" legitimately pairs "**" markers, so only the single-marker cases stay entirely plain.)
        if (!unit.StartsWith("***", StringComparison.Ordinal)) Assert.Equal(line, InlineMarkdown.StripMarkers(line));
    }

    [Fact]
    public void Styles_still_apply_on_a_long_ordinary_line()
    {
        var line = string.Concat(Enumerable.Repeat("du **gras** et de l'*italique* ", 20_000));
        var runs = InlineMarkdown.Parse(line);
        Assert.Equal(40_000, runs.Count(r => !r.IsMarker && r.Style != InlineStyle.None));
    }

    [Theory]
    [InlineData("texte simple", "texte simple")]
    [InlineData("un **gras** ici", "un <**>[B:gras]<**> ici")]
    [InlineData("un *italique* ici", "un <*>[I:italique]<*> ici")]
    [InlineData("***les deux***", "<***>[BI:les deux]<***>")]
    [InlineData("~~barré~~", "<~~>[S:barré]<~~>")]
    [InlineData("du `code` ici", "du <`>[C:code]<`> ici")]
    [InlineData("**gras *et italique* ensemble**", "<**>[B:gras ]<*>[BI:et italique]<*>[B: ensemble]<**>")]
    [InlineData("*a **b** c*", "<*>[I:a ]<**>[BI:b]<**>[I: c]<*>")]
    public void Inline_styles_are_recognised(string input, string expected) => Assert.Equal(expected, Show(input));

    [Theory]
    [InlineData("2 * 3 * 4 = 24")]          // delimiters next to spaces do not open or close
    [InlineData("**non fermé")]
    [InlineData("* seul")]
    [InlineData("a ** b ** c")]
    [InlineData("snake_case_name et _souligné_")]  // underscores are not emphasis
    [InlineData("`non fermé")]
    public void Ambiguous_text_stays_plain(string input) => Assert.Equal(input, Show(input));

    [Fact]
    public void Escapes_code_spans_and_strip_markers()
    {
        Assert.Equal("a * b * c", InlineMarkdown.StripMarkers(@"a \* b \* c"));
        Assert.Equal("**pas gras**", InlineMarkdown.StripMarkers("`**pas gras**`"));
        Assert.Equal("gras et italique", InlineMarkdown.StripMarkers("**gras** et *italique*"));
        Assert.Equal("a|b", InlineMarkdown.StripMarkers(@"a\|b"));
        Assert.Equal("<`>[C:x]<`>", Show("`x`"));
        var runs = InlineMarkdown.Parse("a **b** c");
        Assert.Equal(9, runs.Sum(r => r.Length));                     // contiguous: every character belongs to a run
        for (int i = 1; i < runs.Count; i++) Assert.Equal(runs[i - 1].End, runs[i].Start);
    }

    // ───────────── blocks ─────────────

    [Fact]
    public void Lines_are_classified()
    {
        var doc = MarkdownParser.Parse(string.Join("\n",
            "# Titre", "## Sous-titre", "texte", "", "- puce", "  - sous-puce", "1. un", "2) deux", "- [ ] à faire", "- [x] fait",
            "> citation", "---", "```", "# pas un titre", "```", "*italique* et pas une puce"));
        var kinds = doc.Lines.Select(l => l.Kind).ToList();
        Assert.Equal([LineKind.Heading, LineKind.Heading, LineKind.Text, LineKind.Blank, LineKind.Bullet, LineKind.Bullet, LineKind.Numbered,
            LineKind.Numbered, LineKind.Task, LineKind.Task, LineKind.Quote, LineKind.Rule, LineKind.Fence, LineKind.Code, LineKind.Fence, LineKind.Text], kinds);
        Assert.Equal((1, 2), (doc.Lines[0].Level, doc.Lines[1].Level));
        Assert.Equal((0, 1), (doc.Lines[4].Level, doc.Lines[5].Level));
        Assert.True(doc.Lines[9].Checked);
        Assert.False(doc.Lines[8].Checked);
        Assert.Equal(2, doc.Lines[7].Number);
        Assert.Equal("Titre", doc.LineText(0)[doc.Lines[0].ContentStart..]);
        Assert.Equal("fait", doc.LineText(9)[doc.Lines[9].ContentStart..]);
        Assert.Single(doc.Blocks.OfType<MdCodeBlock>());
    }

    [Fact]
    public void Line_splitting_handles_every_terminator_and_offsets_match()
    {
        var text = "a\r\nb\nc\rd";
        var doc = MarkdownParser.Parse(text);
        Assert.Equal(["a", "b", "c", "d"], Enumerable.Range(0, doc.Lines.Count).Select(doc.LineText));
        Assert.Equal(4, MarkdownParser.Parse("x\ny\n\nz").Lines.Count - 0);
        Assert.Equal(2, MarkdownParser.Parse("x\n").Lines.Count);      // trailing break: a last empty line, like the editor
        Assert.Single(MarkdownParser.Parse("").Lines);
        Assert.Equal(2, doc.LineAt(text.IndexOf('c', StringComparison.Ordinal)));
    }

    [Fact]
    public void Tables_are_detected_with_alignment_escaped_pipes_and_missing_outer_pipes()
    {
        var doc = MarkdownParser.Parse(string.Join("\n",
            "avant", "", "| Nom | Qté | Prix |", "|:--|:-:|--:|", "| a\\|b | 2 | 3,50 |", "| c | 4 |", "", "après"));
        var table = Assert.Single(doc.Blocks.OfType<MdTableBlock>());
        Assert.Equal((2, 5), (table.FirstLine, table.LastLine));
        Assert.Equal(["Nom", "Qté", "Prix"], table.Table.Header);
        Assert.Equal([ColumnAlign.Left, ColumnAlign.Center, ColumnAlign.Right], table.Table.Align);
        Assert.Equal(["a\\|b", "2", "3,50"], table.Table.Rows[0]);
        Assert.Equal(["c", "4", ""], table.Table.Rows[1]);              // short row padded
        Assert.Equal([LineKind.TableHeader, LineKind.TableSeparator, LineKind.TableRow, LineKind.TableRow], doc.Lines.Skip(2).Take(4).Select(l => l.Kind));
        Assert.Equal(LineKind.Text, doc.Lines[7].Kind);

        var bare = Assert.Single(MarkdownParser.Parse("a | b\n--|--\n1 | 2").Blocks.OfType<MdTableBlock>());
        Assert.Equal(["a", "b"], bare.Table.Header);
        Assert.Equal(["1", "2"], bare.Table.Rows[0]);
    }

    [Theory]
    [InlineData("une | barre\ntexte suivant")]                   // no separator line
    [InlineData("| a | b |\n|---|\n| 1 | 2 |")]                  // separator with a different number of columns
    [InlineData("a\n---\nb")]                                    // a rule, not a table
    public void Text_with_pipes_is_not_always_a_table(string text) => Assert.Empty(MarkdownParser.Parse(text).Blocks.OfType<MdTableBlock>());

    // ───────────── editing: inline ─────────────

    private static string Edit(string text, TextEdit? e) => e is { } edit ? edit.ApplyTo(text) : text;

    [Theory]
    [InlineData("un mot ici", 3, 3, "**", "un **mot** ici")]
    [InlineData("**mot**", 2, 3, "**", "mot")]                    // markers outside the selection
    [InlineData("**mot**", 0, 7, "**", "mot")]                    // markers inside the selection
    [InlineData("un mot ici", 5, 0, "**", "un **mot** ici")]      // no selection: the word at the caret
    [InlineData("un  ici", 3, 0, "**", "un **** ici")]            // no word: an empty pair
    [InlineData("**mot**", 2, 3, "*", "***mot***")]               // italic added to bold
    [InlineData("***mot***", 3, 3, "*", "**mot**")]               // italic removed from bold-italic
    [InlineData("***mot***", 3, 3, "**", "*mot*")]                // bold removed from bold-italic
    [InlineData("*mot*", 1, 3, "**", "***mot***")]                // bold added to italic
    [InlineData("**mot**", 2, 3, "~~", "**~~mot~~**")]             // another style goes inside the bold span
    [InlineData("a b", 0, 3, "`", "`a b`")]
    [InlineData("`code`", 1, 4, "`", "code")]
    public void Inline_toggle(string text, int start, int length, string marker, string expected) =>
        Assert.Equal(expected, Edit(text, MarkdownEditing.ToggleInline(text, start, length, marker)));

    [Fact]
    public void Toggling_twice_restores_the_text_and_keeps_the_selection_on_the_word()
    {
        const string text = "une phrase d'exemple";
        var on = MarkdownEditing.ToggleInline(text, 4, 6, "**")!.Value;
        var bold = on.ApplyTo(text);
        Assert.Equal("une **phrase** d'exemple", bold);
        Assert.Equal("phrase", bold.Substring(on.SelectionStart, on.SelectionLength));
        var off = MarkdownEditing.ToggleInline(bold, on.SelectionStart, on.SelectionLength, "**")!.Value;
        Assert.Equal(text, off.ApplyTo(bold));
        Assert.Equal("phrase", text.Substring(off.SelectionStart, off.SelectionLength));
    }

    [Fact]
    public void Inline_toggle_on_several_lines_formats_each_line_and_skips_blank_ones()
    {
        const string text = "premier\n\n  second  \ntroisième";
        var result = Edit(text, MarkdownEditing.ToggleInline(text, 0, text.Length, "**"));
        Assert.Equal("**premier**\n\n  **second**  \n**troisième**", result);
        var back = Edit(result, MarkdownEditing.ToggleInline(result, 0, result.Length, "**"));
        Assert.Equal(text, back);
        Assert.Null(MarkdownEditing.ToggleInline("   \n  ", 0, 6, "**"));
    }

    // ───────────── editing: lines ─────────────

    [Fact]
    public void List_prefixes_are_added_replaced_numbered_and_removed()
    {
        const string text = "alpha\nbeta\n\ngamma";
        var bullets = Edit(text, MarkdownEditing.ToggleLinePrefix(text, 0, text.Length, LinePrefix.Bullet));
        Assert.Equal("- alpha\n- beta\n\n- gamma", bullets);
        Assert.Equal("1. alpha\n2. beta\n\n3. gamma", Edit(bullets, MarkdownEditing.ToggleLinePrefix(bullets, 0, bullets.Length, LinePrefix.Numbered)));
        Assert.Equal("- [ ] alpha\n- [ ] beta\n\n- [ ] gamma", Edit(bullets, MarkdownEditing.ToggleLinePrefix(bullets, 0, bullets.Length, LinePrefix.Task)));
        Assert.Equal("> alpha\n> beta\n\n> gamma", Edit(bullets, MarkdownEditing.ToggleLinePrefix(bullets, 0, bullets.Length, LinePrefix.Quote)));
        Assert.Equal(text, Edit(bullets, MarkdownEditing.ToggleLinePrefix(bullets, 0, bullets.Length, LinePrefix.Bullet)));
        // a checked task counts as a task, so toggling tasks removes it
        Assert.Equal("fait", Edit("- [x] fait", MarkdownEditing.ToggleLinePrefix("- [x] fait", 0, 0, LinePrefix.Task)));
    }

    [Fact]
    public void Line_prefix_acts_on_the_caret_line_or_the_selected_lines_only_and_keeps_indentation()
    {
        const string text = "un\ndeux\ntrois";
        Assert.Equal("un\n- deux\ntrois", Edit(text, MarkdownEditing.ToggleLinePrefix(text, 4, 0, LinePrefix.Bullet)));
        Assert.Equal("- un\n- deux\ntrois", Edit(text, MarkdownEditing.ToggleLinePrefix(text, 0, 4, LinePrefix.Bullet)));   // selection ends at the start of line 3
        Assert.Equal("  - niché", Edit("  niché", MarkdownEditing.ToggleLinePrefix("  niché", 0, 0, LinePrefix.Bullet)));
        Assert.Equal("1. ", Edit("", MarkdownEditing.ToggleLinePrefix("", 0, 0, LinePrefix.Numbered)));
    }

    [Fact]
    public void Line_prefix_leaves_table_rows_and_code_untouched()
    {
        const string text = "| a | b |\n|---|---|\n| 1 | 2 |\n\n```\ncode\n```";
        Assert.Null(MarkdownEditing.ToggleLinePrefix(text, 0, 20, LinePrefix.Bullet));
        Assert.Null(MarkdownEditing.ToggleLinePrefix(text, 33, 0, LinePrefix.Bullet));
        Assert.Null(MarkdownEditing.SetHeading(text, 0, 2));
    }

    [Theory]
    [InlineData("texte", 2, "## texte")]
    [InlineData("# titre", 2, "## titre")]
    [InlineData("## titre", 2, "titre")]                          // same level again removes it
    [InlineData("- puce", 2, "## puce")]
    [InlineData("texte", 0, "texte")]
    public void Heading_levels(string text, int level, string expected)
    {
        var edit = MarkdownEditing.SetHeading(text, 0, level);
        Assert.Equal(expected, Edit(text, edit));
    }

    [Fact]
    public void Indent_and_outdent_and_clear_formatting()
    {
        Assert.Equal("  - a\n  - b", Edit("- a\n- b", MarkdownEditing.Indent("- a\n- b", 0, 7, 1)));
        Assert.Equal("- a\n- b", Edit("  - a\n  - b", MarkdownEditing.Indent("  - a\n  - b", 0, 11, -1)));
        Assert.Null(MarkdownEditing.Indent("- a", 0, 0, -1));
        Assert.Equal("Titre gras et italique\nitem barré", Edit("## Titre **gras** et *italique*\n- item ~~barré~~",
            MarkdownEditing.ClearFormatting("## Titre **gras** et *italique*\n- item ~~barré~~", 0, 45)));
        Assert.Null(MarkdownEditing.ClearFormatting("simple", 0, 6));
        Assert.Null(MarkdownEditing.ClearFormatting("| **a** |\n|---|", 0, 14));   // table rows are left alone
    }

    [Fact]
    public void Rule_is_inserted_as_its_own_block()
    {
        Assert.Equal("avant\n\n---\n\naprès", Edit("avant\naprès", MarkdownEditing.InsertRule("avant\naprès", 2, Eol)));
        Assert.Equal("avant\n\n---", Edit("avant", MarkdownEditing.InsertRule("avant", 5, Eol)));
        Assert.Equal("avant\n\n---\n\naprès", Edit("avant\n\naprès", MarkdownEditing.InsertRule("avant\n\naprès", 6, Eol)));
    }

    // ───────────── tables ─────────────

    [Fact]
    public void A_new_table_is_aligned_and_selects_the_first_header()
    {
        const string text = "avant\naprès";
        var edit = MarkdownTables.InsertNew(text, 2, 3, 2, Eol);
        var result = edit.ApplyTo(text);
        Assert.Equal("avant\n\n| Colonne 1 | Colonne 2 | Colonne 3 |\n| --------- | --------- | --------- |\n|           |           |           |\n|           |           |           |\n\naprès", result);
        Assert.Equal("Colonne 1", result.Substring(edit.SelectionStart, edit.SelectionLength));
        Assert.Single(MarkdownParser.Parse(result).Blocks.OfType<MdTableBlock>());
        Assert.Equal(20, MarkdownTables.New(99, 0).Columns);
        Assert.Equal(1, MarkdownTables.New(0, 0).Columns);
    }

    [Fact]
    public void Format_aligns_columns_keeps_alignment_and_counts_wide_characters()
    {
        const string text = "|a|bbbb|c|\n|:-|:-:|-:|\n|longue cellule|x|12|\n|日本|é|3|";
        var result = Edit(text, MarkdownTables.Apply(text, 0, TableOp.Format, Eol, out var error));
        Assert.Null(error);
        var lines = result.Split('\n');
        // columns: 14 (left), 4 (centred), 3 (right: the minimum width)
        Assert.Equal("| a" + new string(' ', 13) + " | bbbb |   c |", lines[0]);
        Assert.Equal("| :" + new string('-', 13) + " | :--: | --: |", lines[1]);
        Assert.Equal("| longue cellule |  x   |  12 |", lines[2]);
        Assert.Equal("| 日本" + new string(' ', 11) + "|  é   |   3 |", lines[3]);   // 日本 is 4 cells wide, so 10 spaces of padding
        Assert.Equal(lines[0].Length, lines[1].Length);
        // idempotent
        Assert.Equal(result, Edit(result, MarkdownTables.Apply(result, 0, TableOp.Format, Eol, out _)));
    }

    [Fact]
    public void Rows_and_columns_are_added_and_deleted_at_the_caret_with_the_caret_following()
    {
        const string table = "| A | B |\n| --- | --- |\n| 1 | 2 |\n| 3 | 4 |";
        var doc = MarkdownParser.Parse(table);
        int Offset(int line, int col) => doc.Lines[line].Start + col;

        var addRow = MarkdownTables.Apply(table, Offset(2, 2), TableOp.AddRow, Eol, out _)!.Value;
        var withRow = addRow.ApplyTo(table);
        Assert.Equal(["| A   | B   |", "| --- | --- |", "| 1   | 2   |", "|     |     |", "| 3   | 4   |"], withRow.Split('\n'));
        Assert.Equal(withRow.IndexOf("|     |     |", StringComparison.Ordinal) + 2, addRow.SelectionStart);   // caret in the new row's first cell

        var addHeaderRow = MarkdownTables.Apply(table, Offset(0, 2), TableOp.AddRow, Eol, out _)!.Value.ApplyTo(table);
        Assert.Equal(["| A   | B   |", "| --- | --- |", "|     |     |", "| 1   | 2   |", "| 3   | 4   |"], addHeaderRow.Split('\n'));

        var addCol = MarkdownTables.Apply(table, Offset(2, 2), TableOp.AddColumn, Eol, out _)!.Value.ApplyTo(table);
        Assert.Equal("| A   | Colonne 3 | B   |", addCol.Split('\n')[0]);
        Assert.Equal(3, Assert.Single(MarkdownParser.Parse(addCol).Blocks.OfType<MdTableBlock>()).Table.Columns);

        var delRow = MarkdownTables.Apply(table, Offset(2, 2), TableOp.DeleteRow, Eol, out _)!.Value.ApplyTo(table);
        Assert.Equal(["| A   | B   |", "| --- | --- |", "| 3   | 4   |"], delRow.Split('\n'));
        var delCol = MarkdownTables.Apply(table, Offset(3, 7), TableOp.DeleteColumn, Eol, out _)!.Value.ApplyTo(table);
        Assert.Equal(["| A   |", "| --- |", "| 1   |", "| 3   |"], delCol.Split('\n'));
    }

    [Fact]
    public void Alignment_applies_to_the_caret_column()
    {
        const string table = "| A | B |\n| --- | --- |\n| 1 | 2 |";
        var right = MarkdownTables.Apply(table, table.IndexOf('B', StringComparison.Ordinal), TableOp.AlignRight, Eol, out _)!.Value.ApplyTo(table);
        Assert.Equal("| --- | --: |", right.Split('\n')[1]);
        var center = MarkdownTables.Apply(right, 3, TableOp.AlignCenter, Eol, out _)!.Value.ApplyTo(right);
        Assert.Equal("| :-: | --: |", center.Split('\n')[1]);
        Assert.Equal([ColumnAlign.Center, ColumnAlign.Right], Assert.Single(MarkdownParser.Parse(center).Blocks.OfType<MdTableBlock>()).Table.Align);
    }

    [Fact]
    public void Table_operations_explain_why_they_refuse()
    {
        const string table = "| A |\n| --- |\n| 1 |";
        Assert.Null(MarkdownTables.Apply("pas un tableau", 3, TableOp.Format, Eol, out var error));
        Assert.Contains("curseur dans un tableau", error, StringComparison.Ordinal);
        Assert.Null(MarkdownTables.Apply(table, 2, TableOp.DeleteRow, Eol, out error));
        Assert.Contains("en-tête", error, StringComparison.Ordinal);
        Assert.Null(MarkdownTables.Apply(table, 2, TableOp.DeleteColumn, Eol, out error));
        Assert.Contains("au moins une colonne", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Table_edits_use_the_notes_line_endings_and_leave_the_rest_of_the_text_alone()
    {
        const string text = "avant\r\n\r\n| a | b |\r\n|---|---|\r\n| 1 | 2 |\r\n\r\naprès";
        var result = Edit(text, MarkdownTables.Apply(text, 12, TableOp.AddRow, "\r\n", out _));
        Assert.StartsWith("avant\r\n\r\n| a   | b   |\r\n", result, StringComparison.Ordinal);
        Assert.EndsWith("\r\n\r\naprès", result, StringComparison.Ordinal);
        Assert.DoesNotContain("\n\n", result.Replace("\r\n", "\u0001", StringComparison.Ordinal), StringComparison.Ordinal);   // no bare LF introduced
    }
}
