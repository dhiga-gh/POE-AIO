using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LibBundle3;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// The game's own data tables (data/balance/*.datc64 in Bundles2), read at launch with LibGGPK3 and decoded with the community's schema
/// (external/dat-schema/schema.min.json, MIT). Dillon 12-06 07:43: "Quite honestly, I'd prefer if we can to pull it from the game files on launch, rather
/// than have to scrape PUE 2DB. ... because we're gonna have to care about that on the day of."
/// Read-only: the index and every bundle are opened for reading and shared (the running game keeps them open), the same way tools/GameDataProof
/// proved on 12-06; nothing here can write a game file (<see cref="ReadOnlyBundles"/> refuses).
/// </summary>
public sealed class GameTables : IDisposable
{
    readonly LibBundle3.Index _index;
    readonly Dictionary<string, JsonElement> _schema;
    readonly JsonDocument _schemaDoc;

    GameTables(LibBundle3.Index index, JsonDocument schemaDoc, Dictionary<string, JsonElement> schema)
    {
        _index = index;
        _schemaDoc = schemaDoc;
        _schema = schema;
    }

    /// <summary>The game's index file: what the cache is keyed by (its size and time change with every patch).</summary>
    public static string IndexFile(GameInstall game) => Path.Combine(game.Folder, "Bundles2", "_.index.bin");

    /// <summary>
    /// Where a newer schema is put on patch day: the data folder's dat-schema\schema.min.json. It needs no rebuild of the app - the newest schema of
    /// the three places is used (<see cref="SchemaFile"/>).
    /// </summary>
    public static string PatchSchemaFile => Paths.Data("dat-schema", "schema.min.json");

    /// <summary>The last <see cref="SchemaFile"/>'s choice, for the log: the file used and every file found, with their "createdAt".</summary>
    public static string SchemaChoice { get; private set; } = "";

