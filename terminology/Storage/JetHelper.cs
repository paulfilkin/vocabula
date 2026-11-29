using System.ComponentModel;
using System.Diagnostics;
using Vocabula.Jet;

namespace Vocabula.Terminology.Storage;

/// <summary>
/// Runs Vocabula.Jet.exe, the 32-bit helper that reads and writes Jet 4 (.sdltb) files through the Jet 4.0 engine
/// Windows ships (TDD 3), and moves rows to and from it (<see cref="JetProtocol"/>).
/// </summary>
internal static class JetHelper
{
    public const string FileName = "Vocabula.Jet.exe";

    /// <summary>Where the helper is; beside the application unless set (the tests set it).</summary>
    public static string Location { get; set; } = Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>
    /// Reads every table of a Jet file but those in <paramref name="skip"/> (names, or prefixes ending in *).  For each
    /// table <paramref name="table"/> is called with its name and columns, then <paramref name="row"/> for each row;
    /// <paramref name="total"/> first gets the number of rows to come.
    /// </summary>
    public static void Read(string file, string[] skip, Action<long> total, Action<string, string[]> table, Action<object?[]> row, CancellationToken cancel)
    {
        string[] args = skip.Length == 0 ? ["read", file] : ["read", file, "--skip", string.Join("|", skip)];
        using var process = Start(args, file, writing: false);
        var errors = process.StandardError.ReadToEndAsync(cancel);
        using var kill = cancel.Register(() => Kill(process));
        try
        {
            using var r = new BinaryReader(process.StandardOutput.BaseStream);
            while (true)
            {
                var record = r.ReadByte();
                if (record == JetProtocol.Finish) break;
                if (record == JetProtocol.Count)
                {
                    total(r.ReadInt64());
                    continue;
                }
                if (record != JetProtocol.Table) throw new InvalidDataException($"Unexpected record {record}.");
                var name = r.ReadString();
                var columns = new string[r.ReadInt32()];
                for (var i = 0; i < columns.Length; i++) columns[i] = r.ReadString();
                table(name, columns);
                while ((record = r.ReadByte()) == JetProtocol.Row)
                {
                    var values = new object?[columns.Length];
                    for (var i = 0; i < values.Length; i++) values[i] = JetProtocol.ReadValue(r);
                    row(values);
                }
                if (record != JetProtocol.End) throw new InvalidDataException($"Unexpected record {record}.");
            }
            process.WaitForExit();
        }
        catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or IOException)
        {
            cancel.ThrowIfCancellationRequested();
            throw new TermbaseException(TermbaseError.SdltbUnreadable, [Path.GetFileName(file), Reason(process, errors, ex)], ex);
        }
        cancel.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new TermbaseException(TermbaseError.SdltbUnreadable, Path.GetFileName(file), Reason(process, errors, null));
    }

    /// <summary>
    /// Writes a new Jet 4 file: <paramref name="produce"/> sends the statements and rows.  The file must not exist; if
    /// anything fails, it is not left behind.
    /// </summary>
    public static void Write(string file, Action<JetWriter> produce, CancellationToken cancel)
    {
        using var process = Start(["write", file], file, writing: true);
        var errors = process.StandardError.ReadToEndAsync(cancel);
        using var kill = cancel.Register(() => Kill(process));
        try
        {
            using (var w = new BinaryWriter(new BufferedStream(process.StandardInput.BaseStream, 1 << 16)))
            {
                produce(new JetWriter(w, cancel));
                w.Write(JetProtocol.Finish);
            }
            process.WaitForExit();
        }
        catch (IOException ex)
        {
            Kill(process);
            Delete(file);
            cancel.ThrowIfCancellationRequested();
            throw new TermbaseException(TermbaseError.SdltbNotWritten, [Path.GetFileName(file), Reason(process, errors, ex)], ex);
        }
        catch
        {
            Kill(process);
            Delete(file);
            throw;
        }
        if (cancel.IsCancellationRequested || process.ExitCode != 0)
        {
            Delete(file);
            cancel.ThrowIfCancellationRequested();
            throw new TermbaseException(TermbaseError.SdltbNotWritten, Path.GetFileName(file), Reason(process, errors, null));
        }
    }

    private static Process Start(string[] args, string file, bool writing)
    {
        if (!File.Exists(Location)) throw new TermbaseException(TermbaseError.JetHelperMissing, FileName);
        var info = new ProcessStartInfo(Location)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = !writing,
            RedirectStandardInput = writing,
            RedirectStandardError = true,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        try
        {
            return Process.Start(info) ?? throw new TermbaseException(TermbaseError.JetHelperMissing, FileName);
        }
        catch (Win32Exception ex)
        {
            var error = writing ? TermbaseError.SdltbNotWritten : TermbaseError.SdltbUnreadable;
            throw new TermbaseException(error, [Path.GetFileName(file), ex.Message], ex);
        }
    }

    /// <summary>The helper's own reason (from Jet, in Windows' language), or what went wrong with the stream.</summary>
    private static string Reason(Process process, Task<string> errors, Exception? ex)
    {
        try
        {
            if (!process.WaitForExit(10_000)) Kill(process);
            var text = errors.Wait(5_000) ? errors.Result.Trim() : "";
            if (text.Length > 0) return text;
        }
        catch (Exception e) when (e is AggregateException or InvalidOperationException) { }
        return ex?.Message ?? $"exit code {SafeExitCode(process)}";
    }

    private static int SafeExitCode(Process p)
    {
        try { return p.ExitCode; }
        catch (InvalidOperationException) { return -1; }
    }

    private static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
    }

    private static void Delete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Sends statements and rows to the helper writing a Jet file.</summary>
internal sealed class JetWriter(BinaryWriter w, CancellationToken cancel)
{
    private int _columns = -1;

    /// <summary>A statement run straight away, such as CREATE TABLE or CREATE INDEX.</summary>
    public void Sql(string sql)
    {
        cancel.ThrowIfCancellationRequested();
        w.Write(JetProtocol.Sql);
        w.Write(sql);
    }

    /// <summary>Starts rows for a table; a table may have several such blocks.</summary>
    public void Table(string name, params string[] columns)
    {
        cancel.ThrowIfCancellationRequested();
        w.Write(JetProtocol.Table);
        w.Write(name);
        w.Write(columns.Length);
        foreach (var c in columns) w.Write(c);
        _columns = columns.Length;
    }

    public void Row(params object?[] values)
    {
        if (values.Length != _columns) throw new ArgumentException("A row needs one value per column.", nameof(values));
        w.Write(JetProtocol.Row);
        foreach (var v in values) JetProtocol.WriteValue(w, v);
    }

    public void End()
    {
        w.Write(JetProtocol.End);
        _columns = -1;
    }
}
