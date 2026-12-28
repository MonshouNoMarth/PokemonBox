using System.Buffers.Binary;
using Microsoft.Data.Sqlite;
using PKHeX.Core;
using Xunit.Abstractions;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // SaveService.Language is global

namespace PokemonBox.Tests;

/// <summary>Compares what the application says with a second source: PKHeX used directly, the documented byte layout, plain SQL and an in-memory model.</summary>
public class DifferentialTests(ITestOutputHelper output)
{
    public static TheoryData<GameVersion> Games => [.. SaveFactory.Games];

    /// <summary>Random Pokémon plus a few genuine encounters of the game.</summary>
    private static List<PKM> Sample(GameVersion game, int seed, int count)
    {
        var sav = SaveFactory.Parse(SaveFactory.Filled(game, seed));
        var rnd = new Random(seed);
        var list = Enumerable.Range(0, count).Select(_ => SaveFactory.Pokemon(sav, rnd)).ToList();
        list.AddRange(((ushort[])[1, 25, 41, 129, 133]).Select(s => SaveFactory.Legal(sav, s)).OfType<PKM>());
        return list;
    }

    [Theory, MemberData(nameof(Games))]
    public void Loading_reads_the_same_Pokemon_as_PKHeX(GameVersion game)
    {
        using var box = new Sandbox(SaveFactory.Filled(game, 7, 40), init: false);
        Compare(box.Load(), SaveFactory.Parse(File.ReadAllBytes(box.SavePath)));
    }

    /// <summary>Set POKEMONBOX_SAVES to a folder with real saves to run everything on them too (they are copied, never modified).</summary>
    [Fact]
    public void Real_saves_match_PKHeX_and_survive_a_round_trip()
    {
        if (Environment.GetEnvironmentVariable("POKEMONBOX_SAVES") is not { Length: > 0 } folder) return;
        foreach (string file in Directory.GetFiles(folder))
        {
            using var box = new Sandbox(File.ReadAllBytes(file));
            var save = box.Load();
            Compare(save, SaveFactory.Parse(File.ReadAllBytes(file)));
            var all = Invariants.All(save);
            foreach (var m in all.Where(m => !m.Locked)) AssertBlob(m);
            output.WriteLine($"{save.Sav.GetType().Name}: {all.Count} Pokémon, {all.Count(m => m.Legal)} legal, {all.Count(m => m.Egg)} eggs, {all.Count(m => m.Locked)} locked; {Invariants.SaveRoundTrip(box, 0)}, {box.Db.Count()} in the Box");
        }
    }

    private static void Compare(SaveService app, SaveFile pkhex)
    {
        Assert.Equal((pkhex.BoxCount, pkhex.BoxSlotCount, pkhex.PartyCount), (app.BoxCount, app.SlotCount, app.ReadBox(-1).Count(m => m is not null)));
        int total = 0;
        for (int b = -1; b < app.BoxCount; b++)
        {
            var mons = app.ReadBox(b);
            for (int s = 0; s < mons.Length; s++)
            {
                if (b < 0 && s >= pkhex.PartyCount) { Assert.Null(mons[s]); continue; }
                var pk = b < 0 ? pkhex.GetPartySlotAtIndex(s) : pkhex.GetBoxSlotAtIndex(b, s);
                if (b >= 0 && pk.Species == 0) { Assert.Null(mons[s]); continue; }
                var m = Assert.IsType<Mon>(mons[s]);
                Assert.Equal((b, s), (m.Box, m.Slot));
                AssertSame(pk, m);
                total++;
            }
        }
        Assert.Equal(total, Invariants.All(app).Count);
    }

    [Theory, MemberData(nameof(Games))]
    public void Describe_matches_PKHeX(GameVersion game)
    {
        foreach (var pk in Sample(game, 11, 60)) AssertSame(pk, SaveService.Describe(pk, 2, 3, false));
    }

