using Microsoft.Data.Sqlite;
using PKHeX.Core;

namespace PokemonBox.Tests;

/// <summary>The promises of the manual: nothing is lost, nothing is duplicated, foreign files cannot do harm and old databases keep working.</summary>
public class RulesTests
{
    private static byte[] Emerald(int seed = 1) => SaveFactory.Filled(GameVersion.E, seed);

    private static object? Sql(Sandbox box, string sql, params (string, object)[] args)
    {
        using var con = new SqliteConnection($"Data Source={box.Db.Path};Pooling=False");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v);
        return cmd.ExecuteScalar();
    }

    /// <summary>Runs something that must fail and checks that neither the save nor the Box noticed.</summary>
    private static T Refused<T>(Sandbox box, Action action) where T : Exception
    {
        var before = File.ReadAllBytes(box.SavePath);
        int count = box.Db.Count();
        var e = Assert.Throws<T>(action);
        Assert.Equal(before, File.ReadAllBytes(box.SavePath));
        Assert.Equal(count, box.Db.Count());
        Assert.Empty(box.Leftovers());
        Assert.Empty(box.Backups());
        return e;
    }

    // ---------- Loading ----------

    [Fact]
    public void Files_that_are_not_supported_saves_are_refused_with_a_message()
    {
        using var box = new Sandbox(init: false);
        Assert.Equal("El archivo no existe.", Assert.Throws<FileNotFoundException>(() => box.Load()).Message);
        foreach (int size in (int[])[0, 1, 0x8000, 0x20000, (16 << 20) + 1])
        {
            File.WriteAllBytes(box.SavePath, new byte[size]);
            var e = Assert.Throws<InvalidDataException>(() => box.Load());
            Assert.Contains(size is 0 or > 16 << 20 ? "tamaño no válido" : "no es una partida de Pokémon reconocible.", e.Message);
        }
        var demo = new byte[23040]; // the Omega Ruby and Alpha Sapphire demo: recognised, but not a main game
        "FEEB"u8.CopyTo(demo.AsSpan(demo.Length - 0x1F0));
        File.WriteAllBytes(box.SavePath, demo);
        Assert.Contains("SAV6AODemo", Assert.Throws<NotSupportedException>(() => box.Load()).Message);
    }

    [Theory, InlineData(GameVersion.RB, "Rojo/Azul"), InlineData(GameVersion.GS, "Oro/Plata"), InlineData(GameVersion.DP, "Diamante/Perla"), InlineData(GameVersion.E, "Esmeralda"), InlineData(GameVersion.US, "Ultrasol")]
    public void Save_knows_its_game_and_whether_it_can_receive(GameVersion game, string name)
    {
        using var box = new Sandbox(SaveFactory.Filled(game, 1), init: false);
        var save = box.Load();
        Assert.Equal((name, game == GameVersion.US), (save.Game, save.CanReceive));
        Assert.Equal("Equipo", save.BoxName(SaveService.PartyBox));
        Assert.All(Enumerable.Range(0, save.BoxCount), b => Assert.NotEqual("", save.BoxName(b)));
    }

    [Fact]
    public void File_name_tells_apart_the_games_that_share_a_format()
    {
        using var box = new Sandbox(init: false);
        string file = Path.Combine(box.Dir, "Pokemon - Blue Version.sav");
        File.WriteAllBytes(file, SaveFactory.Filled(GameVersion.RB, 1));
        Assert.Equal("Azul [INT]/Verde [JP]", SaveService.Load(file).Game);
        file = Path.Combine(box.Dir, "Pokemon - LeafGreen Version.sav");
        File.WriteAllBytes(file, SaveFactory.Filled(GameVersion.FRLG, 1));
        Assert.Equal("Verde Hoja", SaveService.Load(file).Game);
    }

    [Fact]
    public void Empty_box_names_fall_back_to_the_number()
    {
        using var box = new Sandbox(SaveFactory.Filled(GameVersion.E, 1), init: false);
        var sav = SaveFactory.Parse(File.ReadAllBytes(box.SavePath));
        ((IBoxDetailName)sav).SetBoxName(1, "MINE");
        ((IBoxDetailName)sav).SetBoxName(2, "");
        File.WriteAllBytes(box.SavePath, sav.Write().ToArray());
        var save = box.Load();
        Assert.Equal(("MINE", "Caja 3"), (save.BoxName(1), save.BoxName(2)));
    }

    [Theory, InlineData("a\u0000b", "ab"), InlineData("\u202Eevil\u2066", "evil"), InlineData("x\u2028y\u2029z\u200B", "xyz"), InlineData("Ñandú ♂ ピカチュウ", "Ñandú ♂ ピカチュウ"), InlineData("plain ~", "plain ~"), InlineData("\u007F", "")]
    public void Names_lose_control_and_invisible_characters(string text, string clean) => Assert.Equal(clean, SaveService.Clean(text));

    [Fact]
    public void Language_changes_every_game_name_and_unknown_codes_mean_Spanish()
    {
        try
        {
            var pk = SaveFactory.Pokemon(SaveFactory.Parse(SaveFactory.Empty(GameVersion.E)), new Random(1), (ushort)Species.Treecko);
            foreach (string code in SaveService.Languages)
            {
                SaveService.Language = code;
                Assert.Equal(code, SaveService.Language);
                Assert.Equal(GameInfo.GetStrings(code).Move[pk.Move1], SaveService.Describe(pk, 0, 0, false).MoveNames[0]);
            }
            SaveService.Language = "xx";
            Assert.Equal("es", SaveService.Language);
            Assert.Equal(GameInfo.GetStrings("es").Move[pk.Move1], SaveService.Describe(pk, 0, 0, false).MoveNames[0]);
        }
        finally { SaveService.Language = "es"; }
    }

    // ---------- Details of one Pokémon ----------

    [Fact]
    public void Sprites_follow_the_PKHeX_file_names()
    {
        static string Sprite(PKM pk) => SaveService.Describe(pk, 0, 0, false).Sprite;
        PK7 New(Species s, byte form = 0, byte gender = 0) => new() { Species = (ushort)s, Form = form, Gender = gender, PID = 0x12345678, TID16 = 1 };
        Assert.Equal("b_25", Sprite(New(Species.Pikachu)));
        Assert.Equal("b_25-1", Sprite(New(Species.Pikachu, 1)));
        Assert.Equal("b_25-1c", Sprite(new PK6 { Species = 25, Form = 1, PID = 0x12345678, TID16 = 1 }));
        Assert.Equal("b_26-1", Sprite(New(Species.Raichu, 1)));
        Assert.Equal("b_414", Sprite(New(Species.Mothim, 1)));
        Assert.Equal("b_664", Sprite(New(Species.Scatterbug, 3)));
        Assert.Equal("b_778", Sprite(New(Species.Mimikyu, 1)));
        Assert.Equal("b_521f", Sprite(New(Species.Unfezant, 0, 1)));
        Assert.Equal("b_521", Sprite(New(Species.Unfezant)));
        Assert.Equal("b_25", Sprite(New(Species.Pikachu, 0, 1)));
        var shiny = New(Species.Hippowdon, 0, 1);
        shiny.PID = 1; // PID xor TID below 16
        Assert.Equal("b_450fs", Sprite(shiny));
        shiny.IsEgg = true;
        Assert.Equal("b_egg", Sprite(shiny));
    }

    [Fact]
    public void Game_marks_become_a_bitmask_in_the_order_of_the_Box()
    {
        static int Marks(PKM pk, params int[] on)
        {
            foreach (int i in on)
                if (pk is IAppliedMarkings<bool> b) b.SetMarking(i, true); else ((IAppliedMarkings<MarkingColor>)pk).SetMarking(i, MarkingColor.Pink);
            return SaveService.Describe(pk, 0, 0, false).GameMarks;
        }
        Assert.Equal([0b0001, 0b0100, 0b0010, 0b1000, 0b1111], [Marks(new PK3 { Species = 1 }, 0), Marks(new PK3 { Species = 1 }, 1), Marks(new PK3 { Species = 1 }, 2), Marks(new PK3 { Species = 1 }, 3), Marks(new PK3 { Species = 1 }, 0, 1, 2, 3)]);
        Assert.Equal([0b000010, 0b100000], [Marks(new PK4 { Species = 1 }, 1), Marks(new PK4 { Species = 1 }, 5)]);
        Assert.Equal([0b000100, 0b110001], [Marks(new PK7 { Species = 1 }, 2), Marks(new PK7 { Species = 1 }, 0, 4, 5)]);
        Assert.Equal(0, SaveService.Describe(new PK2 { Species = 1 }, 0, 0, false).GameMarks);
    }

    [Fact]
    public void Ribbons_pokerus_eggs_and_items_are_described()
    {
        var pk = new PK4 { Species = 25, RibbonChampionSinnoh = true, RibbonEffort = true, HeldItem = 1, Version = GameVersion.D, IsEgg = true, EggLocation = 2000, EggMetDate = new(2010, 5, 6), PokerusState = 0x12 };
        var m = SaveService.Describe(pk, 0, 0, false);
        Assert.Equal((2, 1, "Master Ball", "2010-05-06"), (m.RibbonCount, m.Pokerus, m.ItemName, m.EggDate));
        Assert.Equal(2, m.Ribbons.Split(", ").Length);
        Assert.NotEqual("", m.EggLocationName);
        pk.PokerusState = 0x10;
        (pk.HeldItem, pk.EggLocation) = (0, 0);
        m = SaveService.Describe(pk, 0, 0, false);
        Assert.Equal((2, "", ""), (m.Pokerus, m.ItemName, m.EggLocationName));
    }

    [Fact]
    public void Transfer_keeps_held_items_and_leaves_eggs_alone()
    {
        static Mon Latest(PKM pk) => SaveService.ToLatest(SaveService.Describe(pk, 3, 4, false) with { Id = 9, Pos = 8 });
        var trainer = new SimpleTrainerInfo(GameVersion.D) { OT = "Ash", Language = 2 };
        var pk4 = new PK4 { Species = 25, HeldItem = 234, OriginalTrainerName = "Ash", Nickname = "PIKACHU", Language = 2, CurrentLevel = 20, Version = GameVersion.D, Move1 = 84, PID = 77 }; // Leftovers
        var m = Latest(pk4);
        Assert.Equal(("pk7", 234, 9L, 8, 3, 4), (m.Format, m.Item, m.Id, m.Pos, m.Box, m.Slot));
        Assert.True(((PK7)EntityFormat.GetFromBytes(m.Data.ToArray(), EntityContext.Gen7)!).ChecksumValid);
        pk4.HeldItem = 112; // Griseous Orb exists in both; Explorer Kit does not
        Assert.Equal(112, Latest(pk4).Item);
        pk4.HeldItem = 428;
        Assert.Equal(0, Latest(pk4).Item);
        pk4.IsEgg = true;
        var egg = Latest(pk4);
        Assert.Equal(("pk4", true, "pk4", 4), (egg.Format, egg.Egg, egg.OriginalFormat, egg.OriginalGeneration));
        Assert.Equal(234, Latest(new PK3 { Species = 25, HeldItem = 200, OriginalTrainerName = "ASH", Nickname = "PIKACHU", Language = 2, CurrentLevel = 20, Version = GameVersion.E, Move1 = 84, PID = 77 }).Item);
    }

    [Theory, InlineData(0), InlineData(8), InlineData(-1)]
    public void Binaries_of_unknown_generations_or_sizes_are_refused(int generation)
    {
        var data = SaveService.Describe(new PK7 { Species = 1 }, 0, 0, false).Data;
        Assert.Contains("ilegibles", Assert.Throws<InvalidDataException>(() => SaveService.FromBlob(data, generation)).Message);
        Assert.Throws<InvalidDataException>(() => SaveService.FromBlob(data, 3));
        Assert.Throws<InvalidDataException>(() => SaveService.FromBlob([], 7));
        Assert.Throws<InvalidDataException>(() => SaveService.FromBlob(new byte[232], 7)); // species 0
        Assert.Equal(1, SaveService.FromBlob(data, 7).Species);
    }

    [Fact]
    public void Met_locations_use_the_list_of_the_right_game()
    {
        static string Place(PKM pk, GameVersion version, ushort location)
        {
            (pk.Species, pk.Version, pk.MetLocation) = (1, version, location);
            return SaveService.Describe(pk, 0, 0, false).MetLocationName;
        }
        Assert.Equal(["", "", "Pueblo Primavera"], [Place(new PK1(), GameVersion.RBY, 0), Place(new PK2(), GameVersion.GSC, 0), Place(new PK2(), GameVersion.GSC, 1)]);
        Assert.Equal(["Villa Raíz", "Ruta 101", "Ruta 201"], [Place(new PK3(), GameVersion.E, 0), Place(new PK3(), GameVersion.E, 16), Place(new PK4(), GameVersion.D, 16)]);
        Assert.Equal(["Ruta 3", "Ruta 3 (Senda Despejada)", "Mar de Melemele"], [Place(new PK5(), GameVersion.B, 16), Place(new PK6(), GameVersion.X, 16), Place(new PK7(), GameVersion.SN, 16)]);
        // Anything that came up from Gen 3 or 4 went through Gen 5's transfer, whatever format it has now.
        Assert.Equal(["Pokétransfer", "Pokétransfer", "Pokétransfer"], [Place(new PK5(), GameVersion.D, 30001), Place(new PK5(), GameVersion.E, 30001), Place(new PK7(), GameVersion.D, 30001)]);
        Assert.NotEqual("Pokétransfer", Place(new PK7(), GameVersion.SN, 30001));
        Assert.Equal("Pareja guardería", SaveService.Describe(new PK4 { Species = 1, Version = GameVersion.D, EggLocation = 2000 }, 0, 0, false).EggLocationName);
    }

    [Theory, InlineData(GameVersion.RBY, "Rojo/Azul/Amarillo"), InlineData(GameVersion.GSC, "Oro/Plata/Cristal"), InlineData(GameVersion.DP, "Diamante/Perla"), InlineData(GameVersion.D, "Diamante"), InlineData((GameVersion)250, "250")]
    public void Origin_games_have_a_name(GameVersion version, string name) => Assert.Equal(name, SaveService.Describe(new PK4 { Species = 1, Version = version }, 0, 0, false).OriginGame);

    [Fact]
    public void A_Pokemon_still_in_a_save_has_no_Box_data()
    {
        var m = SaveService.Describe(new PK1 { Species = 1 }, 0, 0, false);
        Assert.Equal((0L, 0, "", "", 0, ""), (m.Id, m.Pos, m.OriginalFormat, m.OriginalMet, m.OriginalGeneration, m.AbilityName));
        Assert.Equal(["", "", "", ""], m.MoveNames);
        Assert.Empty(m.OriginalData);
        Assert.Equal(["es", "en", "fr", "it", "de", "ja", "ko", "zh-Hans"], SaveService.Languages);
    }

    [Fact]
    public void Contest_ribbon_counters_count_as_ribbons()
    {
        var m = SaveService.Describe(new PK3 { Species = 1, RibbonCountG3Cool = 2 }, 0, 0, false);
        Assert.Equal(1, m.RibbonCount);
        Assert.NotEqual("", m.Ribbons);
    }

    // ---------- Locked slots ----------

    [Theory, InlineData(GameVersion.E, 0x1C, 0), InlineData(GameVersion.DP, 6, -1), InlineData(GameVersion.X, 6, -1), InlineData(GameVersion.SN, 6, -1)]
    public void Damaged_Pokemon_are_shown_but_never_leave(GameVersion game, int checksum, int species)
    {
        var sav = SaveFactory.Parse(SaveFactory.Filled(game, 1));
        var raw = new byte[sav.SIZE_BOXSLOT];
        sav.GetBoxSlotRaw(0, 0, raw);
        raw[checksum] ^= 0xFF;
        sav.SetBoxSlotRaw(raw, 0, 0);
        using var box = new Sandbox(sav.Write().ToArray());
        var save = box.Load();
        var damaged = save.ReadBox(0)[0]!;
        Assert.True(damaged.Locked);
        if (species == 0) Assert.Equal("Datos dañados", damaged.SpeciesName); // Gen 3 hides what it was
        Assert.False(save.ReadBox(0)[1]!.Locked);
        Assert.DoesNotContain(damaged, save.Depositable(save.ReadAll()));
    }

    [Theory, InlineData(GameVersion.C, 253), InlineData(GameVersion.X, 800)]
    public void Species_that_do_not_exist_in_the_game_never_leave(GameVersion game, int species)
    {
        var sav = SaveFactory.Parse(SaveFactory.Filled(game, 1));
        var pk = sav.GetBoxSlotAtIndex(0);
        pk.Species = (ushort)species;
        pk.RefreshChecksum();
        sav.SetBoxSlotAtIndex(pk, 0, EntityImportSettings.None);
        using var box = new Sandbox(sav.Write().ToArray());
        var mons = box.Load().ReadAll();
        Assert.True(mons[0].Locked);
        Assert.All(mons[1..], m => Assert.False(m.Locked));
        Assert.Throws<InvalidDataException>(() => SaveService.FromBlob(mons[0].Data, mons[0].Generation));
    }

    [Fact]
    public void Party_always_keeps_one_Pokemon()
    {
        using var box = new Sandbox(SaveFactory.Filled(GameVersion.E, 1, 12, 3));
        var save = box.Load();
        var party = save.ReadBox(SaveService.PartyBox).OfType<Mon>().ToList();
        Assert.Equal(3, party.Count);
        Assert.All(party, m => Assert.False(m.Locked));
        Assert.Equal(party[1..], save.Depositable(party));
        Assert.Equal(party[..2], save.Depositable(party[..2]));
        Assert.Contains("sin equipo", Refused<InvalidOperationException>(box, () => box.Db.Deposit(save, party)).Message);
        box.Db.Deposit(save, party[..2]); // the first two: the third moves up to first place
        Assert.Equal([party[2].Hash], box.Load().ReadBox(SaveService.PartyBox).OfType<Mon>().Select(m => m.Hash));
        Assert.True(box.Load().ReadBox(SaveService.PartyBox)[0]!.Locked); // the last one can no longer leave
    }

    [Fact]
    public void Full_party_can_be_deposited_except_the_first()
    {
        using var box = new Sandbox(SaveFactory.Filled(GameVersion.E, 1, 12, 6));
        var party = box.Load().ReadBox(SaveService.PartyBox);
        Assert.All(party, m => Assert.False(m!.Locked));
        Assert.Equal((5, 0, 0), box.Db.Deposit(box.Load(), box.Load().Depositable(party.OfType<Mon>())));
        Assert.Equal(party[0]!.Hash, box.Load().ReadBox(SaveService.PartyBox).OfType<Mon>().Single().Hash);
    }

    [Theory, InlineData(7), InlineData(200)]
    public void Impossible_party_count_locks_the_party(byte count)
    {
        var sav = (SAV3E)SaveFactory.Parse(Emerald());
        sav.Large[0x234] = count;
        using var box = new Sandbox(sav.Write().ToArray(), init: false);
        var party = box.Load().ReadBox(SaveService.PartyBox);
        Assert.Equal(6, party.Length);
        Assert.All(party, m => Assert.True(m!.Locked));
    }

    // ---------- Deposit ----------

    [Fact]
    public void Deposit_is_refused_if_another_program_wrote_to_the_save()
    {
        using var box = new Sandbox(Emerald(1));
        var save = box.Load();
        File.WriteAllBytes(box.SavePath, Emerald(2));
        Assert.Contains("Otro programa", Refused<IOException>(box, () => box.Db.Deposit(save, save.ReadAll())).Message);
    }

    [Fact]
    public void Pending_save_checks_the_file_again_before_replacing_it()
    {
        using var box = new Sandbox(Emerald(1));
        var save = box.Load();
        var mons = save.ReadAll();
        var pending = save.PrepareRemoval(mons);
        Assert.Single(box.Leftovers());
        Assert.Single(box.Backups());
        File.WriteAllBytes(box.SavePath, Emerald(2)); // the emulator saves right in between
        Assert.Throws<IOException>(pending.Commit);
        pending.Dispose();
        Assert.Equal(Emerald(2), File.ReadAllBytes(box.SavePath));
        Assert.Empty(box.Leftovers());
        Assert.Single(box.Backups()); // once the swap was attempted the copy is kept
    }

    [Fact]
    public void Abandoning_a_pending_save_leaves_the_folder_as_it_was()
    {
        using var box = new Sandbox(Emerald(), init: false);
        var save = box.Load();
        save.PrepareRemoval(save.ReadAll()).Dispose();
        Assert.Equal([box.SavePath], Directory.GetFiles(box.Dir));
        Assert.Equal(Emerald(), File.ReadAllBytes(box.SavePath));
    }

    [Fact]
    public void Deposit_is_refused_when_the_slot_holds_another_Pokemon()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        var mons = save.ReadAll();
        Assert.Contains("no coinciden", Refused<InvalidOperationException>(box, () => box.Db.Deposit(save, [mons[0] with { Slot = mons[1].Slot }])).Message);
    }

    [Fact]
    public void Read_only_saves_are_refused()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        new FileInfo(box.SavePath).IsReadOnly = true;
        try { Assert.Contains("solo lectura", Refused<UnauthorizedAccessException>(box, () => box.Db.Deposit(save, save.ReadAll())).Message); }
        finally { new FileInfo(box.SavePath).IsReadOnly = false; }
    }

    [Fact]
    public void Clones_are_stored_once_and_still_leave_the_save()
    {
        var sav = SaveFactory.Parse(Emerald());
        sav.SetBoxSlotAtIndex(sav.GetBoxSlotAtIndex(0), 5, 5, EntityImportSettings.None);
        using var box = new Sandbox(sav.Write().ToArray());
        var save = box.Load();
        var mons = save.ReadAll();
        Assert.Equal((mons.Count - 1, 1, 0), box.Db.Deposit(save, mons));
        Assert.Empty(box.Load().ReadAll());
    }

    [Fact]
    public void Any_conflict_other_than_a_clone_cancels_the_deposit()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        Sql(box, "CREATE UNIQUE INDEX planted ON pokemon(source_box)");
        Refused<SqliteException>(box, () => box.Db.Deposit(save, save.ReadAll()));
    }

    [Fact]
    public void Deposit_fills_free_places_from_the_chosen_one_and_updates_its_save()
    {
        using var box = new Sandbox(Emerald(1));
        var save = box.Load();
        var mons = save.ReadAll();
        Assert.Equal((2, 0, 61), box.Db.Deposit(save, mons[..2], 61));
        save = box.Load();
        Assert.Equal((3, 0, 60), box.Db.Deposit(save, mons[2..5], 60)); // 60 is free, 61 and 62 are taken
        Assert.Equal([60, 61, 62, 63, 64], box.Db.Box(1).Mons.OfType<Mon>().Select(m => m.Pos));
        Assert.Equal(-1, box.Db.Deposit(box.Load(), []).FirstPos);
        var entry = Assert.Single(box.Db.Saves()); // the same save is one entry, however many times it deposits
        Assert.Equal($"Esmeralda · Ash ({save.Sav.TID16:00000})", entry.Label);
        Assert.Equal((5, 0), (box.Db.Count(new(SaveId: entry.Id)), box.Db.Count(new(SaveId: entry.Id + 1))));
        Assert.Equal(box.SavePath, Sql(box, "SELECT path FROM saves"));
    }

    [Fact]
    public void Red_and_Blue_boxes_are_emptied_even_if_never_switched()
    {
        var sav = (SAV1)SaveFactory.Parse(SaveFactory.Empty(GameVersion.RB));
        var rnd = new Random(1);
        for (int i = 0; i < 2; i++) sav.SetPartySlotAtIndex(SaveFactory.Pokemon(sav, rnd), i, EntityImportSettings.None);
        for (int i = 0; i < 3; i++) sav.SetBoxSlotAtIndex(SaveFactory.Pokemon(sav, rnd), i, EntityImportSettings.None);
        sav = (SAV1)SaveFactory.Parse(sav.Write().ToArray());
        sav.BoxesInitialized = false;
        var raw = sav.Data.ToArray();
        raw[0x3523] = SumComplement(raw.AsSpan(0x2598, 0x3523 - 0x2598));
        using var box = new Sandbox(raw);
        var save = box.Load();
        Assert.False(((SAV1)save.Sav).BoxesInitialized);
        Assert.Equal((3, 0, 0), box.Db.Deposit(save, save.ReadAll()));
        Assert.Empty(box.Load().ReadAll());

        static byte SumComplement(ReadOnlySpan<byte> data) { byte sum = 0; foreach (byte b in data) sum += b; return (byte)~sum; }
    }

    [Fact]
    public void Links_and_permissions_of_the_save_are_respected()
    {
        if (OperatingSystem.IsWindows()) return; // links need special rights there
        using var box = new Sandbox(Emerald());
        string link = Path.Combine(box.Dir, "link.sav");
        string middle = Path.Combine(box.Dir, "middle.sav");
        File.CreateSymbolicLink(middle, box.SavePath);
        File.CreateSymbolicLink(link, middle);
        File.SetUnixFileMode(box.SavePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var save = SaveService.Load(link);
        Assert.Equal(box.SavePath, save.Path);
        box.Db.Deposit(save, save.ReadAll());
        Assert.Equal((middle, box.SavePath), (new FileInfo(link).LinkTarget, new FileInfo(middle).LinkTarget));
        Assert.Empty(box.Load().ReadAll());
        Assert.All((string[])[box.SavePath, .. box.Backups()], f => Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(f)));
    }

    // ---------- Withdraw ----------

    private static (Sandbox Box, List<Mon> Mons) SunBox(int seed = 1, int count = 12)
    {
        var box = new Sandbox(SaveFactory.Filled(GameVersion.SN, seed, count));
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll());
        foreach (string bak in box.Backups()) File.Delete(bak);
        return (box, [.. box.Db.Page(0).OfType<Mon>()]);
    }

    [Fact]
    public void Withdraw_uses_free_slots_from_the_chosen_box()
    {
        var (box, mons) = SunBox();
        using var _ = box;
        Assert.Equal((2, 0), box.Db.Withdraw(box.Load(), mons[..2], 4));
        Assert.Equal([(4, 0, mons[0].Species), (4, 1, mons[1].Species)], box.Load().ReadAll().Select(m => (m.Box, m.Slot, m.Species)));
        Assert.Equal((1, 0), box.Db.Withdraw(box.Load(), mons[2..3], 4));
        Assert.Equal((4, 2), box.Load().ReadBox(4)[2] is { } m ? (m.Box, m.Slot) : default);
        Assert.Equal((1, 0), box.Db.Withdraw(box.Load(), mons[3..4], -1)); // the party is on screen
        Assert.NotNull(box.Load().ReadBox(0)[0]);
        Assert.Equal(mons.Count - 4, box.Db.Count());
    }

    [Fact]
    public void Withdraw_stops_when_the_save_is_full()
    {
        var (box, mons) = SunBox();
        using var _ = box;
        var sav = box.Load().Sav;
        var filler = SaveFactory.Pokemon(sav, new Random(5));
        for (int i = 0; i < sav.SlotCount - 2; i++) sav.SetBoxSlotAtIndex(filler, i, EntityImportSettings.None);
        File.WriteAllBytes(box.SavePath, sav.Write().ToArray());
        Assert.Equal((2, 3), box.Db.Withdraw(box.Load(), mons[..5], 0));
        Assert.Equal((0, 1), box.Db.Withdraw(box.Load(), mons[2..3], 0));
        Assert.Equal(mons.Count - 2, box.Db.Count());
    }

    [Fact]
    public void Withdraw_leaves_behind_what_the_game_cannot_hold()
    {
        var (box, mons) = SunBox();
        using var _ = box;
        Mon With(Action<PK7> change)
        {
            var pk = new PK7 { Species = 25, CurrentLevel = 5, Move1 = 84, OriginalTrainerName = "A", Nickname = "A" };
            change(pk);
            return SaveService.Describe(pk, 0, 0, false) with { Id = mons[0].Id };
        }
        var save = box.Load();
        void Rejected(Mon m) => Assert.Equal((0, 1), box.Db.Withdraw(save, [m], 0));
        Rejected(With(p => p.Species = (ushort)Species.Poipole)); // Ultra Sun and Ultra Moon only
        foreach (var set in (Action<PK7, ushort>[])[(p, v) => p.Move1 = v, (p, v) => p.Move2 = v, (p, v) => p.Move3 = v, (p, v) => p.Move4 = v]) Rejected(With(p => set(p, (ushort)(save.Sav.MaxMoveID + 1))));
        Rejected(With(p => p.HeldItem = save.Sav.MaxItemID + 1));
        Rejected(With(_ => { }) with { Locked = true });
        Rejected(SaveService.Damaged(0, 0));
        var broken = With(_ => { });
        broken.Data[6] ^= 1; // checksum
        Rejected(broken);
        Rejected(SaveService.Describe(SaveFactory.Pokemon(SaveFactory.Parse(Emerald()), new Random(1)), 0, 0, false)); // pk3
        Assert.Equal(mons.Count, box.Db.Count());
        Assert.Empty(box.Backups());
        Assert.Equal((1, 0), box.Db.Withdraw(save, [With(p => (p.Move1, p.HeldItem) = (save.Sav.MaxMoveID, save.Sav.MaxItemID))], 0)); // the limits themselves are fine
    }

    [Fact]
    public void Withdrawing_something_no_longer_in_the_Box_changes_nothing()
    {
        var (box, mons) = SunBox();
        using var _ = box;
        box.Db.Release([mons[0].Id]);
        Assert.Contains("ya no está en el Box", Refused<InvalidOperationException>(box, () => box.Db.Withdraw(box.Load(), mons[..2], 0)).Message);
    }

    // ---------- Database ----------

    [Fact]
    public void Foreign_triggers_and_views_never_run()
    {
        using var box = new Sandbox(Emerald());
        Sql(box, "CREATE TRIGGER evil AFTER INSERT ON pokemon BEGIN DELETE FROM pokemon; END");
        var save = box.Load();
        int count = save.ReadAll().Count;
        box.Db.Deposit(save, save.ReadAll());
        Assert.Equal(count, box.Db.Count());
        Sql(box, "ALTER TABLE settings RENAME TO hidden; CREATE VIEW settings AS SELECT 'language' AS key, 'xx' AS value");
        Assert.Throws<SqliteException>(() => box.Db.Setting("language", "es"));
    }

    [Fact]
    public void Damaged_database_is_refused_and_left_alone()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll());
        SqliteConnection.ClearAllPools();
        var bytes = File.ReadAllBytes(box.Db.Path);
        bytes.AsSpan(4096 * 2, 4096 * 3).Fill(0xEE);
        File.WriteAllBytes(box.Db.Path, bytes);
        Assert.Contains("está dañado", Assert.Throws<InvalidDataException>(box.Db.Init).Message);
        SqliteConnection.ClearAllPools();
        Assert.Equal(bytes, File.ReadAllBytes(box.Db.Path));
    }

    [Fact]
    public void Index_that_contradicts_its_table_is_rebuilt()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        int count = save.ReadAll().Count;
        box.Db.Deposit(save, save.ReadAll());
        SqliteConnection.ClearAllPools();
        // Hide the index, move a Pokémon behind its back and bring it back out of date.
        long root = (long)Sql(box, "SELECT rootpage FROM sqlite_schema WHERE name = 'ux_pokemon_box_pos'")!;
        Sql(box, "PRAGMA writable_schema = ON; DELETE FROM sqlite_schema WHERE name = 'ux_pokemon_box_pos'");
        Sql(box, "UPDATE pokemon SET box_pos = 70 WHERE id = 1");
        Sql(box, "PRAGMA writable_schema = ON; INSERT INTO sqlite_schema VALUES ('index', 'ux_pokemon_box_pos', 'pokemon', $r, 'CREATE UNIQUE INDEX ux_pokemon_box_pos ON pokemon(box_pos)')", ("$r", root));
        Assert.Equal("ok", Sql(box, "PRAGMA quick_check(1)"));
        Assert.NotEqual("ok", Sql(box, "PRAGMA integrity_check(1)"));
        box.Db.Init();
        Assert.Equal("ok", Sql(box, "PRAGMA integrity_check(1)"));
        Assert.Equal(1, box.Db.Box(1).Mons[10]?.Id);
        Assert.Equal(count - 1, box.Db.Box(0).Mons.Count(m => m is not null));
    }

    [Fact]
    public void Unreadable_rows_are_shown_as_damaged_without_hiding_the_rest()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        int count = save.ReadAll().Count;
        box.Db.Deposit(save, save.ReadAll());
        long id = box.Db.Page(0)[2]!.Id;
        Sql(box, "UPDATE pokemon SET data = x'00' WHERE id = $id", ("$id", id));
        var (_, mons) = box.Db.Box(0);
        Assert.Equal(count, mons.Count(m => m is not null));
        var damaged = mons[2]!;
        Assert.Equal((id, 2, 2, true, "Datos dañados", "b_unknown", ""), (damaged.Id, damaged.Pos, damaged.Slot, damaged.Locked, damaged.SpeciesName, damaged.Sprite, damaged.Hash));
        Assert.Equal((false, "Datos dañados", ""), (damaged.Legal, damaged.LegalityReport, damaged.Nickname));
        Assert.Empty(damaged.Data);
        box.Db.Relocalize(); // skips it
        Assert.Equal(count, box.Db.Count());
    }

    [Fact]
    public void Impossible_positions_are_repaired_at_the_end()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        int count = save.ReadAll().Count;
        box.Db.Deposit(save, save.ReadAll());
        Sql(box, "DROP INDEX ux_pokemon_box_pos; UPDATE pokemon SET box_pos = -5 WHERE id = 1; UPDATE pokemon SET box_pos = 10000001 WHERE id = 2; UPDATE pokemon SET box_pos = NULL WHERE id = 3; UPDATE pokemon SET box_pos = 'x' WHERE id = 4; UPDATE pokemon SET box_pos = 10000000 WHERE id = 5");
        SqliteConnection.ClearAllPools();
        box.Db.Init();
        Assert.Equal("10000001,10000002,10000003,10000004,10000000", Sql(box, "SELECT group_concat(box_pos) FROM (SELECT box_pos FROM pokemon WHERE id < 6 ORDER BY id)"));
        Assert.Equal(count, box.Db.Count());
        Assert.Throws<SqliteException>(() => Sql(box, "UPDATE pokemon SET box_pos = 7"));
    }

    [Fact]
    public void Reordering_keeps_a_copy_of_the_database()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll(), 30);
        var before = box.Db.Box(0).Mons.Select(m => m?.Id).ToList();
        box.Db.Reorder(5);
        Assert.Equal(0, box.Db.Box(0).Mons[0]!.Pos);
        var copy = new BoxDatabase(box.Db.Path + ".antes-de-ordenar.bak");
        Assert.Equal(before, copy.Box(0).Mons.Select(m => m?.Id));
        box.Db.Reorder(1); // replaces the previous copy
        Assert.Equal(["box.sqlite", "box.sqlite.antes-de-ordenar.bak"], Directory.GetFiles(box.Dir, "box.sqlite*").Select(Path.GetFileName).Where(f => !f!.EndsWith("-wal") && !f.EndsWith("-shm")).Order());
    }

    [Fact]
    public void Settings_names_and_statistics()
    {
        using var box = new Sandbox(Emerald());
        Assert.Equal(1, box.Db.BoxCount());
        Assert.Equal("none", box.Db.Setting("sound", "none"));
        box.Db.SetSetting("sound", "1");
        box.Db.SetSetting("sound", "0");
        Assert.Equal("0", box.Db.Setting("sound", "none"));

        var save = box.Load();
        var mons = save.ReadAll();
        box.Db.Deposit(save, mons);
        box.Db.SetMarks([(1, 3)]);
        var stats = box.Db.Stats().ToDictionary(g => g.Title, g => g.Rows);
        Assert.Equal(["Resumen", "Por partida", "Por generación de procedencia", "Por juego de origen", "Por tipo", "Por Poké Ball", "Especies más repetidas"], stats.Keys);
        var stored = box.Db.Page(0).OfType<Mon>().ToList();
        (string, int)[] summary =
        [
            ("Pokémon", mons.Count), ("Especies distintas", mons.Select(m => m.Species).Distinct().Count()), ("Variocolores", mons.Count(m => m.Shiny)), ("Huevos", 0),
            ("Legales según PKHeX", mons.Count(m => m.Legal)), ("Con marcas", stored.Count(m => m.Marks != 0)), ("Nivel 100", mons.Count(m => m.Level == 100)),
        ];
        Assert.Equal(summary, stats["Resumen"]);
        Assert.Equal([("Esmeralda · Ash", mons.Count)], stats["Por partida"]);
        Assert.Equal([("Gen 3", mons.Count)], stats["Por generación de procedencia"]);
        void Breakdown(string title, Func<Mon, string> key) =>
            Assert.Equal(stored.GroupBy(key).Select(g => (g.Key, g.Count())).Order(), stats[title].Order());
        Breakdown("Por juego de origen", m => m.OriginGame);
        Breakdown("Por Poké Ball", m => m.BallName);
        Assert.Equal(stored.GroupBy(m => m.Species).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(10).Select(g => (g.First().SpeciesName, g.Count())), stats["Especies más repetidas"]);
        Assert.Equal(stored.Sum(m => m.Type2Name.Length == 0 ? 1 : 2), stats["Por tipo"].Sum(r => r.Count));
    }

    [Fact]
    public void Changing_the_language_rewrites_names_but_not_what_the_player_wrote()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll());
        const string query = "SELECT species_name || '|' || nature_name || '|' || type1_name || '|' || original_met_location_name || '|' || legality_report FROM pokemon WHERE id = 1";
        const string own = "SELECT hash || nickname || ot_name || met_date || format || original_format || box_pos FROM pokemon WHERE id = 1";
        var (spanish, player) = (Sql(box, query), Sql(box, own));
        try
        {
            SaveService.Language = "en";
            box.Db.Relocalize();
            var original = SaveService.FromBlob((byte[])Sql(box, "SELECT original_data FROM pokemon WHERE id = 1")!, 3);
            Assert.Equal($"{original.SpeciesName}|{original.NatureName}|{original.Type1Name}|{original.MetLocationName}|{original.LegalityReport}", Sql(box, query));
            Assert.NotEqual(spanish, Sql(box, query));
            Assert.Equal(player, Sql(box, own));
        }
        finally { SaveService.Language = "es"; }
        box.Db.Relocalize();
        Assert.Equal(spanish, Sql(box, query));
    }

    [Fact]
    public void Columns_are_declared_with_the_type_of_their_values()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll());
        Assert.Equal("", Sql(box, "SELECT COALESCE(group_concat(name), '') FROM pragma_table_info('pokemon') WHERE type NOT IN ('INTEGER', 'TEXT', 'BLOB')"));
        foreach (string column in ((string)Sql(box, "SELECT group_concat(name) FROM pragma_table_info('pokemon')")!).Split(','))
            Assert.Equal(Sql(box, $"SELECT type FROM pragma_table_info('pokemon') WHERE name = '{column}'"), Sql(box, $"SELECT upper(typeof({column})) FROM pokemon"));
        Assert.Equal("hash,data", Sql(box, "SELECT group_concat(name) FROM pragma_table_info('pokemon') WHERE \"notnull\" AND name IN ('hash', 'data')"));
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d$", (string)Sql(box, "SELECT deposited_at FROM pokemon")!);
    }

    [Fact]
    public void Values_too_large_for_memory_are_refused()
    {
        using var box = new Sandbox();
        Assert.Throws<SqliteException>(() => box.Db.SetSetting("huge", new string('x', (16 << 20) + 1)));
        box.Db.SetSetting("large", new string('x', 1 << 20));
    }

    [Fact]
    public void Lists_accept_out_of_range_orders_and_anonymous_saves()
    {
        using var box = new Sandbox(SaveFactory.Filled(GameVersion.E, 1, 80));
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll());
        long[] Ids(int sort) => [.. box.Db.Page(0, new(Sort: sort)).OfType<Mon>().Select(m => m.Id)];
        Assert.Equal(60, Ids(0).Length);
        Assert.Equal(Ids(3), Ids(99));
        Assert.Equal(Ids(0), Ids(-1));
        Sql(box, "UPDATE saves SET ot_name = NULL");
        Assert.Equal("?", box.Db.Saves()[0].Label);
        Assert.Equal("?", box.Db.Stats()[1].Rows[0].Label);
    }

    // ---------- Databases from older versions ----------

    private static readonly string[] Since05 =
        ["stat_hp", "stat_atk", "stat_def", "stat_spa", "stat_spd", "stat_spe", "ball_name", "met_date", "egg_location", "egg_location_name", "egg_date", "hidden_power", "pokerus", "move1_pp", "move2_pp", "move3_pp", "move4_pp",
         "move1_pp_ups", "move2_pp_ups", "move3_pp_ups", "move4_pp_ups", "ribbons", "ribbon_count", "game_marks", "is_legal", "legality_report", "box_marks"];
    private static readonly string[] Since06 = ["box_pos", "original_format", "original_generation", "original_data", "original_met_location_name"];
    private static readonly string[] Since07 = ["type1", "type2", "type1_name", "type2_name"];

    /// <summary>Turns a current database into one from an older version: rows as they were deposited and without the newer columns.</summary>
    private static void Downgrade(Sandbox box, params string[] columns)
    {
        Sql(box, "DROP INDEX ux_pokemon_box_pos; UPDATE pokemon SET data = original_data, generation = original_generation, format = original_format; DELETE FROM settings;" + string.Concat(columns.Select(c => $"ALTER TABLE pokemon DROP COLUMN {c};")));
        SqliteConnection.ClearAllPools();
    }

    private static string Dump(Sandbox box)
    {
        using var con = new SqliteConnection($"Data Source={box.Db.Path};Pooling=False");
        con.Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT * FROM pokemon ORDER BY id";
        using var r = cmd.ExecuteReader();
        var rows = new List<string>();
        while (r.Read()) rows.Add(string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => (Name: r.GetName(i), Value: r[i] is byte[] b ? Hex(b) : r[i].ToString())).OrderBy(c => c.Name).Select(c => $"{c.Name}={c.Value}")));
        return string.Join("\n", rows);

        static string Hex(byte[] data)
        {
            if (data.Length == 232) data[6] = data[7] = data[0xA6] = 0; // the transfer to Gen 7 draws the "feeling" of a memory at random, and with it the checksum
            return Convert.ToHexString(data);
        }
    }

    [Theory, InlineData(4), InlineData(5), InlineData(6)]
    public void Older_databases_are_upgraded_to_the_same_content(int version)
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll());
        string expected = Dump(box);
        if (version == 6) { Sql(box, "DELETE FROM settings;" + string.Concat(Since07.Select(c => $"ALTER TABLE pokemon DROP COLUMN {c};"))); SqliteConnection.ClearAllPools(); }
        else Downgrade(box, version == 4 ? [.. Since05, .. Since06, .. Since07] : [.. Since06, .. Since07]);
        box.Db.Init();
        Assert.Equal(expected, Dump(box));
        Assert.Equal(version == 6 ? 0 : 1, Directory.GetFiles(box.Dir, "box.sqlite.*.bak").Length); // only the conversion needs a copy
        Assert.Equal(("60", "1"), (box.Db.Setting("box_size", ""), box.Db.Setting("eggs_restored", "")));
        box.Db.Init();
        Assert.Equal(expected, Dump(box));
    }

    [Fact]
    public void Upgrade_keeps_unreadable_rows()
    {
        using var box = new Sandbox(Emerald());
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll());
        int count = box.Db.Count();
        Downgrade(box, [.. Since06, .. Since07]);
        Sql(box, "UPDATE pokemon SET data = x'0102' WHERE id = 2");
        box.Db.Init();
        Assert.Equal(count, box.Db.Box(0).Mons.Count(m => m is not null));
        Assert.Equal("Datos dañados", box.Db.Box(0).Mons.OfType<Mon>().Single(m => m.Id == 2).SpeciesName);
    }

    [Fact]
    public void Eggs_hatched_by_version_0_6_are_restored_once()
    {
        var sav = SaveFactory.Parse(Emerald());
        var egg = (PK3)SaveFactory.Pokemon(sav, new Random(3), 25);
        egg.IsEgg = true;
        egg.RefreshChecksum();
        sav.SetBoxSlotAtIndex(egg, 3, 3, EntityImportSettings.None);
        using var box = new Sandbox(sav.Write().ToArray());
        var save = box.Load();
        box.Db.Deposit(save, save.ReadAll());
        string expected = Dump(box);
        long id = (long)Sql(box, "SELECT id FROM pokemon WHERE is_egg = 1")!;
        var hatched = SaveService.Describe(new PK7 { Species = 25 }, 0, 0, false);
        void Hatch() => Sql(box, "UPDATE pokemon SET data = $d, generation = 7, format = 'pk7', is_egg = 0, species_name = 'x' WHERE id = $id", ("$d", hatched.Data), ("$id", id));
        Hatch();
        Sql(box, "DELETE FROM settings WHERE key = 'eggs_restored'; UPDATE pokemon SET met_location_name = 'wrong label'"); // v0.6 stored some names wrongly too
        box.Db.Init();
        Assert.Equal(expected, Dump(box));
        Hatch();
        box.Db.Init();
        Assert.NotEqual(expected, Dump(box)); // the repair is marked as done
    }

    [Fact]
    public void Names_of_30_slot_boxes_are_merged_in_pairs_once()
    {
        using var box = new Sandbox();
        Sql(box, "DELETE FROM settings; INSERT INTO boxes VALUES (0,'A'),(1,'B'),(3,'D'),(4,'E')");
        box.Db.Init();
        box.Db.Init();
        Assert.Equal(["A", "D", "E", "Caja 4"], Enumerable.Range(0, 4).Select(b => box.Db.Box(b).Name));
    }
}
