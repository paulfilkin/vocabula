using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Vocabula.Jet;

/// <summary>
/// Reads and writes Jet 4 (.sdltb) files for Vocabula through the Jet 4.0 OLE DB engine that comes with Windows.  It
/// knows nothing about termbases: it moves rows between a file and its standard streams (<see cref="JetProtocol"/>).
/// </summary>
internal static class Program
{
    /// <summary>Rows written between commits: Jet limits the locks one transaction may hold.</summary>
    private const int CommitEvery = 20000;

    private static int Main(string[] args)
    {
        var reading = args.Length is 2 or 4 && args[0] == "read" && (args.Length == 2 || args[2] == "--skip");
        if (!reading && !(args.Length == 2 && args[0] == "write"))
        {
            Console.Error.WriteLine("Usage: Vocabula.Jet read <file> [--skip name|prefix*|...] | write <file>");
            return JetProtocol.ExitUsage;
        }
        var path = Path.GetFullPath(args[1]);
        if (reading)
        {
            try
            {
                using var output = new BinaryWriter(new BufferedStream(Console.OpenStandardOutput(), 1 << 16));
                Read(path, output, args.Length == 4 ? args[3].Split('|') : []);
                return 0;
            }
            catch (Exception ex) when (ex is OleDbException or InvalidOperationException or IOException)
            {
                Console.Error.WriteLine(OneLine(ex.Message));
                return JetProtocol.ExitRead;
            }
        }
        try
        {
            using var input = new BinaryReader(new BufferedStream(Console.OpenStandardInput(), 1 << 16));
            Write(path, input);
            return 0;
        }
        catch (Exception ex) when (ex is OleDbException or InvalidOperationException or IOException or COMException or TargetInvocationException or InvalidDataException or NotSupportedException)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Console.Error.WriteLine(OneLine((ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message));
            return JetProtocol.ExitWrite;
        }
    }

    private static string OneLine(string s) => s.Replace("\r", " ").Replace("\n", " ").Trim();

    private static string Connection(string path, string mode) =>
        "Provider=Microsoft.Jet.OLEDB.4.0;Data Source=" + path + ";Mode=" + mode + ";";

    // ---- read ----

    /// <summary>Every table except those named in <paramref name="skip"/> (a name, or a prefix ending in *).</summary>
    private static void Read(string path, BinaryWriter output, string[] skip)
    {
        if (!File.Exists(path)) throw new IOException("The file was not found.");
        using var c = new OleDbConnection(Connection(path, "Read"));
        c.Open();
        var tables = new List<string>();
        var schema = c.GetOleDbSchemaTable(OleDbSchemaGuid.Tables, new object?[] { null, null, null, "TABLE" })!;
        foreach (DataRow row in schema.Rows)
        {
            var name = (string)row["TABLE_NAME"];
            if (!Array.Exists(skip, s => s.EndsWith("*", StringComparison.Ordinal)
                    ? name.StartsWith(s.Substring(0, s.Length - 1), StringComparison.OrdinalIgnoreCase)
                    : string.Equals(name, s, StringComparison.OrdinalIgnoreCase)))
                tables.Add(name);
        }

        long total = 0;
        foreach (var t in tables)
        {
            using var count = new OleDbCommand("SELECT COUNT(*) FROM [" + t + "]", c);
            total += Convert.ToInt64(count.ExecuteScalar());
        }
        output.Write(JetProtocol.Count);
        output.Write(total);

        foreach (var t in tables)
        {
            using var cmd = new OleDbCommand("SELECT * FROM [" + t + "]", c);
            using var r = cmd.ExecuteReader()!;
            output.Write(JetProtocol.Table);
            output.Write(t);
            output.Write(r.FieldCount);
            for (var i = 0; i < r.FieldCount; i++) output.Write(r.GetName(i));
            var values = new object[r.FieldCount];
            while (r.Read())
            {
                r.GetValues(values);
                output.Write(JetProtocol.Row);
                foreach (var v in values) JetProtocol.WriteValue(output, v);
            }
            output.Write(JetProtocol.End);
        }
        output.Write(JetProtocol.Finish);
    }

    // ---- write ----