    private static void AssertSame(PKM pk, Mon m)
    {
        var s = GameInfo.GetStrings(SaveService.Language);
        int[] stats = new int[6];
        Span<ushort> raw = stackalloc ushort[6];
        pk.LoadStats(pk.PersonalInfo, raw); // HP/Atk/Def/Spe/SpA/SpD
        for (int i = 0; i < 6; i++) stats[i] = raw[(int[])[0, 1, 2, 4, 5, 3] is var o ? o[i] : 0];
        Assert.Equal((pk.Species, pk.Form, pk.CurrentLevel, pk.EXP, (int)pk.Nature, pk.Ability, pk.HeldItem), ((ushort)m.Species, (byte)m.Form, (byte)m.Level, (uint)m.Exp, m.Nature, m.Ability, m.Item));
        Assert.Equal((pk.Gender, pk.IsShiny, pk.IsEgg, pk.Ball, pk.TID16, pk.SID16, pk.OriginalTrainerGender, pk.Language), ((byte)m.Gender, m.Shiny, m.Egg, (byte)m.Ball, (ushort)m.Tid, (ushort)m.Sid, (byte)m.OtGender, m.Language));
        Assert.Equal((pk.Nickname, pk.OriginalTrainerName, pk.IsNicknamed), (m.Nickname, m.OtName, m.IsNicknamed));
        Assert.Equal([pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE], m.IVs);
        Assert.Equal([pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE], m.EVs);
        Assert.Equal([pk.Move1, pk.Move2, pk.Move3, pk.Move4], m.Moves);
        Assert.Equal([pk.Move1_PP, pk.Move2_PP, pk.Move3_PP, pk.Move4_PP], m.PP);
        Assert.Equal([pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps], m.PPUps);
        Assert.Equal(stats, m.Stats);
        Assert.Equal((pk.MetLocation, pk.MetLevel, pk.EggLocation, pk.CurrentFriendship, pk.PID, pk.EncryptionConstant, (int)pk.Version), ((ushort)m.MetLocation, (byte)m.MetLevel, (ushort)m.EggLocation, (byte)m.Friendship, (uint)m.Pid, (uint)m.EncryptionConstant, m.OriginVersion));
        Assert.Equal((pk.MetDate?.ToString("yyyy-MM-dd") ?? "", pk.EggMetDate?.ToString("yyyy-MM-dd") ?? ""), (m.MetDate, m.EggDate));
        Assert.Equal((pk.Format, pk.Extension), (m.Generation, m.Format));
        Assert.Equal(pk.IsPokerusCured ? 2 : pk.IsPokerusInfected ? 1 : 0, m.Pokerus);
        Assert.Equal((s.Species[pk.Species], s.Move[pk.Move1]), (m.SpeciesName, m.MoveNames[0].Length == 0 ? s.Move[0] : m.MoveNames[0]));
        Assert.Equal(pk.Format < 3 ? "" : s.Natures[(int)pk.Nature], m.NatureName);
        Assert.Equal(pk.Format < 3 ? "" : s.Ability[pk.Ability], m.AbilityName);
        Assert.Equal(pk.Ball == 0 ? "" : s.balllist[pk.Ball], m.BallName);
        Assert.Equal(pk.Format < 2 ? "" : s.HiddenPowerTypes[pk.HPType], m.HiddenPower);
        Assert.Equal((Type(pk.PersonalInfo.Type1), Type(pk.PersonalInfo.Type2)), (m.Type1, m.Type2));
        Assert.Equal(s.Types[m.Type1], m.Type1Name);
        Assert.Equal(m.Type1 == m.Type2 ? "" : s.Types[m.Type2], m.Type2Name);
        var legality = new LegalityAnalysis(pk);
        Assert.Equal((legality.Valid, legality.Valid ? "" : legality.Report(SaveService.Language)), (m.Legal, m.LegalityReport));
        var ribbons = RibbonInfo.GetRibbonInfo(pk).Where(r => r.HasRibbon || r.RibbonCount > 0).ToList();
        Assert.Equal(ribbons.Count, m.RibbonCount);
        Assert.Equal(Invariants.Sha(m.Data), m.Hash);

        int Type(byte raw) => pk.Format > 2 ? raw : (int)(raw switch // the numbers used inside the Game Boy games
        {
            0 => MoveType.Normal, 1 => MoveType.Fighting, 2 => MoveType.Flying, 3 => MoveType.Poison, 4 => MoveType.Ground, 5 => MoveType.Rock, 7 => MoveType.Bug, 8 => MoveType.Ghost, 9 => MoveType.Steel,
            20 => MoveType.Fire, 21 => MoveType.Water, 22 => MoveType.Grass, 23 => MoveType.Electric, 24 => MoveType.Psychic, 25 => MoveType.Ice, 26 => MoveType.Dragon, 27 => MoveType.Dark,
            _ => throw new ArgumentOutOfRangeException(nameof(raw), raw, null),
        });
    }