    /// <summary>
    /// The schema file: of the data folder's dat-schema\schema.min.json (<see cref="PatchSchemaFile"/>), the one beside the app (copied there by the
    /// build, so the packaged folder he gives his friend has it) and external/dat-schema/schema.min.json in a folder above the app (running from the
    /// repo), the one whose own "createdAt" (seconds since 1970) is newest. Null when none is there.
    /// CLAUDE-CHOICE(schema-tie-order): on an equal createdAt the earlier place wins (data folder, beside the app, external/); a file whose createdAt
    /// cannot be read counts as the oldest | IMPLIES: a broken schema dropped in the data folder is used only when it is the only one found.
    /// </summary>
    public static string? SchemaFile()
    {
        var places = new List<string> { PatchSchemaFile, Path.Combine(AppContext.BaseDirectory, "dat-schema", "schema.min.json") };
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "external", "dat-schema", "schema.min.json");
            if (File.Exists(p)) { places.Add(p); break; }
        }
        string? best = null;
        var bestAt = long.MinValue;
        var found = new List<string>();
        foreach (var f in places)
        {
            if (!File.Exists(f)) continue;
            var at = CreatedAt(f);
            found.Add($"{f} ({Created(at)})");
            if (at > bestAt) { best = f; bestAt = at; }
        }
        SchemaChoice = best is null
            ? $"Game data: no schema found (looked for {string.Join(", ", places)})"
            : $"Game data: the schema used is {best} ({Created(bestAt)}); found {string.Join("; ", found)}";
        return best;
    }

    static string Created(long at) => at < 0 ? "createdAt not read" : $"createdAt {at}, {DateTimeOffset.FromUnixTimeSeconds(at):yyyy-MM-dd HH:mm} UTC";

    /// <summary>A schema file's own "createdAt" (seconds since 1970), read from its first 64 KB (it is the second field today), else from the whole
    /// file; -1 when it cannot be read.</summary>
    static long CreatedAt(string file)
    {
        try
        {
            using var s = OpenShared(file);
            var head = new byte[(int)Math.Min(s.Length, 1 << 16)];
            s.ReadExactly(head);
            var r = new Utf8JsonReader(head, isFinalBlock: head.Length == s.Length, default);
            while (r.Read())
            {
                if (r.TokenType != JsonTokenType.PropertyName || r.CurrentDepth != 1) continue;
                if (r.ValueTextEquals("createdAt")) return r.Read() && r.TryGetInt64(out var v) ? v : -1;
                if (!r.TrySkip()) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException) { }
        try
        {
            using var s = OpenShared(file);
            using var doc = JsonDocument.Parse(s);
            return doc.RootElement.TryGetProperty("createdAt", out var c) && c.TryGetInt64(out var v) ? v : -1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return -1; }
    }

    /// <summary>A file opened for reading, shared, so another copy of the app (or the game) can write, replace or delete it while it is read.</summary>
    public static FileStream OpenShared(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>SHA-256 of a file, hex: part of the cache's key (a new schema can read the same tables differently).</summary>
    public static string Hash(string file)
    {
        using var s = OpenShared(file);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    /// <summary>Opens the game's index read-only and shared, without parsing its 4.3 M paths (files are found by their known path's hash).</summary>
    public static GameTables Open(GameInstall game, string schemaFile)
    {
        var bundles = Path.Combine(game.Folder, "Bundles2");
        var stream = File.Open(IndexFile(game), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        LibBundle3.Index index;
        try { index = new LibBundle3.Index(stream, leaveOpen: false, parsePaths: false, new ReadOnlyBundles(bundles)); }
        catch { stream.Dispose(); throw; }
        JsonDocument doc;
        try { using var s = OpenShared(schemaFile); doc = JsonDocument.Parse(s); }
        catch { index.Dispose(); throw; }
        // Only the tables valid for PoE2 (validFor bit 2): one file describes both games.
        var tables = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in doc.RootElement.GetProperty("tables").EnumerateArray())
            if ((t.GetProperty("validFor").GetInt32() & 2) != 0) tables.TryAdd(t.GetProperty("name").GetString()!, t);
        return new GameTables(index, doc, tables);
    }

    /// <summary>The schema's own version line ("7, 2026-11-29").</summary>
    public string SchemaVersion =>
        $"{_schemaDoc.RootElement.GetProperty("version")}, {DateTimeOffset.FromUnixTimeSeconds(_schemaDoc.RootElement.GetProperty("createdAt").GetInt64()):yyyy-MM-dd}";

    /// <summary>A file's bytes by its path in the game ("data/balance/mods.datc64", "metadata/items/rings/abstractring.it"), or null when the index has
    /// no such file. A bundle that cannot be opened or read (Steam's updater or a virus scanner holding it, a bundle missing mid-update) throws
    /// <see cref="GameFileNotReadException"/>: not read this time, never a changed table.</summary>
    public byte[]? ReadFile(string path)
    {
        try { return _index.TryGetFile(path.ToLowerInvariant(), out var rec) ? rec.Read().ToArray() : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not GameFileNotReadException)
        {
            throw new GameFileNotReadException($"the game's {path} ({ex.Message.TrimEnd('.')})", ex);
        }
    }

    /// <summary>A table by its schema name ("Mods"): data/balance/ first, then data/. Throws when the game or the schema has no such table.</summary>
    public DatTable Table(string name)
    {
        if (!_schema.TryGetValue(name, out var st)) throw new InvalidDataException($"{name} is not a PoE2 table in the schema");
        var file = name.ToLowerInvariant() + ".datc64";
        var bytes = ReadFile("data/balance/" + file) ?? ReadFile("data/" + file) ?? throw new InvalidDataException($"{name}: not in the game's index");
        return new DatTable(name, bytes, st.GetProperty("columns"));
    }

    public void Dispose()
    {
        _index.Dispose();
        _schemaDoc.Dispose();
    }

    /// <summary>Opens the game's bundles read-only and shared, so it works while the game runs and can never change a game file.</summary>
    sealed class ReadOnlyBundles(string dir) : DriveBundleFactory(dir)
    {
        public override Bundle GetBundle(LibBundle3.Records.BundleRecord record) =>
            new(File.Open(BaseDirectory + record.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), false, record);
        public override Stream CreateBundle(string bundlePath) => throw new InvalidOperationException("The game's files are read-only to this app.");
        public override bool DeleteBundle(string bundlePath) => throw new InvalidOperationException("The game's files are read-only to this app.");
    }
}

/// <summary>A game file that could not be read this time (locked or missing mid-update): the last cache stays in use, nothing is written, and the next
/// launch reads the tables again - never GAME TABLE CHANGED.</summary>
public sealed class GameFileNotReadException(string message, Exception inner) : IOException(message, inner);

/// <summary>
/// One decoded table: its rows read by column name, as the schema lays them out (the same reading as tools/GameDataProof, whose decoded spawn
/// weights equalled RePoE's for 16,911 of 16,911 mods on 12-06). <see cref="Fits"/>: the file's row width equals the schema's - when it does not, the
/// game changed the table's shape and the schema has not caught up (GAME TABLE CHANGED).
/// </summary>
public sealed class DatTable
{
    const ulong Null64 = 0xFEFEFEFEFEFEFEFEUL;
    readonly byte[] _b;
    readonly int _var;
    readonly Dictionary<string, (int Off, string Type, bool Array, bool Interval)> _cols = new(StringComparer.Ordinal);

    public string Name { get; }
    public int Rows { get; }
    public int Width { get; }
    public int SchemaWidth { get; }
    public bool Fits => Rows == 0 || Width == SchemaWidth;

    public DatTable(string name, byte[] bytes, JsonElement columns)
    {
        Name = name;
        _b = bytes;
        Rows = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        var marker = bytes.AsSpan(4).IndexOf(stackalloc byte[] { 0xBB, 0xBB, 0xBB, 0xBB, 0xBB, 0xBB, 0xBB, 0xBB });
        if (marker < 0) throw new InvalidDataException($"{name}: no 0xBB marker");
        _var = marker + 4;
        Width = Rows == 0 ? 0 : (_var - 4) / Rows;
        var off = 0;
        var i = 0;
        foreach (var c in columns.EnumerateArray())
        {
            var type = c.GetProperty("type").GetString()!;
            var array = c.GetProperty("array").GetBoolean();
            var interval = c.GetProperty("interval").GetBoolean();
            var colName = c.GetProperty("name").ValueKind == JsonValueKind.String ? c.GetProperty("name").GetString()! : "_" + i;
            _cols.TryAdd(colName, (off, type, array, interval));
            off += Size(type, array, interval);
            i++;
        }
        SchemaWidth = off;
    }

    static int Size(string type, bool array, bool interval) => array ? 16 : type switch
    {
        "bool" => 1,
        "u16" or "i16" => 2,
        "i32" or "u32" or "f32" or "enumrow" => interval ? 8 : 4,
        "string" or "row" => 8,
        "foreignrow" => 16,
        "array" => 16,
        "i64" or "u64" => 8,
        _ => throw new NotSupportedException(type),
    };

    int At(int row, string col, out (int Off, string Type, bool Array, bool Interval) c)
    {
        if (!_cols.TryGetValue(col, out c)) throw new KeyNotFoundException($"{Name}: no column {col} in the schema");
        if ((uint)row >= (uint)Rows) throw new ArgumentOutOfRangeException(nameof(row), $"{Name}: row {row} of {Rows}");
        if (c.Off + Size(c.Type, c.Array, c.Interval) > Width) throw new InvalidDataException($"{Name}: column {col} lies past the file's row");
        return 4 + row * Width + c.Off;
    }

    /// <summary>The schema's columns in order (name - "_n" for an unnamed one - type, array, interval), for the command line's table dump.</summary>
    public IEnumerable<(string Name, string Type, bool Array, bool Interval)> Columns =>
        _cols.OrderBy(kv => kv.Value.Off).Select(kv => (kv.Key, kv.Value.Type, kv.Value.Array, kv.Value.Interval));

    public int I32(int row, string col) => BinaryPrimitives.ReadInt32LittleEndian(_b.AsSpan(At(row, col, out _)));

    public float F32(int row, string col) => BinaryPrimitives.ReadSingleLittleEndian(_b.AsSpan(At(row, col, out _)));

    public bool Bool(int row, string col) => _b[At(row, col, out _)] != 0;

    /// <summary>
    /// The first of these column names the schema has (else the first, so a miss still names it): for a column the community renamed between
    /// schemas. CLAUDE-CHOICE(schema-renamed-columns): 12-11, the 1.0.0.1 schema renamed Mods' IsEssenceOnlyModifier to IsUnscalable (same place,
    /// same type) | IMPLIES: the app reads the same bytes under either name, so the 0.5 and 1.0 schemas both build.
    /// </summary>
    public string Named(params string[] names) => names.FirstOrDefault(_cols.ContainsKey) ?? names[0];

    public (int Min, int Max) Interval(int row, string col)
    {
        var p = At(row, col, out _);
        return (BinaryPrimitives.ReadInt32LittleEndian(_b.AsSpan(p)), BinaryPrimitives.ReadInt32LittleEndian(_b.AsSpan(p + 4)));
    }

    /// <summary>An enumrow's value, or null.</summary>
    public int? Enum(int row, string col)
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(_b.AsSpan(At(row, col, out _)));
        return v == 0xFEFEFEFEu ? null : (int)v;
    }

    /// <summary>A row (foreignrow or row) column's row index, or null.</summary>
    public int? Ref(int row, string col)
    {
        var v = BinaryPrimitives.ReadUInt64LittleEndian(_b.AsSpan(At(row, col, out _)));
        return v == Null64 || v > int.MaxValue ? null : (int)v;
    }

    public string Str(int row, string col) => ReadString((long)BinaryPrimitives.ReadUInt64LittleEndian(_b.AsSpan(At(row, col, out _))));

    /// <summary>An array of foreignrows (or rows) as row indices; a null entry is left out.</summary>
    public int[] Refs(int row, string col)
    {
        var (count, start, es) = ArrayAt(row, col);
        var list = new List<int>((int)count);
        for (long i = 0; i < count; i++)
        {
            var v = BinaryPrimitives.ReadUInt64LittleEndian(_b.AsSpan((int)(start + i * es)));
            if (v != Null64 && v <= int.MaxValue) list.Add((int)v);
        }
        return list.ToArray();
    }

    public int[] I32s(int row, string col)
    {
        var (count, start, es) = ArrayAt(row, col);
        var a = new int[count];
        for (long i = 0; i < count; i++) a[i] = BinaryPrimitives.ReadInt32LittleEndian(_b.AsSpan((int)(start + i * es)));
        return a;
    }

    public float[] F32s(int row, string col)
    {
        var (count, start, es) = ArrayAt(row, col);
        var a = new float[count];
        for (long i = 0; i < count; i++) a[i] = BinaryPrimitives.ReadSingleLittleEndian(_b.AsSpan((int)(start + i * es)));
        return a;
    }

    /// <summary>An array of strings (a string[] column).</summary>
    public string[] Strs(int row, string col)
    {
        var (count, start, es) = ArrayAt(row, col);
        var a = new string[count];
        for (long i = 0; i < count; i++) a[i] = ReadString((long)BinaryPrimitives.ReadUInt64LittleEndian(_b.AsSpan((int)(start + i * es))));
        return a;
    }

    (long Count, long Start, int ElementSize) ArrayAt(int row, string col)
    {
        var p = At(row, col, out var c);
        if (!c.Array) throw new InvalidDataException($"{Name}: {col} is not an array");
        var count = (long)BinaryPrimitives.ReadUInt64LittleEndian(_b.AsSpan(p));
        var off = (long)BinaryPrimitives.ReadUInt64LittleEndian(_b.AsSpan(p + 8));
        var es = Size(c.Type, false, false);
        if (count < 0 || count > 100_000 || _var + off + count * es > _b.Length) throw new InvalidDataException($"{Name}: row {row} {col}: a bad array");
        return (count, _var + off, es);
    }

    string ReadString(long off)
    {
        var start = _var + off;
        if (off < 8 || start >= _b.Length) return "";
        var sb = new StringBuilder();
        for (var i = start; i + 1 < _b.Length; i += 2)
        {
            var ch = (char)BinaryPrimitives.ReadUInt16LittleEndian(_b.AsSpan((int)i));
            if (ch == 0) break;
            sb.Append(ch);
        }
        return sb.ToString();
    }
}
