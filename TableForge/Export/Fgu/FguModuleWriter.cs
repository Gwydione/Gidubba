using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace TableForge.Export.Fgu;

/// <summary>
/// Writes a Fantasy Grounds Unity module: a ZIP holding <c>definition.xml</c> and <c>db.xml</c> at its root (the layout of the
/// official "Module – Data Files" page and of FGU's own read-only export, P1 §1). Tables go to <c>reference.tables</c> under
/// <c>&lt;reference static="true"&gt;</c>, read-only in every campaign (spec R2), one <c>&lt;category&gt;</c> per folder. Only
/// the content decides the bytes: the same tables and settings always give the same file.
/// </summary>
public static class FguModuleWriter
{
    public const string RootVersion = "4.7";
    public const string DataVersion = "20241002";
    public const string Release = "1|CoreRPG:8";

    /// <summary>Every file in the module carries this date, so an unchanged export is byte for byte the same.</summary>
    public static readonly DateTimeOffset Timestamp = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static byte[] Write(FguExportSettings settings, IReadOnlyList<FguTable> tables)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "definition.xml", Definition(settings));
            Add(zip, "db.xml", Database(settings.ModuleName, settings.Category, tables));
        }
        return stream.ToArray();
    }

    private static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = Timestamp;
        using var output = entry.Open();
        output.Write(bytes);
    }

    public static byte[] Definition(FguExportSettings settings) => Xml(w =>
    {
        Root(w);
        w.WriteElementString("name", settings.ModuleName);
        w.WriteElementString("displayname", settings.ModuleName);
        w.WriteElementString("category", settings.Category);
        w.WriteElementString("author", settings.Author);
        foreach (var ruleset in settings.Rulesets) w.WriteElementString("ruleset", ruleset);
        w.WriteEndElement();
    });

    public static byte[] Database(string moduleName, string libraryCategory, IReadOnlyList<FguTable> tables) => Xml(w =>
    {
        Root(w);
        w.WriteStartElement("library");
        var node = FguNames.LibraryNode(moduleName);
        w.WriteStartElement(node);
        w.WriteAttributeString("static", "true");
        Leaf(w, "categoryname", "string", libraryCategory);
        Leaf(w, "name", "string", node);
        w.WriteStartElement("entries");
        w.WriteStartElement("table");
        w.WriteStartElement("librarylink");
        w.WriteAttributeString("type", "windowreference");
        w.WriteElementString("class", "reference_list");
        w.WriteElementString("recordname", "..");
        w.WriteEndElement();
        Leaf(w, "name", "string", "Tables");
        Leaf(w, "recordtype", "string", "table");
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteStartElement("reference");
        w.WriteAttributeString("static", "true");
        w.WriteStartElement("tables");
        // Unfiled tables first, then one category per folder in the order the folders first appear.
        foreach (var table in tables.Where(t => t.Category is null)) Table(w, table);
        foreach (var group in tables.Where(t => t.Category is not null).GroupBy(t => t.Category!, StringComparer.Ordinal))
        {
            w.WriteStartElement("category");
            w.WriteAttributeString("name", group.Key);
            w.WriteAttributeString("baseicon", "0");
            w.WriteAttributeString("decalicon", "0");
            foreach (var table in group) Table(w, table);
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    private static void Table(XmlWriter w, FguTable table)
    {
        w.WriteStartElement(table.RecordId);
        if (table.Description.Length > 0) Leaf(w, "description", "string", table.Description);
        Leaf(w, "dice", "dice", table.Dice);
        for (var i = 0; i < table.Labels.Count; i++) Leaf(w, $"labelcol{i + 1}", "string", table.Labels[i]);
        Leaf(w, "locked", "number", "1");
        Leaf(w, "mod", "number", Number(table.Modifier));
        Leaf(w, "name", "string", table.Name);
        if (table.Notes.Count > 0)
        {
            w.WriteStartElement("notes");
            w.WriteAttributeString("type", "formattedtext");
            foreach (var paragraph in table.Notes) w.WriteElementString("p", paragraph);
            w.WriteEndElement();
        }
        Leaf(w, "resultscols", "number", Number(table.Labels.Count));
        w.WriteStartElement("tablerows");
        for (var r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            w.WriteStartElement(NodeId(r + 1));
            Leaf(w, "fromrange", "number", Number(row.From));
            w.WriteStartElement("results");
            for (var c = 0; c < row.Cells.Count; c++)
            {
                w.WriteStartElement(NodeId(c + 1));
                Leaf(w, "result", "string", row.Cells[c].Text);
                w.WriteStartElement("resultlink");
                w.WriteAttributeString("type", "windowreference");
                if (row.Cells[c].LinkRecord is { } record)
                {
                    w.WriteElementString("class", "table");
                    w.WriteElementString("recordname", record);
                }
                else
                {
                    w.WriteStartElement("class");
                    w.WriteEndElement();
                    w.WriteStartElement("recordname");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();
            Leaf(w, "torange", "number", Number(row.To));
            if (row.IsUnique)
            {
                Leaf(w, "uniqueresult", "number", "1");
                Leaf(w, "uniqueresultkeys", "string", string.Join(" ", row.UniqueKeys));
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
        if (table.HasUniqueRows) Leaf(w, "uniqueresultsversion", "number", "1");
        w.WriteEndElement();
    }

    /// <summary>A row or result cell node name: <c>id-00001</c>. Zero-padded, because CoreRPG orders columns by name (spec M10).</summary>
    public static string NodeId(int n) => "id-" + n.ToString("D5", CultureInfo.InvariantCulture);

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static void Root(XmlWriter w)
    {
        w.WriteStartElement("root");
        w.WriteAttributeString("version", RootVersion);
        w.WriteAttributeString("dataversion", DataVersion);
        w.WriteAttributeString("release", Release);
    }

    private static void Leaf(XmlWriter w, string name, string type, string value)
    {
        w.WriteStartElement(name);
        w.WriteAttributeString("type", type);
        w.WriteString(value);
        w.WriteEndElement();
    }

    private static byte[] Xml(Action<XmlWriter> write)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "\t",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.None,
            CheckCharacters = true,
        };
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
        {
            writer.WriteStartDocument();
            write(writer);
            writer.WriteEndDocument();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }
}
