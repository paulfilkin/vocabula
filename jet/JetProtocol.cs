using System;
using System.IO;

namespace Vocabula.Jet;

/// <summary>
/// The stream between Vocabula and its 32-bit Jet helper (Vocabula.Jet.exe).  Compiled into both, so they always
/// agree.  Strings are written by <see cref="BinaryWriter"/> (UTF-8 with a length prefix).
/// </summary>
/// <remarks>
/// <para><c>Vocabula.Jet.exe read &lt;file&gt; [--skip a|b*]</c> writes, for every table but those skipped (a name, or a
/// prefix ending in *): <see cref="Count"/> with the number of rows in them all (a long), then
/// for each table <see cref="Table"/> (its name, the number of columns, each column's name), a <see cref="Row"/> per row
/// (one value per column) and <see cref="End"/>, and last <see cref="Finish"/>.</para>
/// <para><c>Vocabula.Jet.exe write &lt;file&gt;</c> creates a new Jet 4 file and reads: <see cref="Sql"/> statements (run in
/// order: tables, then indexes after their rows), and tables as above.  The file is kept only when the stream ends with
/// <see cref="Finish"/>; otherwise it is deleted.</para>
/// <para>Problems go to standard error as one line, with exit code <see cref="ExitUsage"/>, <see cref="ExitRead"/> or
/// <see cref="ExitWrite"/>.</para>
/// </remarks>
internal static class JetProtocol
{
    public const byte Count = (byte)'C', Table = (byte)'T', Row = (byte)'R', End = (byte)'E', Sql = (byte)'S', Finish = (byte)'Z';

    public const int ExitUsage = 1, ExitRead = 2, ExitWrite = 3;

    private const byte NullTag = 0, IntTag = 1, ShortTag = 2, BoolTag = 3, StringTag = 4, BytesTag = 5, DoubleTag = 6, DateTag = 7, ByteTag = 8;

    public static void WriteValue(BinaryWriter w, object? value)
    {
        switch (value)
        {
            case null:
            case DBNull:
                w.Write(NullTag);
                break;
            case int i:
                w.Write(IntTag); w.Write(i);
                break;
            case long l:
                w.Write(IntTag); w.Write(checked((int)l));
                break;
            case short s:
                w.Write(ShortTag); w.Write(s);
                break;
            case bool b:
                w.Write(BoolTag); w.Write(b);
                break;
            case string s:
                w.Write(StringTag); w.Write(s);
                break;
            case byte[] bytes:
                w.Write(BytesTag); w.Write(bytes.Length); w.Write(bytes);
                break;
            case double d:
                w.Write(DoubleTag); w.Write(d);
                break;
            case float f:
                w.Write(DoubleTag); w.Write((double)f);
                break;
            case DateTime t:
                w.Write(DateTag); w.Write(t.Ticks);
                break;
            case byte b:
                w.Write(ByteTag); w.Write(b);
                break;
            default:
                throw new NotSupportedException("A value of type " + value.GetType().Name + " can't be sent.");
        }
    }

    public static object? ReadValue(BinaryReader r)
    {
        var tag = r.ReadByte();
        switch (tag)
        {
            case NullTag: return null;
            case IntTag: return r.ReadInt32();
            case ShortTag: return r.ReadInt16();
            case BoolTag: return r.ReadBoolean();
            case StringTag: return r.ReadString();
            case BytesTag: return r.ReadBytes(r.ReadInt32());
            case DoubleTag: return r.ReadDouble();
            case DateTag: return new DateTime(r.ReadInt64());
            case ByteTag: return r.ReadByte();
            default: throw new InvalidDataException("Unknown value tag " + tag + ".");
        }
    }
}
