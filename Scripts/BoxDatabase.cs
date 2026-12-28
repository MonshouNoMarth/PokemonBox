using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace PokemonBox;

/// <summary>Box view filter. Sort: 0 = deposit order, 1 = Pokédex number, 2 = level, 3 = name.</summary>
public sealed record BoxFilter(string Text = "", long SaveId = 0, bool ShinyOnly = false, int Sort = 0, bool MarkedOnly = false, int Legality = 0) // Legality: 0 all, 1 legal only, 2 illegal only
{
    public static readonly BoxFilter None = new();
}

/// <summary>Unified SQLite storage ("the Box"). One connection per operation, so it is safe to call from any thread.</summary>
public sealed class BoxDatabase(string path)
{
    public const int PageSize = 60; // slots per Box box, as in Pokémon Box (GameCube)
    public string Path => path;

    // Single source of truth for the pokemon table: CREATE and INSERT are generated from this list.
    private static readonly (string Name, string Type, Func<Mon, object> Get)[] Cols =
    [
        ("hash", "TEXT NOT NULL UNIQUE", m => m.Hash), ("generation", "INTEGER", m => m.Generation), ("format", "TEXT", m => m.Format),
        ("source_box", "INTEGER", m => m.Box), ("source_slot", "INTEGER", m => m.Slot),
        ("species", "INTEGER", m => m.Species), ("form", "INTEGER", m => m.Form), ("species_name", "TEXT", m => m.SpeciesName),
        ("nickname", "TEXT", m => m.Nickname), ("is_nicknamed", "INTEGER", m => m.IsNicknamed), ("level", "INTEGER", m => m.Level), ("exp", "INTEGER", m => m.Exp),
        ("nature", "INTEGER", m => m.Nature), ("nature_name", "TEXT", m => m.NatureName), ("ability", "INTEGER", m => m.Ability), ("ability_name", "TEXT", m => m.AbilityName),
        ("held_item", "INTEGER", m => m.Item), ("held_item_name", "TEXT", m => m.ItemName),
        ("gender", "INTEGER", m => m.Gender), ("is_shiny", "INTEGER", m => m.Shiny), ("is_egg", "INTEGER", m => m.Egg), ("ball", "INTEGER", m => m.Ball),
        ("ot_name", "TEXT", m => m.OtName), ("tid", "INTEGER", m => m.Tid), ("sid", "INTEGER", m => m.Sid), ("ot_gender", "INTEGER", m => m.OtGender), ("language", "INTEGER", m => m.Language),
        ("iv_hp", "INTEGER", m => m.IVs[0]), ("iv_atk", "INTEGER", m => m.IVs[1]), ("iv_def", "INTEGER", m => m.IVs[2]),
        ("iv_spa", "INTEGER", m => m.IVs[3]), ("iv_spd", "INTEGER", m => m.IVs[4]), ("iv_spe", "INTEGER", m => m.IVs[5]),
        ("ev_hp", "INTEGER", m => m.EVs[0]), ("ev_atk", "INTEGER", m => m.EVs[1]), ("ev_def", "INTEGER", m => m.EVs[2]),
        ("ev_spa", "INTEGER", m => m.EVs[3]), ("ev_spd", "INTEGER", m => m.EVs[4]), ("ev_spe", "INTEGER", m => m.EVs[5]),
        ("move1", "INTEGER", m => m.Moves[0]), ("move2", "INTEGER", m => m.Moves[1]), ("move3", "INTEGER", m => m.Moves[2]), ("move4", "INTEGER", m => m.Moves[3]),
        ("move1_name", "TEXT", m => m.MoveNames[0]), ("move2_name", "TEXT", m => m.MoveNames[1]), ("move3_name", "TEXT", m => m.MoveNames[2]), ("move4_name", "TEXT", m => m.MoveNames[3]),
        ("origin_version", "INTEGER", m => m.OriginVersion), ("origin_game", "TEXT", m => m.OriginGame),
        ("met_location", "INTEGER", m => m.MetLocation), ("met_location_name", "TEXT", m => m.MetLocationName), ("met_level", "INTEGER", m => m.MetLevel),
        ("friendship", "INTEGER", m => m.Friendship), ("pid", "INTEGER", m => m.Pid), ("encryption_constant", "INTEGER", m => m.EncryptionConstant),
        ("data", "BLOB NOT NULL", m => m.Data),
        // v0.5: appended so older databases can be upgraded with ALTER TABLE + backfill from the blob
        ("stat_hp", "INTEGER", m => m.Stats[0]), ("stat_atk", "INTEGER", m => m.Stats[1]), ("stat_def", "INTEGER", m => m.Stats[2]),
        ("stat_spa", "INTEGER", m => m.Stats[3]), ("stat_spd", "INTEGER", m => m.Stats[4]), ("stat_spe", "INTEGER", m => m.Stats[5]),
        ("ball_name", "TEXT", m => m.BallName), ("met_date", "TEXT", m => m.MetDate),
        ("egg_location", "INTEGER", m => m.EggLocation), ("egg_location_name", "TEXT", m => m.EggLocationName), ("egg_date", "TEXT", m => m.EggDate),
        ("hidden_power", "TEXT", m => m.HiddenPower), ("pokerus", "INTEGER", m => m.Pokerus),
        ("move1_pp", "INTEGER", m => m.PP[0]), ("move2_pp", "INTEGER", m => m.PP[1]), ("move3_pp", "INTEGER", m => m.PP[2]), ("move4_pp", "INTEGER", m => m.PP[3]),
        ("move1_pp_ups", "INTEGER", m => m.PPUps[0]), ("move2_pp_ups", "INTEGER", m => m.PPUps[1]), ("move3_pp_ups", "INTEGER", m => m.PPUps[2]), ("move4_pp_ups", "INTEGER", m => m.PPUps[3]),
        ("ribbons", "TEXT", m => m.Ribbons), ("ribbon_count", "INTEGER", m => m.RibbonCount), ("game_marks", "INTEGER", m => m.GameMarks),
        ("is_legal", "INTEGER", m => m.Legal), ("legality_report", "TEXT", m => m.LegalityReport),
        ("box_marks", "INTEGER", m => m.Marks), // user-editable in the Box; never rewritten by a backfill
        ("box_pos", "INTEGER", m => m.Pos),     // v0.6: fixed place in the Box (box * PageSize + slot), unique
        // v0.6: every row is converted to Gen 7 (pk7); these keep what was actually deposited. hash = SHA-256 of original_data
        ("original_format", "TEXT", m => m.OriginalFormat), ("original_generation", "INTEGER", m => m.OriginalGeneration), ("original_data", "BLOB", m => m.OriginalData),
        ("original_met_location_name", "TEXT", m => m.OriginalMet),
        // v0.7
        ("type1", "INTEGER", m => m.Type1), ("type2", "INTEGER", m => m.Type2), ("type1_name", "TEXT", m => m.Type1Name), ("type2_name", "TEXT", m => m.Type2Name),
    ];