    private static void Write(string path, BinaryReader input)
    {
        if (File.Exists(path)) throw new IOException("The file already exists.");
        Create(path);
        using var c = new OleDbConnection(Connection(path, "Share Exclusive"));
        c.Open();
        while (true)
        {
            var record = input.ReadByte();
            if (record == JetProtocol.Finish) return;
            if (record == JetProtocol.Sql)
            {
                using var cmd = new OleDbCommand(input.ReadString(), c);
                cmd.ExecuteNonQuery();
            }
            else if (record == JetProtocol.Table) WriteTable(c, input);
            else throw new InvalidDataException("Unexpected record " + record + ".");
        }
    }

    /// <summary>A new, empty Jet 4 database, made by ADOX (part of Windows' data access components).</summary>
    private static void Create(string path)
    {
        var type = Type.GetTypeFromProgID("ADOX.Catalog") ?? throw new InvalidOperationException("ADOX is not available.");
        var catalog = Activator.CreateInstance(type)!;
        try
        {
            var connection = type.InvokeMember("Create", BindingFlags.InvokeMethod, null, catalog,
                new object[] { Connection(path, "Share Exclusive") + "Jet OLEDB:Engine Type=5;" });
            if (connection is not null)
            {
                connection.GetType().InvokeMember("Close", BindingFlags.InvokeMethod, null, connection, null);
                Marshal.FinalReleaseComObject(connection);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(catalog);
        }
    }

    private static void WriteTable(OleDbConnection c, BinaryReader input)
    {
        var table = input.ReadString();
        var columns = new string[input.ReadInt32()];
        for (var i = 0; i < columns.Length; i++) columns[i] = input.ReadString();
        var sql = "INSERT INTO [" + table + "] ([" + string.Join("], [", columns) + "]) VALUES (" + string.Join(", ", Array.ConvertAll(columns, _ => "?")) + ")";

        // One prepared statement for the block, its parameters typed from the table's own columns.
        var types = ColumnTypes(c, table);
        var tx = c.BeginTransaction();
        using var cmd = new OleDbCommand(sql, c, tx);
        foreach (var column in columns)
        {
            if (!types.TryGetValue(column, out var type)) throw new InvalidDataException("The table " + table + " has no column " + column + ".");
            cmd.Parameters.Add(new OleDbParameter { OleDbType = type.Type, Size = type.Size });
        }
        cmd.Prepare();
        var pending = 0;
        try
        {
            while (true)
            {
                var record = input.ReadByte();
                if (record == JetProtocol.End) break;
                if (record != JetProtocol.Row) throw new InvalidDataException("Unexpected record " + record + ".");
                for (var i = 0; i < columns.Length; i++) cmd.Parameters[i].Value = JetProtocol.ReadValue(input) ?? DBNull.Value;
                cmd.ExecuteNonQuery();
                if (++pending < CommitEvery) continue;
                tx.Commit();
                tx.Dispose();
                tx = c.BeginTransaction();
                cmd.Transaction = tx;
                pending = 0;
            }
            tx.Commit();
        }
        finally
        {
            tx.Dispose();
        }
    }

    /// <summary>Memo columns take text of any length.</summary>
    private const int MemoSize = 0x3FFFFFFF;

    /// <summary>The OLE DB type and size of each column of a table, by name.</summary>
    private static Dictionary<string, (OleDbType Type, int Size)> ColumnTypes(OleDbConnection c, string table)
    {
        var columns = new Dictionary<string, (OleDbType, int)>(StringComparer.OrdinalIgnoreCase);
        var schema = c.GetOleDbSchemaTable(OleDbSchemaGuid.Columns, new object?[] { null, null, table, null })!;
        foreach (DataRow row in schema.Rows)
        {
            var type = (OleDbType)Convert.ToInt32(row["DATA_TYPE"]);
            var length = row["CHARACTER_MAXIMUM_LENGTH"] is DBNull ? 0 : Convert.ToInt32(row["CHARACTER_MAXIMUM_LENGTH"]);
            columns[(string)row["COLUMN_NAME"]] = type switch
            {
                OleDbType.WChar when length == 0 => (OleDbType.LongVarWChar, MemoSize),
                OleDbType.WChar => (OleDbType.VarWChar, length),
                OleDbType.Binary => (OleDbType.VarBinary, length),
                _ => (type, 0),
            };
        }
        return columns;
    }
}
