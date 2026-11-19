using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace TableForge.Export.Fgu;

/// <summary>
/// Reads a written module back and checks it (spec R7), independently of how it was built: the archive, both XML files, field
/// types, record ids, ranges, result cells, links, and the Unique Results fields (key format and order, a key only on one run of
/// rows, never with Basic Card Tables fields, never any used state). An export is only offered for saving when this finds nothing.
/// It is a structural check, not proof that FGU rolls like Gidubba: the conversion's own comparison does that part.
/// </summary>
public static partial class FguModuleValidator
{
    public static IReadOnlyList<string> Validate(byte[] module, string moduleName)
    {
        var errors = new List<string>();
        XDocument definition, db;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(module), ZipArchiveMode.Read);
            var names = zip.Entries.Select(e => e.FullName).ToList();
            if (!names.Order(StringComparer.Ordinal).SequenceEqual(["db.xml", "definition.xml"]))
                errors.Add($"The module holds {string.Join(", ", names)} instead of exactly definition.xml and db.xml.");
            definition = Load(zip, "definition.xml");
            db = Load(zip, "db.xml");
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or NullReferenceException)
        {
            return [$"The module can't be read back: {ex.Message}"];
        }

        if (definition.Root?.Element("name")?.Value != moduleName) errors.Add("definition.xml doesn't name the module.");
        if (definition.Root?.Elements("ruleset").Any() != true) errors.Add("definition.xml names no ruleset.");
        if (db.Descendants("uniqueresults").Any()) errors.Add("db.xml holds used Unique results, which are never exported (M4).");
        if (db.Root?.Element("library")?.Elements().SingleOrDefault()?.Attribute("static")?.Value != "true") errors.Add("db.xml has no library entry.");

        var tables = db.Root?.Element("reference")?.Element("tables");
        if (tables is null) return [.. errors, "db.xml has no reference.tables."];
        var records = tables.Elements().SelectMany(e => e.Name == "category" ? e.Elements() : [e]).ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            var id = record.Name.LocalName;
            if (!NodeName().IsMatch(id)) errors.Add($"The record id \"{id}\" isn't a valid FGU node name (M14).");
            if (!ids.Add(id)) errors.Add($"Two tables have the record id \"{id}\" (E6).");
        }
        foreach (var record in records) Table(record, ids, moduleName, errors);
        return errors;
    }

    private static void Table(XElement table, HashSet<string> ids, string moduleName, List<string> errors)
    {
        var where = $"{table.Name.LocalName} ({table.Element("name")?.Value})";
        void Error(string text) => errors.Add($"{where}: {text}");

        Typed(table, "name", "string", Error);
        Typed(table, "dice", "dice", Error);
        Typed(table, "mod", "number", Error);
        var columns = Typed(table, "resultscols", "number", Error) is { } cols && int.TryParse(cols, out var n) ? n : -1;
        if (columns < 1) Error("resultscols must be a number from 1.");
        for (var i = 1; i <= columns; i++) Typed(table, $"labelcol{i}", "string", Error);
        foreach (var card in (string[])["usecardtable", "cardoptions"])
            if (table.Element(card) is not null) Error($"has the Basic Card Tables field {card} (M15).");

        var rows = table.Element("tablerows")?.Elements().ToList() ?? [];
        if (rows.Count == 0) Error("has no rows.");
        var lastTo = long.MinValue;
        var keyRows = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            void RowError(string text) => Error($"row {row.Name.LocalName} {text}");
            if (row.Name.LocalName != FguModuleWriter.NodeId(r + 1)) RowError("is out of order.");
            if (!int.TryParse(Typed(row, "fromrange", "number", RowError), out var from) || !int.TryParse(Typed(row, "torange", "number", RowError), out var to))
                continue;
            if (to < from) RowError("has a range that runs backwards.");
            if (from <= lastTo) RowError("overlaps the row before it (E5).");
            lastTo = to;

            var cells = row.Element("results")?.Elements().ToList() ?? [];
            if (cells.Count != columns) RowError($"has {cells.Count} result cells for {columns} columns.");
            for (var c = 0; c < cells.Count; c++)
            {
                if (cells[c].Name.LocalName != FguModuleWriter.NodeId(c + 1)) RowError("has result cells out of order (M10).");
                Typed(cells[c], "result", "string", RowError);
                var link = cells[c].Element("resultlink");
                if (link?.Attribute("type")?.Value != "windowreference") { RowError("has a result cell without a resultlink."); continue; }
                var cls = link.Element("class")?.Value ?? "";
                var target = link.Element("recordname")?.Value ?? "";
                if (cls.Length == 0 && target.Length == 0) continue;
                var prefix = "reference.tables.";
                var suffix = "@" + moduleName;
                if (cls != "table" || !target.StartsWith(prefix, StringComparison.Ordinal) || !target.EndsWith(suffix, StringComparison.Ordinal)
                    || !ids.Contains(target[prefix.Length..^suffix.Length]))
                    RowError($"links to \"{target}\", which isn't a table in this module (M12).");
            }

            var unique = row.Element("uniqueresult");
            var keys = row.Element("uniqueresultkeys");
            if (unique is null && keys is null) continue;
            if (unique?.Attribute("type")?.Value != "number" || unique.Value != "1") { RowError("has uniqueresult that isn't the number 1 (M1, M3)."); continue; }
            if (keys?.Attribute("type")?.Value != "string") { RowError("has no uniqueresultkeys string (M2)."); continue; }
            var tokens = keys.Value.Split(' ');
            if (tokens.Any(k => !GidubbaKey().IsMatch(k))) RowError($"has a key that isn't g and 32 lowercase hex digits: \"{keys.Value}\" (M5, E2).");
            if (!tokens.SequenceEqual(tokens.Distinct().Order(StringComparer.Ordinal))) RowError("has keys that aren't single-spaced, ascending and distinct (M6).");
            foreach (var key in tokens.Distinct()) (keyRows.TryGetValue(key, out var list) ? list : keyRows[key] = []).Add(r);
        }
        foreach (var (key, list) in keyRows)
            if (list[^1] - list[0] != list.Count - 1) Error($"the key {key} labels rows that aren't next to each other: a key belongs to one Gidubba row (M7, E3).");
        if (keyRows.Count > 0 != (table.Element("uniqueresultsversion") is not null)) Error("has uniqueresultsversion without Unique rows, or the other way round.");
    }

    private static string? Typed(XElement parent, string name, string type, Action<string> error)
    {
        var field = parent.Element(name);
        if (field is null) { error($"has no {name}."); return null; }
        if (field.Attribute("type")?.Value != type) { error($"has {name} of type \"{field.Attribute("type")?.Value}\", not \"{type}\"."); return null; }
        return field.Value;
    }

    private static XDocument Load(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"{name} is missing.");
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, CheckCharacters = true });
        return XDocument.Load(reader);
    }

    [GeneratedRegex("^[a-z][a-z0-9_-]*$")]
    private static partial Regex NodeName();

    [GeneratedRegex("^g[0-9a-f]{32}$")]
    private static partial Regex GidubbaKey();
}