    [Fact]
    public void Game_Boy_types_have_their_real_names()
    {
        foreach (var (sav, species, type1, type2) in ((SaveFile, Species, string, string)[])[(new SAV1(LanguageID.English, GameVersion.RB), Species.Charizard, "Fuego", "Volador"), (new SAV1(LanguageID.English, GameVersion.RB), Species.Caterpie, "Bicho", ""),
            (new SAV2(LanguageID.English, GameVersion.C), Species.Tyranitar, "Roca", "Siniestro"), (new SAV2(LanguageID.English, GameVersion.C), Species.Gengar, "Fantasma", "Veneno")])
        {
            var m = SaveService.Describe(SaveFactory.Pokemon(sav, new Random(1), (ushort)species), 0, 0, false);
            Assert.Equal((type1, type2), (m.Type1Name, m.Type2Name));
        }
    }

    /// <summary>The stored binary is read here byte by byte from the documented layouts, without PKHeX in between.</summary>
    [Theory, MemberData(nameof(Games))]
    public void Stored_binary_follows_the_documented_layout(GameVersion game)
    {
        foreach (var pk in Sample(game, 23, 40))
        {
            var m = SaveService.Describe(pk, 0, 0, false);
            var d = m.Generation < 3 ? m.Data[3..] : m.Data; // Gen 1-2 are stored as a list of one: count, species, 0xFF
            int U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o));
            uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
            int B16(int o) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(o));
            int B24(int o) => (d[o] << 16) | B16(o + 1);
            int[] Packed(uint iv) => [(int)iv & 31, (int)(iv >> 5) & 31, (int)(iv >> 10) & 31, (int)(iv >> 20) & 31, (int)(iv >> 25) & 31, (int)(iv >> 15) & 31];
            int[] Dv(int o) // HP comes from the lowest bit of the other four
            {
                int atk = d[o] >> 4, def = d[o] & 15, spe = d[o + 1] >> 4, spc = d[o + 1] & 15;
                return [(atk & 1) << 3 | (def & 1) << 2 | (spe & 1) << 1 | (spc & 1), atk, def, spc, spc, spe];
            }
            switch (m.Generation)
            {
                case 1:
                    Assert.Equal([d[8], d[9], d[10], d[11]], m.Moves);
                    Assert.Equal((B16(0x0C), B24(0x0E)), (m.Tid, (int)m.Exp));
                    Assert.Equal([B16(0x11), B16(0x13), B16(0x15), B16(0x19), B16(0x19), B16(0x17)], m.EVs);
                    Assert.Equal(Dv(0x1B), m.IVs);
                    Assert.Equal((d[0x1D] & 63, d[0x1D] >> 6), (m.PP[0], m.PPUps[0]));
                    break;
                case 2:
                    Assert.Equal((d[0], d[1], B16(6), B24(8)), ((byte)m.Species, (byte)m.Item, m.Tid, (int)m.Exp));
                    Assert.Equal([d[2], d[3], d[4], d[5]], m.Moves);
                    Assert.Equal([B16(0x0B), B16(0x0D), B16(0x0F), B16(0x13), B16(0x13), B16(0x11)], m.EVs);
                    Assert.Equal(Dv(0x15), m.IVs);
                    Assert.Equal((d[0x1B], d[0x1F]), ((byte)m.Friendship, (byte)m.Level));
                    break;
                case 3:
                    Assert.Equal((U32(0), U16(4), U16(6)), ((uint)m.Pid, m.Tid, m.Sid));
                    Assert.Equal((U16(0x22), U32(0x24), d[0x29]), (m.Item, (uint)m.Exp, (byte)m.Friendship));
                    Assert.Equal([U16(0x2C), U16(0x2E), U16(0x30), U16(0x32)], m.Moves);
                    Assert.Equal([d[0x38], d[0x39], d[0x3A], d[0x3C], d[0x3D], d[0x3B]], m.EVs);
                    Assert.Equal(d[0x45], m.MetLocation);
                    Assert.Equal(Packed(U32(0x48)), m.IVs);
                    Assert.Equal((int)(U32(0) % 25), m.Nature);
                    break;
                case 4 or 5:
                    Assert.Equal((U32(0), U16(8), U16(0x0A), U16(0x0C), U16(0x0E)), ((uint)m.Pid, m.Species, m.Item, m.Tid, m.Sid));
                    Assert.Equal((U32(0x10), d[0x14], d[0x15]), ((uint)m.Exp, (byte)m.Friendship, (byte)m.Ability));
                    Assert.Equal([d[0x18], d[0x19], d[0x1A], d[0x1C], d[0x1D], d[0x1B]], m.EVs);
                    Assert.Equal([U16(0x28), U16(0x2A), U16(0x2C), U16(0x2E)], m.Moves);
                    Assert.Equal(Packed(U32(0x38)), m.IVs);
                    Assert.Equal((d[0x40] >> 3, d[0x84] & 127), (m.Form, m.MetLevel));
                    if (m.Generation == 5) Assert.Equal(d[0x41], m.Nature);
                    else Assert.Equal((int)(U32(0) % 25), m.Nature);
                    break;
                default:
                    Assert.Equal((U32(0), U16(8), U16(0x0A), U16(0x0C), U16(0x0E)), ((uint)m.EncryptionConstant, m.Species, m.Item, m.Tid, m.Sid));
                    Assert.Equal((U32(0x10), d[0x14], U32(0x18), d[0x1C], d[0x1D] >> 3), ((uint)m.Exp, (byte)m.Ability, (uint)m.Pid, (byte)m.Nature, m.Form));
                    Assert.Equal([d[0x1E], d[0x1F], d[0x20], d[0x22], d[0x23], d[0x21]], m.EVs);
                    Assert.Equal([U16(0x5A), U16(0x5C), U16(0x5E), U16(0x60)], m.Moves);
                    Assert.Equal(Packed(U32(0x74)), m.IVs);
                    Assert.Equal((U16(0xDA), d[0xDC], d[0xDD] & 127), (m.MetLocation, (byte)m.Ball, m.MetLevel));
                    break;
            }
            uint exp = Experience.GetEXP((byte)m.Level, pk.PersonalInfo.EXPGrowth);
            Assert.True(m.Exp >= exp && (m.Level == 100 || m.Exp < Experience.GetEXP((byte)(m.Level + 1), pk.PersonalInfo.EXPGrowth)));
        }
    }

    [Theory, MemberData(nameof(Games))]
    public void Stored_binary_rebuilds_the_same_Pokemon(GameVersion game)
    {
        foreach (var pk in Sample(game, 31, 150))
        {
            // Gen 1-2 deduce the nickname flag when reading, so those go through their binary once first.
            var read = pk is PK1 or PK2 ? EntityFormat.GetFromBytes(SaveService.Describe(pk, 0, 0, false).Data, pk.Context)! : pk;
            AssertBlob(SaveService.Describe(read, 4, 5, false));
        }
    }

    private static void AssertBlob(Mon m) => Assert.Equal(Invariants.Json(m), Invariants.Json(SaveService.FromBlob([.. m.Data], m.Generation, m.Box, m.Slot)));

    [Theory, MemberData(nameof(Games))]
    public void Conversion_to_Gen_7_matches_the_PKHeX_transfer(GameVersion game)
    {
        int converted = 0;
        foreach (var pk in Sample(game, 41, 60))
        {
            var original = SaveService.Describe(pk, 1, 2, false);
            var m = SaveService.ToLatest(original);
            Assert.Equal((original.Hash, original.Legal, original.LegalityReport, original.Marks, original.Format, original.Generation, original.MetLocationName),
                (m.Hash, m.Legal, m.LegalityReport, m.Marks, m.OriginalFormat, m.OriginalGeneration, m.OriginalMet));
            Assert.Equal(original.Data, m.OriginalData);
            var expected = pk is PK7 ? pk : EntityConverter.ConvertToType(pk.Clone(), typeof(PK7), out _);
            if (expected is null) { Assert.Equal(original.Data, m.Data); continue; }
            converted++;
            Assert.Equal(("pk7", 7), (m.Format, m.Generation));
            // Gen 1-2 transfers draw PID, IVs and nature at random, so only what the transfer fixes is compared.
            Assert.Equal((expected.Species, expected.Form, expected.OriginalTrainerName, expected.TID16, expected.CurrentLevel), ((ushort)m.Species, (byte)m.Form, m.OtName, (ushort)m.Tid, (byte)m.Level));
            Assert.Equal([expected.Move1, expected.Move2, expected.Move3, expected.Move4], m.Moves);
            if (pk.Format > 2) Assert.Equal([expected.IV_HP, expected.IV_ATK, expected.IV_DEF, expected.IV_SPA, expected.IV_SPD, expected.IV_SPE], m.IVs);
            if (expected.HeldItem != 0) Assert.Equal(expected.HeldItem, m.Item);
            if (m.Item != 0) Assert.True(ItemRestrictions.IsHeldItemAllowed(m.Item, EntityContext.Gen7) || m.Item == expected.HeldItem);
        }
        Assert.NotEqual(0, converted);
    }

    [Theory, MemberData(nameof(Games))]
    public void Deposit_and_withdraw_conserve_every_Pokemon(GameVersion game)
    {
        for (int seed = 0; seed < 3; seed++)
        {
            using var box = new Sandbox(SaveFactory.Filled(game, 100 + seed, 25, 2 + seed));
            Assert.StartsWith("deposited", Invariants.SaveRoundTrip(box, seed));
        }
    }

    [Theory, InlineData(GameVersion.C), InlineData(GameVersion.E), InlineData(GameVersion.HGSS), InlineData(GameVersion.OR), InlineData(GameVersion.US)]
    public void Database_columns_match_the_Pokemon(GameVersion game)
    {
        using var box = new Sandbox(SaveFactory.Filled(game, 5, 20));
        var save = box.Load();
        var mons = save.ReadAll();
        box.Db.Deposit(save, mons, 60);
        using var con = new SqliteConnection($"Data Source={box.Db.Path};Pooling=False");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT * FROM pokemon ORDER BY id";
        using var r = cmd.ExecuteReader();
        var stored = box.Db.Page(0).OfType<Mon>().ToArray();
        for (int i = 0; i < mons.Count; i++)
        {
            Assert.True(r.Read());
            var (m, o) = (stored[i], mons[i]); // text and numbers describe the converted Pokémon, original_* and hash the deposited one
            object V(string column) => r[column];
            Assert.Equal((o.Hash, o.Format, (long)o.Generation, (long)o.Box, (long)o.Slot, 60L + i), ((string)V("hash"), (string)V("original_format"), (long)V("original_generation"), (long)V("source_box"), (long)V("source_slot"), (long)V("box_pos")));
            Assert.Equal(o.Data, (byte[])V("original_data"));
            Assert.Equal(m.Data, (byte[])V("data"));
            (string, object)[] expected =
            [
                ("species", m.Species), ("form", m.Form), ("level", m.Level), ("exp", m.Exp), ("nature", m.Nature), ("ability", m.Ability), ("held_item", m.Item), ("gender", m.Gender),
                ("is_shiny", m.Shiny ? 1 : 0), ("is_egg", m.Egg ? 1 : 0), ("is_nicknamed", m.IsNicknamed ? 1 : 0), ("is_legal", o.Legal ? 1 : 0), ("ball", m.Ball), ("tid", m.Tid), ("sid", m.Sid), ("ot_gender", m.OtGender), ("language", m.Language),
                ("iv_hp", m.IVs[0]), ("iv_atk", m.IVs[1]), ("iv_def", m.IVs[2]), ("iv_spa", m.IVs[3]), ("iv_spd", m.IVs[4]), ("iv_spe", m.IVs[5]),
                ("ev_hp", m.EVs[0]), ("ev_atk", m.EVs[1]), ("ev_def", m.EVs[2]), ("ev_spa", m.EVs[3]), ("ev_spd", m.EVs[4]), ("ev_spe", m.EVs[5]),
                ("stat_hp", m.Stats[0]), ("stat_atk", m.Stats[1]), ("stat_def", m.Stats[2]), ("stat_spa", m.Stats[3]), ("stat_spd", m.Stats[4]), ("stat_spe", m.Stats[5]),
                ("move1", m.Moves[0]), ("move2", m.Moves[1]), ("move3", m.Moves[2]), ("move4", m.Moves[3]), ("move1_pp", m.PP[0]), ("move2_pp", m.PP[1]), ("move3_pp", m.PP[2]), ("move4_pp", m.PP[3]),
                ("move1_pp_ups", m.PPUps[0]), ("move2_pp_ups", m.PPUps[1]), ("move3_pp_ups", m.PPUps[2]), ("move4_pp_ups", m.PPUps[3]),
                ("origin_version", m.OriginVersion), ("met_location", m.MetLocation), ("met_level", m.MetLevel), ("egg_location", m.EggLocation), ("friendship", m.Friendship), ("pid", m.Pid), ("encryption_constant", m.EncryptionConstant),
                ("pokerus", m.Pokerus), ("ribbon_count", m.RibbonCount), ("game_marks", m.GameMarks), ("box_marks", o.GameMarks), ("type1", m.Type1), ("type2", m.Type2),
            ];
            foreach (var (name, value) in expected) Assert.True(Convert.ToInt64(value) == (long)V(name), $"{name}: {value} <> {V(name)}");
            (string, string)[] texts =
            [
                ("species_name", m.SpeciesName), ("nickname", m.Nickname), ("nature_name", m.NatureName), ("ability_name", m.AbilityName), ("held_item_name", m.ItemName), ("ot_name", m.OtName), ("ball_name", m.BallName),
                ("move1_name", m.MoveNames[0]), ("move2_name", m.MoveNames[1]), ("move3_name", m.MoveNames[2]), ("move4_name", m.MoveNames[3]), ("origin_game", m.OriginGame), ("met_location_name", m.MetLocationName), ("met_date", m.MetDate),
                ("egg_location_name", m.EggLocationName), ("egg_date", m.EggDate), ("hidden_power", m.HiddenPower), ("ribbons", m.Ribbons), ("legality_report", o.LegalityReport), ("original_met_location_name", o.MetLocationName),
                ("type1_name", m.Type1Name), ("type2_name", m.Type2Name), ("format", m.Format),
            ];
            foreach (var (name, value) in texts) Assert.True(value == (string)V(name), $"{name}: {value} <> {V(name)}");
        }
        Assert.False(r.Read());
    }

    /// <summary>Hundreds of random Box operations, compared after each one with a plain dictionary that applies the same rules.</summary>
    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4)]
    public void Box_behaves_like_an_in_memory_model(int seed)
    {
        using var box = new Sandbox(SaveFactory.Filled(GameVersion.E, seed, 80, 2));
        var save = box.Load();
        var db = box.Db;
        db.Deposit(save, save.ReadAll());
        var model = db.Page(0).Concat(db.Page(1)).OfType<Mon>().ToDictionary(m => m.Id);
        var names = new Dictionary<int, string>();
        Assert.True(model.Count > 70);
        var rnd = new Random(seed);
        long Pick() => model.Keys.ElementAt(rnd.Next(model.Count));
        void Place(long id, int pos) => model[id] = model[id] with { Pos = pos };

        for (int step = 0; step < 150; step++)
        {
            switch (rnd.Next(7))
            {
                case 0 or 1:
                {
                    var (id, target) = (Pick(), rnd.Next(200));
                    if (model.Values.FirstOrDefault(m => m.Pos == target) is { } other) Place(other.Id, model[id].Pos);
                    Place(id, target);
                    db.Move(id, target);
                    break;
                }
                case 2:
                {
                    var ids = model.Keys.OrderBy(_ => rnd.Next()).Take(rnd.Next(1, 8)).ToList();
                    int pos = rnd.Next(200);
                    db.MoveMany(ids, pos);
                    var used = model.Values.Where(m => !ids.Contains(m.Id)).Select(m => m.Pos).ToHashSet();
                    foreach (long id in ids)
                    {
                        while (used.Contains(pos)) pos++;
                        Place(id, pos++);
                    }
                    break;
                }
                case 3:
                {
                    var changes = model.Keys.OrderBy(_ => rnd.Next()).Take(3).Select(id => (id, rnd.Next(64))).ToList();
                    db.SetMarks(changes);
                    foreach (var (id, marks) in changes) model[id] = model[id] with { Marks = marks };
                    break;
                }
                case 4:
                {
                    var (number, name) = (rnd.Next(4), rnd.Next(3) == 0 ? "" : "Box '" + rnd.Next(100));
                    db.RenameBox(number, name);
                    if (name.Length == 0) names.Remove(number); else names[number] = name;
                    break;
                }
                case 5 when model.Count > 40:
                {
                    long id = Pick();
                    db.Release([id]);
                    model.Remove(id);
                    break;
                }
                case 6 when rnd.Next(3) == 0:
                {
                    int order = rnd.Next(BoxDatabase.Orders.Length);
                    db.Reorder(order);
                    int n = 0;
                    foreach (var m in Sorted(model.Values, order).ToList()) Place(m.Id, n++);
                    break;
                }
            }
            int last = model.Values.Max(m => m.Pos) / BoxDatabase.PageSize;
            Assert.Equal(last + 2, db.BoxCount());
            for (int b = 0; b <= last + 1; b++)
            {
                var (name, mons) = db.Box(b);
                Assert.Equal(names.GetValueOrDefault(b, $"Caja {b + 1}"), name);
                for (int i = 0; i < mons.Length; i++)
                {
                    var expected = model.Values.FirstOrDefault(m => m.Pos == b * BoxDatabase.PageSize + i);
                    Assert.Equal((expected?.Id, expected?.Hash, expected?.Marks), (mons[i]?.Id, mons[i]?.Hash, mons[i]?.Marks));
                    if (mons[i] is { } m) Assert.Equal((b, i), (m.Box, m.Slot));
                }
            }
        }

        foreach (string text in (string[])["", "a", "NICK", "OTB", "%", "_", @"\", "zzz"])
            foreach (int legality in (int[])[0, 1, 2])
                foreach (bool marked in (bool[])[false, true])
                    for (int sort = 0; sort < 4; sort++)
                    {
                        var filter = new BoxFilter(text, seed % 2, seed == 3, sort, marked, legality);
                        bool Has(string s) => s.Contains(text, StringComparison.OrdinalIgnoreCase);
                        var hits = model.Values.Where(m => (Has(m.SpeciesName) || Has(m.Nickname) || Has(m.OtName)) && (!filter.ShinyOnly || m.Shiny) && (!marked || m.Marks != 0) && (legality == 0 || m.Legal == (legality == 1)));
                        var expected = Sorted(hits, sort switch { 1 => 1, 2 => 4, 3 => 5, _ => 6 }).Select(m => m.Id).ToList();
                        Assert.Equal(expected.Count, db.Count(filter));
                        Assert.Equal(expected, Enumerable.Range(0, 3).SelectMany(p => db.Page(p, filter)).OfType<Mon>().Select(m => m.Id));
                    }
    }

    /// <summary>The same criteria as BoxDatabase.Reorder. SQLite's NOCASE only folds A-Z.</summary>
    private static IEnumerable<Mon> Sorted(IEnumerable<Mon> mons, int order)
    {
        static string Fold(Mon m) => string.Concat(m.SpeciesName.Select(c => char.IsAsciiLetterUpper(c) ? char.ToLowerInvariant(c) : c));
        return order switch
        {
            1 => mons.OrderBy(m => m.Species).ThenBy(m => m.Form).ThenBy(m => m.Id),
            2 => mons.OrderBy(m => m.Type1).ThenBy(m => m.Type2).ThenBy(m => m.Species).ThenBy(m => m.Form).ThenBy(m => m.Id),
            3 => mons.OrderBy(m => m.OriginVersion).ThenBy(m => m.Species).ThenBy(m => m.Form).ThenBy(m => m.Id),
            4 => mons.OrderByDescending(m => m.Level).ThenBy(m => m.Species).ThenBy(m => m.Id),
            5 => mons.OrderBy(Fold, StringComparer.Ordinal).ThenBy(m => m.Id),
            6 => mons.OrderBy(m => m.Id),
            _ => mons.OrderBy(m => m.Pos),
        };
    }
}
