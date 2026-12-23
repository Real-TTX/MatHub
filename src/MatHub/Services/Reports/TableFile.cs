using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace MatHub.Services.Reports;

/// <summary>A table as a file: Excel (.xlsx, written directly: a workbook is a zip of XML) or CSV. Cells are text, numbers, dates (UTC → the zone of the person) and yes/no.</summary>
public static class TableFile
{
    public const string ExcelType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static byte[] Csv(IReadOnlyList<string> heads, IEnumerable<IReadOnlyList<object?>> rows, Func<object?, string> show)
    {
        var sb = new StringBuilder();
        void Line(IEnumerable<string> cells) => sb.AppendJoin(';', cells.Select(Cell)).Append("\r\n");
        Line(heads);
        foreach (var r in rows)
        {
            Line(r.Select(show));
        }

        // the byte order mark: Excel reads the umlauts
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    /// <summary>A cell of CSV; a text that starts like a formula gets an apostrophe, so a program name from a client cannot run in Excel.</summary>
    public static string Cell(string text)
    {
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0]) && !double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out _))
        {
            text = "'" + text;
        }

        return text.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
    }

    public static byte[] Excel(string sheet, IReadOnlyList<string> heads, IReadOnlyList<IReadOnlyList<object?>> rows, Func<DateTime, DateTime> local, Func<object?, string> show)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Part(string name, Action<TextWriter> write)
            {
                using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n");
                write(w);
            }

            var name = new string(sheet.Where(c => !"[]:*?/\\'".Contains(c)).Take(31).ToArray()).Trim();
            Part("[Content_Types].xml", w => w.Write("""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>"""));
            Part("_rels/.rels", w => w.Write("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>"""));
            Part("xl/_rels/workbook.xml.rels", w => w.Write("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>"""));
            Part("xl/workbook.xml", w => w.Write($"""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{SecurityElement.Escape(name.Length == 0 ? "MatHub" : name)}" sheetId="1" r:id="rId1"/></sheets></workbook>"""));
            // the styles: 0 plain, 1 bold (the head), 2 date and time, 3 date
            Part("xl/styles.xml", w => w.Write("""<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="4"><xf/><xf fontId="1" applyFont="1"/><xf numFmtId="22" applyNumberFormat="1"/><xf numFmtId="14" applyNumberFormat="1"/></cellXfs></styleSheet>"""));
            Part("xl/worksheets/sheet1.xml", w =>
            {
                w.Write("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>""");
                for (var i = 0; i < heads.Count; i++)
                {
                    var width = Math.Clamp(rows.Take(200).Select(r => show(r[i]).Length).Append(heads[i].Length).Max() + 2, 8, 60);
                    w.Write($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{width}\" customWidth=\"1\"/>");
                }

                w.Write("</cols><sheetData>");
                void Text(string text, int style) => w.Write($"<c t=\"inlineStr\" s=\"{style}\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(new string(text.Where(c => c >= ' ' || c is '\n' or '\t').ToArray()))}</t></is></c>");
                w.Write("<row>");
                foreach (var h in heads)
                {
                    Text(h, 1);
                }

                w.Write("</row>");
                foreach (var r in rows)
                {
                    w.Write("<row>");
                    foreach (var cell in r)
                    {
                        switch (cell)
                        {
                            case null:
                                w.Write("<c/>");
                                break;
                            case int or long or double or decimal:
                                w.Write($"<c><v>{Convert.ToString(cell, CultureInfo.InvariantCulture)}</v></c>");
                                break;
                            case DateTime d:
                                w.Write($"<c s=\"2\"><v>{local(d).ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>");
                                break;
                            case DateOnly d:
                                w.Write($"<c s=\"3\"><v>{d.ToDateTime(TimeOnly.MinValue).ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>");
                                break;
                            default:
                                Text(show(cell), 0);
                                break;
                        }
                    }

                    w.Write("</row>");
                }

                w.Write("</sheetData></worksheet>");
            });
        }

        return stream.ToArray();
    }
}