    private SqliteConnection Open()
    {
        var con = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString());
        try
        {
            con.Open();
            // The file may come from someone else: its triggers, views and schema functions never run, and no value can exhaust memory.
            foreach (var (option, value) in ((int, int)[])[(raw.SQLITE_DBCONFIG_ENABLE_TRIGGER, 0), (raw.SQLITE_DBCONFIG_ENABLE_VIEW, 0), (raw.SQLITE_DBCONFIG_TRUSTED_SCHEMA, 0), (raw.SQLITE_DBCONFIG_DEFENSIVE, 1)])
                if (raw.sqlite3_db_config(con.Handle, option, value, out _) != raw.SQLITE_OK) throw new InvalidOperationException("No se pudo proteger la conexión con SQLite.");
            raw.sqlite3_limit(con.Handle, raw.SQLITE_LIMIT_LENGTH, 16 << 20);
            return con;
        }
        catch { con.Dispose(); throw; }
    }

    /// <summary>Consistent copy through SQLite's backup API (a plain file copy can catch a write halfway), swapped in only when complete.</summary>
    private void Backup(string target)
    {
        string temp = $"{target}.{System.IO.Path.GetRandomFileName()}";
        try
        {
            using (var source = Open())
            using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temp, Pooling = false }.ToString()))
            {
                copy.Open();
                source.BackupDatabase(copy);
            }
            File.Move(temp, target, true);
        }
        finally { File.Delete(temp); }
    }

    public void Init()
    {
        using var con = Open();
        Verify(con);
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"""
            CREATE TABLE IF NOT EXISTS saves(
                id INTEGER PRIMARY KEY, game TEXT NOT NULL, generation INTEGER, ot_name TEXT, tid INTEGER, sid INTEGER,
                path TEXT, last_deposit TEXT, UNIQUE(game, ot_name, tid, sid));
            CREATE TABLE IF NOT EXISTS pokemon(
                id INTEGER PRIMARY KEY AUTOINCREMENT, save_id INTEGER NOT NULL REFERENCES saves(id), deposited_at TEXT NOT NULL,
                {string.Join(", ", Cols.Select(c => $"{c.Name} {c.Type}"))});
            CREATE INDEX IF NOT EXISTS ix_pokemon_species ON pokemon(species, form);
            CREATE INDEX IF NOT EXISTS ix_pokemon_save ON pokemon(save_id);
            CREATE TABLE IF NOT EXISTS boxes(number INTEGER PRIMARY KEY, name TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
        Upgrade(con);
        RestoreEggs(con);
        // Up to v0.9 a box held 30: positions stay as they are (two old boxes become one), names follow the first box of each pair.
        if (Setting("box_size", "") != "60")
        {
            cmd.CommandText = """
                BEGIN IMMEDIATE;
                CREATE TEMP TABLE old_boxes AS SELECT number / 2 AS number, name FROM boxes ORDER BY number;
                DELETE FROM boxes;
                INSERT OR IGNORE INTO boxes(number, name) SELECT number, name FROM old_boxes ORDER BY rowid;
                DROP TABLE old_boxes;
                INSERT OR REPLACE INTO settings(key, value) VALUES('box_size', '60');
                COMMIT;
                """; // one transaction with its marker: a crash halfway can neither lose names nor halve them twice
            cmd.ExecuteNonQuery();
        }
        // Positions that no box can show (missing, negative or absurd) go to the end, so those Pokémon are visible again.
        cmd.CommandText = $"""
            UPDATE pokemon SET box_pos = r.n FROM (
                SELECT id, ROW_NUMBER() OVER (ORDER BY id) + (SELECT COALESCE(MAX(box_pos), -1) FROM pokemon WHERE {ValidPos}) AS n FROM pokemon WHERE NOT ({ValidPos})
            ) r WHERE pokemon.id = r.id
            """;
        cmd.ExecuteNonQuery();
        cmd.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS ux_pokemon_box_pos ON pokemon(box_pos)";
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Refuses a damaged file. Damage limited to an index is repaired, because the index is rebuilt from the rows;
    /// left as it is, boxes would silently miss Pokémon that are still in the table.
    /// </summary>
    private static void Verify(SqliteConnection con)
    {
        using var tx = con.BeginTransaction(deferred: true); // rolled back unless the repair works
        using var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        bool Passes(string check)
        {
            cmd.CommandText = $"PRAGMA {check}(1)";
            return cmd.ExecuteScalar() is "ok";
        }
        if (Passes("integrity_check")) return;
        bool repaired = false;
        try
        {
            if (Passes("quick_check")) // the same check without comparing indexes and rows
            {
                cmd.CommandText = "REINDEX";
                cmd.ExecuteNonQuery();
                repaired = Passes("integrity_check");
            }
        }
        catch (SqliteException) { } // for example, two rows that a sound index would never have allowed
        if (!repaired) throw new InvalidDataException("pokemonbox.sqlite está dañado. Restaura una copia de seguridad; no se ha modificado nada.");
        tx.Commit();
    }

    private const string ValidPos = "typeof(box_pos) = 'integer' AND box_pos BETWEEN 0 AND 10000000";

    private static SqliteType SqlType(string type) => type.StartsWith("TEXT") ? SqliteType.Text : type.StartsWith("BLOB") ? SqliteType.Blob : SqliteType.Integer;

    /// <summary>
    /// Brings an older database up to date: adds the missing columns and fills them from each stored binary.
    /// Databases from before v0.6 are also converted to Gen 7 (after copying the file to .bak), keeping user-owned columns.
    /// </summary>
    private void Upgrade(SqliteConnection con)
    {
        var existing = new HashSet<string>();
        using (var info = con.CreateCommand())
        {
            info.CommandText = "SELECT name FROM pragma_table_info('pokemon')";
            using var r = info.ExecuteReader();
            while (r.Read()) existing.Add(r.GetString(0));
        }
        var missing = Cols.Where(c => !existing.Contains(c.Name)).ToArray();
        if (missing.Length == 0) return;

        bool convert = missing.Any(c => c.Name == "original_data");
        var update = convert ? Cols.Where(c => !existing.Contains(c.Name) || !Keep.Contains(c.Name)).ToArray() : missing;
        if (convert) Backup($"{path}.{DateTime.Now:yyyyMMdd-HHmmss}.bak");

        using var tx = con.BeginTransaction();
        using var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = string.Concat(missing.Select(c => $"ALTER TABLE pokemon ADD COLUMN {c.Name} {c.Type};")) + "SELECT id, data, generation FROM pokemon ORDER BY id";
        var rows = new List<(long Id, Mon Mon)>();
        using (var r = cmd.ExecuteReader())
            while (r.Read()) // Pos: databases older than v0.6 get their Pokémon laid out in deposit order
            {
                if (Blob(r, 1, 2) is not { } blob) continue; // unreadable: kept as it is, Init gives it a position
                var mon = blob with { Pos = rows.Count };
                rows.Add((r.GetInt64(0), convert ? SaveService.ToLatest(mon) : mon));
            }

        Rewrite(con, tx, update, rows);
        tx.Commit();
    }

    /// <summary>Overwrites the given columns of the given rows with values taken from each <see cref="Mon"/>.</summary>
    private static void Rewrite(SqliteConnection con, SqliteTransaction tx, (string Name, string Type, Func<Mon, object> Get)[] cols, List<(long Id, Mon Mon)> rows)
    {
        using var up = con.CreateCommand();
        up.Transaction = tx;
        up.CommandText = $"UPDATE pokemon SET {string.Join(", ", cols.Select(c => $"{c.Name} = ${c.Name}"))} WHERE id = $id";
        var id = up.Parameters.Add("$id", SqliteType.Integer);
        var ps = Array.ConvertAll(cols, c => up.Parameters.Add("$" + c.Name, SqlType(c.Type)));
        foreach (var (rowId, mon) in rows)
        {
            id.Value = rowId;
            for (int i = 0; i < ps.Length; i++) ps[i].Value = cols[i].Get(mon);
            up.ExecuteNonQuery();
        }
    }

    private static readonly string[] Keep = ["hash", "source_box", "source_slot", "box_marks", "box_pos"];

    /// <summary>v0.6 converted eggs to Gen 7, which hatched them; this puts every egg back as it was deposited (runs once).</summary>
    private void RestoreEggs(SqliteConnection con)
    {
        if (Setting("eggs_restored", "") == "1") return;
        SaveService.Language = Setting("language", "es");
        using var tx = con.BeginTransaction();
        using var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id, original_data, original_generation FROM pokemon WHERE original_format <> format";
        var eggs = new List<(long, Mon)>();
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                if (Blob(r, 1, 2) is { Egg: true } egg)
                    eggs.Add((r.GetInt64(0), SaveService.ToLatest(egg)));
        Rewrite(con, tx, [.. Cols.Where(c => !Keep.Contains(c.Name))], eggs);
        tx.Commit();
        Relocalize(); // also refreshes location names that v0.6 stored with the wrong label
        SetSetting("eggs_restored", "1");
    }

    /// <summary>Permanently deletes Pokémon from the Box.</summary>
    public void Release(IEnumerable<long> ids) => Execute("DELETE FROM pokemon WHERE id = $id", ids.Select(id => (id, (object)0)));

    public void SetMarks(IEnumerable<(long Id, int Marks)> marks) => Execute("UPDATE pokemon SET box_marks = $v WHERE id = $id", marks.Select(m => (m.Id, (object)m.Marks)));

    /// <summary>Empty name restores the default "Caja N".</summary>
    public void RenameBox(int number, string name) => Execute(name.Length == 0
        ? "DELETE FROM boxes WHERE number = $id"
        : "INSERT INTO boxes(number, name) VALUES($id, $v) ON CONFLICT(number) DO UPDATE SET name = excluded.name", [(number, name)]);

    /// <summary>Moves a Pokémon to a Box position; if another one is there, they swap places.</summary>
    public void Move(long id, int targetPos) => Execute("""
        UPDATE pokemon SET box_pos = -1 WHERE box_pos = $v AND id <> $id;
        UPDATE pokemon SET box_pos = -2 - box_pos WHERE id = $id;
        UPDATE pokemon SET box_pos = (SELECT -2 - box_pos FROM pokemon WHERE id = $id) WHERE box_pos = -1;
        UPDATE pokemon SET box_pos = $v WHERE id = $id;
        """, [(id, targetPos)]); // negative values are parking spots that keep the UNIQUE index happy mid-swap

    /// <summary>Moves several Pokémon, in the given order, into the free slots found from a position onwards.</summary>
    public void MoveMany(IReadOnlyList<long> ids, int startPos)
    {
        using var con = Open();
        using var tx = con.BeginTransaction();
        using var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"UPDATE pokemon SET box_pos = -1 - id WHERE id IN ({string.Join(",", ids)}); SELECT box_pos FROM pokemon WHERE box_pos >= $p";
        cmd.Parameters.AddWithValue("$p", startPos);
        var used = new HashSet<int>();
        using (var r = cmd.ExecuteReader())
            while (r.Read()) used.Add(r.GetInt32(0));
        cmd.CommandText = "UPDATE pokemon SET box_pos = $v WHERE id = $id";
        var (id, v) = (cmd.Parameters.Add("$id", SqliteType.Integer), cmd.Parameters.Add("$v", SqliteType.Integer));
        int pos = startPos;
        foreach (long mon in ids)
        {
            while (used.Contains(pos)) pos++;
            (id.Value, v.Value) = (mon, pos++);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public static readonly string[] Orders = ["Compactar huecos (mismo orden)", "Nº de Pokédex", "Tipo", "Juego de origen", "Nivel", "Nombre", "Orden de depósito"];

    /// <summary>Re-lays out the whole Box without gaps, sorted by one of <see cref="Orders"/>. The file is copied to .bak first.</summary>
    public void Reorder(int order)
    {
        Backup(path + ".antes-de-ordenar.bak");
        string by = order switch
        {
            1 => "species, form, id", 2 => "type1, type2, species, form, id", 3 => "origin_version, species, form, id",
            4 => "level DESC, species, id", 5 => "species_name COLLATE NOCASE, id", 6 => "id",
            _ => "box_pos DESC", // positions are negated just below, so DESC keeps the current order
        };
        Execute($"""
            UPDATE pokemon SET box_pos = -1 - box_pos;
            UPDATE pokemon SET box_pos = r.n FROM (SELECT id, ROW_NUMBER() OVER (ORDER BY {by}) - 1 AS n FROM pokemon) r WHERE pokemon.id = r.id;
            """, [(0, 0)]);
    }

    public string Setting(string key, string fallback)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string ?? fallback;
    }

    public void SetSetting(string key, string value)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Rewrites every game-text column (names, ribbons, legality report...) in the current <see cref="SaveService.Language"/>.</summary>
    public void Relocalize()
    {
        string[] userText = ["hash", "format", "nickname", "ot_name", "met_date", "egg_date", "original_format"];
        var text = Cols.Where(c => c.Type == "TEXT" && !userText.Contains(c.Name)).ToArray();
        using var con = Open();
        using var tx = con.BeginTransaction();
        using var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id, data, generation, original_data, original_generation FROM pokemon";
        var rows = new List<(long Id, Mon Mon)>();
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                // The original owns the legality report and original met location; unreadable rows keep their old names.
                if (Blob(r, 1, 2) is not { } mon || Blob(r, 3, 4) is not { } original) continue;
                rows.Add((r.GetInt64(0), mon with { LegalityReport = original.LegalityReport, OriginalMet = original.MetLocationName }));
            }
        Rewrite(con, tx, text, rows);
        tx.Commit();
    }

    /// <summary>Counts for the statistics window: one (title, rows) group per breakdown, largest first.</summary>
    public List<(string Title, List<(string Label, int Count)> Rows)> Stats()
    {
        (string Title, string Sql)[] queries =
        [
            ("Resumen", """
                SELECT 'Pokémon', COUNT(*) FROM pokemon UNION ALL SELECT 'Especies distintas', COUNT(DISTINCT species) FROM pokemon
                UNION ALL SELECT 'Variocolores', COALESCE(SUM(is_shiny = 1), 0) FROM pokemon UNION ALL SELECT 'Huevos', COALESCE(SUM(is_egg = 1), 0) FROM pokemon
                UNION ALL SELECT 'Legales según PKHeX', COALESCE(SUM(is_legal = 1), 0) FROM pokemon UNION ALL SELECT 'Con marcas', COALESCE(SUM(box_marks <> 0), 0) FROM pokemon
                UNION ALL SELECT 'Nivel 100', COALESCE(SUM(level = 100), 0) FROM pokemon
                """),
            ("Por partida", "SELECT s.game || ' · ' || s.ot_name, COUNT(*) FROM pokemon p JOIN saves s ON s.id = p.save_id GROUP BY s.id ORDER BY 2 DESC"),
            ("Por generación de procedencia", "SELECT 'Gen ' || original_generation, COUNT(*) FROM pokemon GROUP BY original_generation ORDER BY original_generation"),
            ("Por juego de origen", "SELECT origin_game, COUNT(*) FROM pokemon GROUP BY origin_game ORDER BY 2 DESC"),
            ("Por tipo", "SELECT t, COUNT(*) FROM (SELECT type1_name AS t FROM pokemon UNION ALL SELECT type2_name FROM pokemon WHERE type2_name <> '') GROUP BY t ORDER BY 2 DESC"),
            ("Por Poké Ball", "SELECT ball_name, COUNT(*) FROM pokemon WHERE ball_name <> '' GROUP BY ball_name ORDER BY 2 DESC LIMIT 12"),
            ("Especies más repetidas", "SELECT species_name, COUNT(*) FROM pokemon GROUP BY species ORDER BY 2 DESC, species LIMIT 10"),
        ];
        var result = new List<(string, List<(string, int)>)>();
        using var con = Open();
        using var cmd = con.CreateCommand();
        foreach (var (title, sql) in queries)
        {
            cmd.CommandText = sql;
            var rows = new List<(string, int)>();
            using var r = cmd.ExecuteReader();
            while (r.Read()) rows.Add((SaveService.Clean(r[0] as string ?? "?"), r.GetInt32(1)));
            result.Add((title, rows));
        }
        return result;
    }

    private void Execute(string sql, IEnumerable<(long Id, object Value)> rows)
    {
        using var con = Open();
        using var tx = con.BeginTransaction();
        using var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        var (id, v) = (cmd.Parameters.Add("$id", SqliteType.Integer), cmd.Parameters.Add("$v", SqliteType.Text));
        foreach (var (rowId, value) in rows)
        {
            (id.Value, v.Value) = (rowId, value);
            v.ResetSqliteType();
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>
    /// The way back, for Gen 7 saves only: puts Box Pokémon into the save and deletes them from the Box.
    /// The save file is replaced before the DB commits, so a failure can duplicate a Pokémon but never lose it.
    /// </summary>
    public (int Moved, int Rejected) Withdraw(SaveService save, IReadOnlyList<Mon> mons, int startBox)
    {
        using var con = Open();
        using var tx = con.BeginTransaction();
        var (placed, prepared) = save.PrepareWithdraw(mons, startBox);
        using var pending = prepared;
        if (pending is not null)
        {
            using var cmd = con.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM pokemon WHERE id IN ({string.Join(",", placed.Select(m => m.Id))})";
            if (cmd.ExecuteNonQuery() != placed.Count) throw new InvalidOperationException("Algún Pokémon ya no está en el Box; no se ha cambiado nada."); // or it would be duplicated
            pending.Commit();
            tx.Commit();
        }
        return (placed.Count, mons.Count - placed.Count);
    }

    /// <summary>Number of boxes shown: every used one plus an empty one at the end.</summary>
    public int BoxCount()
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(box_pos) / $n + 2, 1) FROM pokemon";
        cmd.Parameters.AddWithValue("$n", PageSize);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>One physical box: its name and its slots with every Pokémon in its fixed place.</summary>
    public (string Name, Mon?[] Mons) Box(int number)
    {
        var result = new Mon?[PageSize];
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT name FROM boxes WHERE number = $b";
        cmd.Parameters.AddWithValue("$b", number);
        var name = cmd.ExecuteScalar() as string ?? $"Caja {number + 1}";
        cmd.CommandText = $"SELECT {RowCols} FROM pokemon WHERE box_pos BETWEEN $b * {PageSize} AND $b * {PageSize} + {PageSize - 1}";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var m = Read(r, number, 0);
            result[m.Pos % PageSize] = m with { Slot = m.Pos % PageSize };
        }
        return (name, result);
    }

    private const string RowCols = "data, generation, id, box_marks, box_pos, hash, is_legal, legality_report, original_format, original_generation, original_met_location_name";

    private static Mon Read(SqliteDataReader r, int box, int slot)
    {
        try { return ReadRow(r, box, slot); }
        catch (Exception e) when (e is not SqliteException) // one damaged row must not hide its whole box
        {
            return SaveService.Damaged(box, slot) with { Id = r.GetInt64(2), Pos = r.GetInt32(4) };
        }
    }

    /// <summary>The Pokémon stored in two columns (binary, generation), or null when it cannot be read.</summary>
    private static Mon? Blob(SqliteDataReader r, int data, int generation)
    {
        try { return SaveService.FromBlob(r.GetFieldValue<byte[]>(data), r.GetInt32(generation)); }
        catch (Exception e) when (e is not SqliteException) { return null; }
    }

    private static Mon ReadRow(SqliteDataReader r, int box, int slot) =>
        SaveService.FromBlob(r.GetFieldValue<byte[]>(0), r.GetInt32(1), box, slot) with
        {
            Id = r.GetInt64(2), Marks = r.GetInt32(3), Pos = r.GetInt32(4), Hash = r.GetString(5), // identity and verdict are the original's
            Legal = r.GetBoolean(6), LegalityReport = r.GetString(7), OriginalFormat = r.GetString(8), OriginalGeneration = r.GetInt32(9), OriginalMet = r.GetString(10),
        };

    /// <summary>
    /// One-way deposit: inserts everything in a single transaction, then lets the save drop every given Pokémon.
    /// The Box keeps one copy per binary: exact clones are not stored again, but they still leave the save.
    /// Order matters: the DB commits before the save file is replaced, so a failure never loses a Pokémon.
    /// </summary>
    public (int Added, int Clones, int FirstPos) Deposit(SaveService save, IReadOnlyList<Mon> mons, int startPos = 0)
    {
        using var con = Open();
        using var tx = con.BeginTransaction();
        var now = DateTime.Now.ToString("s");

        using var up = con.CreateCommand();
        up.Transaction = tx;
        up.CommandText = """
            INSERT INTO saves(game, generation, ot_name, tid, sid, path, last_deposit) VALUES($g, $n, $o, $t, $s, $p, $d)
            ON CONFLICT(game, ot_name, tid, sid) DO UPDATE SET path = excluded.path, last_deposit = excluded.last_deposit
            RETURNING id;
            """;
        (string, object)[] meta = [("$g", save.Game), ("$n", save.Sav.Generation), ("$o", save.Sav.OT), ("$t", save.Sav.TID16), ("$s", save.Sav.SID16), ("$p", save.Path), ("$d", now)];
        foreach (var (k, v) in meta) up.Parameters.AddWithValue(k, v);
        var saveId = (long)up.ExecuteScalar()!;

        using var ins = con.CreateCommand();
        ins.Transaction = tx;
        ins.CommandText = $"INSERT INTO pokemon(save_id, deposited_at, {string.Join(", ", Cols.Select(c => c.Name))}) " +
                          $"VALUES($save, $at, {string.Join(", ", Cols.Select(c => "$" + c.Name))}) " +
                          "ON CONFLICT(hash) DO NOTHING"; // only a clone may be skipped: any other conflict must abort, or the Pokémon would be lost
        ins.Parameters.AddWithValue("$save", saveId);
        ins.Parameters.AddWithValue("$at", now);
        var ps = Array.ConvertAll(Cols, c => ins.Parameters.Add("$" + c.Name, SqlType(c.Type)));
        ins.Prepare(); // compiled once, re-bound per Pokémon

        // New Pokémon take the free slots from the box being viewed onwards.
        var used = new HashSet<int>();
        using (var q = con.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "SELECT box_pos FROM pokemon WHERE box_pos >= $p";
            q.Parameters.AddWithValue("$p", startPos);
            using var r = q.ExecuteReader();
            while (r.Read()) used.Add(r.GetInt32(0));
        }

        int added = 0, pos = startPos, firstPos = -1;
        foreach (var m in mons)
        {
            while (used.Contains(pos)) pos++;
            var placed = SaveService.ToLatest(m) with { Pos = pos };
            for (int i = 0; i < ps.Length; i++) ps[i].Value = Cols[i].Get(placed);
            if (ins.ExecuteNonQuery() == 0) continue; // the hash already exists (clone)
            if (added++ == 0) firstPos = pos;
            pos++;
        }

        using var pending = save.PrepareRemoval(mons);
        tx.Commit();
        pending.Commit();
        return (added, mons.Count - added, firstPos);
    }

    private static readonly string[] SortSql = ["id", "species, form, id", "level DESC, species, id", "species_name COLLATE NOCASE, id"];

    private const string Where = """
         WHERE ($t = '' OR species_name LIKE $t ESCAPE '\' OR nickname LIKE $t ESCAPE '\' OR ot_name LIKE $t ESCAPE '\')
           AND ($s = 0 OR save_id = $s) AND ($y = 0 OR is_shiny = 1) AND ($m = 0 OR box_marks <> 0) AND ($l = 0 OR is_legal = 2 - $l)
        """;

    private static void Bind(SqliteCommand cmd, BoxFilter f)
    {
        cmd.Parameters.AddWithValue("$t", f.Text.Length == 0 ? "" : $"%{f.Text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%"); // wildcards are literal text
        cmd.Parameters.AddWithValue("$s", f.SaveId);
        cmd.Parameters.AddWithValue("$y", f.ShinyOnly);
        cmd.Parameters.AddWithValue("$m", f.MarkedOnly);
        cmd.Parameters.AddWithValue("$l", f.Legality);
    }

    public int Count(BoxFilter? filter = null)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM pokemon" + Where;
        Bind(cmd, filter ?? BoxFilter.None);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>Returns one Box page of the filtered, sorted view, rebuilt from the stored binaries.</summary>
    public Mon?[] Page(int page, BoxFilter? filter = null)
    {
        var f = filter ?? BoxFilter.None;
        var result = new Mon?[PageSize];
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"SELECT {RowCols} FROM pokemon{Where} ORDER BY {SortSql[Math.Clamp(f.Sort, 0, SortSql.Length - 1)]} LIMIT $n OFFSET $o";
        Bind(cmd, f);
        cmd.Parameters.AddWithValue("$n", PageSize);
        cmd.Parameters.AddWithValue("$o", page * PageSize);
        using var r = cmd.ExecuteReader();
        for (int i = 0; i < PageSize && r.Read(); i++)
            result[i] = Read(r, page, i);
        return result;
    }

    /// <summary>Saves that have deposited at least once, for the "game" filter.</summary>
    public List<(long Id, string Label)> Saves()
    {
        var list = new List<(long, string)>();
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT id, game || ' · ' || ot_name || ' (' || printf('%05d', tid) || ')' FROM saves ORDER BY generation, game, id";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add((r.GetInt64(0), SaveService.Clean(r[1] as string ?? "?")));
        return list;
    }
}
