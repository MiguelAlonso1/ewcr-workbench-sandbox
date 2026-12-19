using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Workbench;

internal static class ReportExport
{
    private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Content = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static string Csv(List<string> headers, List<object?[]> rows)
    {
        static string Quote(object? value)
        {
            var text = ReportData.Display(value);
            if (value is string && text.TrimStart() is { Length: > 0 } trimmed && "=+-@".Contains(trimmed[0]))
                text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
        var csv = new StringBuilder("\uFEFF");
        csv.AppendLine(string.Join(",", headers.Select(Quote)));
        foreach (var row in rows) csv.AppendLine(string.Join(",", row.Select(Quote)));
        return DataUrl("text/csv;charset=utf-8", Encoding.UTF8.GetBytes(csv.ToString()));
    }

    public static string Excel(List<string> headers, List<int> widths, List<object?[]> rows, (string Key, string Value)[] info)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, XElement xml)
            {
                using var part = zip.CreateEntry(path).Open();
                xml.Save(part);
            }
            void AddText(string path, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                writer.Write(content);
            }
            XElement Link(string id, string type, string path) => new(PackageRel + "Relationship",
                new XAttribute("Id", id), new XAttribute("Type", OfficeRel + "/" + type), new XAttribute("Target", path));
            XElement Override(string path, string type) => new(Content + "Override",
                new XAttribute("PartName", path), new XAttribute("ContentType", $"application/vnd.openxmlformats-officedocument.spreadsheetml.{type}+xml"));
            XElement WorkbookSheet(string name, int id) => new(Sheet + "sheet",
                new XAttribute("name", name), new XAttribute("sheetId", id), new XAttribute(XName.Get("id", OfficeRel), $"rId{id}"));
            Add("[Content_Types].xml", new(Content + "Types",
                new XElement(Content + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(Content + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                Override("/xl/workbook.xml", "sheet.main"), Override("/xl/styles.xml", "styles"),
                Override("/xl/worksheets/sheet1.xml", "worksheet"), Override("/xl/worksheets/sheet2.xml", "worksheet")));
            Add("_rels/.rels", new(PackageRel + "Relationships", Link("rId1", "officeDocument", "xl/workbook.xml")));
            Add("xl/workbook.xml", new(Sheet + "workbook",
                new XElement(Sheet + "sheets", WorkbookSheet("Results", 1), WorkbookSheet("Report info", 2))));
            Add("xl/_rels/workbook.xml.rels", new(PackageRel + "Relationships",
                Link("rId1", "worksheet", "worksheets/sheet1.xml"), Link("rId2", "worksheet", "worksheets/sheet2.xml"), Link("rId3", "styles", "styles.xml")));
            Add("xl/worksheets/sheet1.xml", Worksheet(headers, widths, rows));
            Add("xl/worksheets/sheet2.xml", Worksheet(["Property", "Value"], [160, 650], info.Select(x => new object?[] { x.Key, x.Value }).ToList()));
            AddText("xl/styles.xml", """
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <numFmts count="1"><numFmt numFmtId="164" formatCode="yyyy-mm-dd"/></numFmts>
                  <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts>
                  <fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>
                  <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
                  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="3"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs>
                  <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """);
        }
        return DataUrl("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", stream.ToArray());
    }

    private static XElement Worksheet(List<string> headers, List<int> widths, List<object?[]> rows)
    {
        var data = new XElement(Sheet + "sheetData", Row(1, headers.Cast<object?>(), true));
        for (var i = 0; i < rows.Count; i++) data.Add(Row(i + 2, rows[i], false));
        return new XElement(Sheet + "worksheet",
            new XElement(Sheet + "sheetViews",
                new XElement(Sheet + "sheetView", new XAttribute("workbookViewId", 0),
                    new XElement(Sheet + "pane", new XAttribute("ySplit", 1), new XAttribute("topLeftCell", "A2"),
                        new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen")))),
            new XElement(Sheet + "cols", widths.Select((width, i) => new XElement(Sheet + "col",
                new XAttribute("min", i + 1), new XAttribute("max", i + 1),
                new XAttribute("width", Math.Clamp(width / 7, 8, 125)), new XAttribute("customWidth", 1)))),
            data, new XElement(Sheet + "autoFilter", new XAttribute("ref", $"A1:{Letter(headers.Count)}{rows.Count + 1}")));
    }

    private static XElement Row(int number, IEnumerable<object?> values, bool header) =>
        new(Sheet + "row", new XAttribute("r", number), values.Select((value, i) => Cell(Letter(i + 1) + number, value, header)));

    private static XElement Cell(string address, object? value, bool header)
    {
        var cell = new XElement(Sheet + "c", new XAttribute("r", address));
        if (header) cell.SetAttributeValue("s", 1);
        if (value is null) return cell;
        if (value is string text)
        {
            var safe = string.Concat(text.EnumerateRunes().Where(r => r.Value > char.MaxValue || XmlConvert.IsXmlChar((char)r.Value)));
            cell.SetAttributeValue("t", "inlineStr");
            cell.Add(new XElement(Sheet + "is", new XElement(Sheet + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), safe)));
            return cell;
        }
        if (value is DateTime date)
        {
            cell.SetAttributeValue("s", 2);
            value = date.ToOADate();
        }
        if (value is bool bit)
        {
            cell.SetAttributeValue("t", "b");
            value = bit ? 1 : 0;
        }
        cell.Add(new XElement(Sheet + "v", Convert.ToString(value, CultureInfo.InvariantCulture)));
        return cell;
    }

    private static string Letter(int index)
    {
        var result = "";
        while (index > 0)
        {
            index--;
            result = (char)('A' + index % 26) + result;
            index /= 26;
        }
        return result;
    }
    private static string DataUrl(string type, byte[] bytes) => $"data:{type};base64,{Convert.ToBase64String(bytes)}";
}
