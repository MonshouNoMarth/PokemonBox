using System.Buffers.Binary;
using Microsoft.Data.Sqlite;
using PKHeX.Core;

namespace PokemonBox.Tests;

/// <summary>
/// The three doors through which untrusted bytes enter the application. The same code runs under xUnit with seeded random input
/// and under AFL++ (see Fuzz/), which mutates the input guided by the branches it reaches.
/// Any exception that comes out of here is a defect: expected refusals are handled inside.
/// </summary>
public static class FuzzTargets
{
    public static readonly string[] Names = ["blob", "save", "database"];
    private static readonly Dictionary<GameVersion, byte[]> Bases = [];
    private static byte[]? _database;

    public static string Run(string target, ReadOnlySpan<byte> input) => target switch
    {
        "blob" => Blob(input), "save" => Save(input), "database" => Database(input), _ => throw new ArgumentException(target),
    };

    /// <summary>[generation][binary]: a Pokémon binary as it could be found in a slot or in the data column.</summary>
    private static string Blob(ReadOnlySpan<byte> input)
    {
        if (input.Length < 2) return "short";
        int generation = input[0] % 8;
        var data = input[1..].ToArray();
        Mon m;
        try { m = SaveService.FromBlob([.. data], generation); }
        catch (Exception e) when (e is InvalidDataException) { return "rejected"; }
        catch (Exception) { return "unreadable"; } // BoxDatabase shows those rows as damaged
        Invariants.Check(m.Generation == generation, $"a Gen {generation} binary was read as {m.Format}");
        Invariants.Check(m.Hash == Invariants.Sha(m.Data) && m.Level is >= 1 and <= 100, "inconsistent description");
        Invariants.Check(Invariants.Json(SaveService.FromBlob([.. m.Data], generation)) == Invariants.Json(m), "reading a stored Pokémon again gives another one");
        var latest = SaveService.ToLatest(m); // one strange Pokémon must not block the deposit of its whole box
        Invariants.Check(latest.Hash == m.Hash && latest.OriginalData.AsSpan().SequenceEqual(m.Data), "the conversion lost the original");
        Invariants.Check(latest.Species == m.Species, "the conversion changed the species");
        return latest.Format == m.Format ? "kept as it was" : "converted";
    }

    /// <summary>[game][mode][seed][edits…]: a valid save with bytes changed in the file, in its Pokémon or in its unpacked data.</summary>
    private static string Save(ReadOnlySpan<byte> input)
    {
        if (input.Length < 3) return "short";
        var game = SaveFactory.Games[input[0] % SaveFactory.Games.Length];
        if (!Bases.TryGetValue(game, out var original)) Bases[game] = original = SaveFactory.Filled(game, 3, 8);
        var (mode, seed) = (input[1] % 3, input[2]);
        var edits = input[3..];
        byte[] raw = [.. original];
        if (mode == 0) Edit(raw, edits); // as damaged on disk: most checksums no longer match
        else
        {
            var sav = SaveFactory.Parse(raw);
            if (mode == 1) // a Pokémon edited by hand, with its checksum fixed
            {
                var pk = sav.GetBoxSlotAtIndex(seed % 3);
                Edit(pk.Data, edits);
                pk.RefreshChecksum();
                sav.SetBoxSlotAtIndex(pk, seed % 3, EntityImportSettings.None);
            }
            else Edit(sav.Data, edits); // the save edited by hand, with every checksum fixed
            try { raw = sav.Write().ToArray(); }
            catch (Exception) { return "not writable"; } // PKHeX refused before the application was involved
        }
        using var box = new Sandbox(raw);
        return Invariants.SaveRoundTrip(box, seed);
    }

    /// <summary>[mode][edits…]: a Box database with damaged bytes, or with well-formed rows holding impossible values.</summary>
    private static string Database(ReadOnlySpan<byte> input)
    {
        if (input.Length < 2) return "short";
        using var box = new Sandbox(init: false);
        byte[] file = [.. _database ??= NewDatabase()];
        if (input[0] % 2 == 0) Edit(file, input[1..]);
        File.WriteAllBytes(box.Db.Path, file);
        if (input[0] % 2 == 1) Tamper(box.Db.Path, input[1..]);
        return Invariants.DatabaseIsReadable(box.Db);
    }

    private static byte[] NewDatabase()
    {
        using var box = new Sandbox(SaveFactory.Filled(GameVersion.E, 9, 12, 3));
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll());
        SqliteConnection.ClearAllPools();
        return File.ReadAllBytes(box.Db.Path);
    }

    /// <summary>Four bytes per edit: 24-bit position and new value.</summary>
    private static void Edit(Span<byte> data, ReadOnlySpan<byte> edits)
    {
        for (; edits.Length >= 4 && data.Length > 0; edits = edits[4..])
            data[(int)((BinaryPrimitives.ReadUInt32LittleEndian(edits) & 0xFFFFFF) % (uint)data.Length)] = edits[3];
    }

    private static void Tamper(string path, ReadOnlySpan<byte> edits)
    {
        using var con = new SqliteConnection($"Data Source={path};Pooling=False");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT group_concat(name) FROM pragma_table_info('pokemon')";
        var columns = ((string)cmd.ExecuteScalar()!).Split(',');
        var value = cmd.Parameters.Add("$v", SqliteType.Text);
        var id = cmd.Parameters.AddWithValue("$id", 0);
        for (; edits.Length >= 4; edits = edits[4..])
        {
            cmd.CommandText = $"UPDATE OR IGNORE pokemon SET {columns[edits[0] % columns.Length]} = $v WHERE id = $id";
            id.Value = edits[1] % 14;
            value.Value = (edits[2] % 9) switch
            {
                0 => DBNull.Value, 1 => (long)(sbyte)edits[3], 2 => long.MaxValue - edits[3], 3 => long.MinValue + edits[3], 4 => "text " + edits[3], 5 => edits[3] * 1.5,
                6 => new byte[edits[3]], 7 => int.MaxValue + (long)edits[3], _ => new string('x', edits[3] * 64),
            };
            value.ResetSqliteType();
            try { cmd.ExecuteNonQuery(); } catch (SqliteException) { } // a constraint of the schema already forbids it
        }
    }
}
