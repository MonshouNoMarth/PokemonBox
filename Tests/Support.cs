using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using PKHeX.Core;

namespace PokemonBox.Tests;

/// <summary>Private folder with a save and a Box database, deleted at the end.</summary>
public sealed class Sandbox : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("PokemonBox-test-").FullName;
    public string SavePath => Path.Combine(Dir, "game.sav");
    public BoxDatabase Db { get; }

    public Sandbox(byte[]? save = null, bool init = true)
    {
        Db = new(Path.Combine(Dir, "box.sqlite"));
        if (save is not null) File.WriteAllBytes(SavePath, save);
        if (init) Db.Init();
    }

    public SaveService Load() => SaveService.Load(SavePath);
    public string[] Leftovers() => Directory.GetFiles(Dir, "*.tmp");
    public string[] Backups() => Directory.GetFiles(Dir, "*.bak");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(Dir, true);
    }
}

/// <summary>Builds real, re-readable save files for every supported game, filled with seeded Pokémon.</summary>
public static class SaveFactory
{
    public static readonly GameVersion[] Games =
        [GameVersion.RB, GameVersion.YW, GameVersion.GS, GameVersion.C, GameVersion.RS, GameVersion.E, GameVersion.FRLG, GameVersion.DP, GameVersion.Pt,
         GameVersion.HGSS, GameVersion.B, GameVersion.W2, GameVersion.X, GameVersion.OR, GameVersion.SN, GameVersion.US];

    /// <summary>An empty save that PKHeX recognises from its bytes alone, like a file coming from a console.</summary>
    public static byte[] Empty(GameVersion game)
    {
        switch (game)
        {
            case GameVersion.RB or GameVersion.YW:
            {
                var raw = new byte[0x8000];
                foreach (int list in (int[])[0x2F2C, 0x30C0]) raw[list + 1] = 0xFF; // party and current box: empty lists end in 0xFF
                for (int box = 0; box < 12; box++) raw[(box < 6 ? 0x4000 : 0x6000) + (box % 6 * 0x462) + 1] = 0xFF;
                if (game == GameVersion.YW) raw[0x271C] = 0x54; // Pikachu's friendship
                return raw;
            }
            case GameVersion.GS or GameVersion.C:
            {
                var raw = new byte[0x8000];
                foreach (int list in game == GameVersion.C ? (int[])[10341, 11536] : [10378, 11628]) raw[list + 1] = 0xFF;
                for (int box = 0; box < 14; box++) raw[(box < 7 ? 0x4000 : 0x6000) + (box % 7 * 0x450) + 1] = 0xFF;
                return raw;
            }
            case GameVersion.RS or GameVersion.E or GameVersion.FRLG:
            {
                var raw = new byte[0x20000];
                for (int i = 0; i < 28; i++)
                {
                    var sector = raw.AsSpan(i * 0x1000, 0x1000);
                    BinaryPrimitives.WriteInt16LittleEndian(sector[0xFF4..], (short)(i % 14));
                    BinaryPrimitives.WriteUInt32LittleEndian(sector[0xFF8..], 0x08012025);
                    BinaryPrimitives.WriteUInt32LittleEndian(sector[0xFFC..], (uint)(i / 14 + 1));
                    if (i % 14 != 0) continue;
                    sector[6] = 1; // international
                    BinaryPrimitives.WriteUInt32LittleEndian(sector[0xAC..], game switch { GameVersion.RS => 0u, GameVersion.FRLG => 1u, _ => 0x1234u });
                    if (game == GameVersion.E) sector[0x890] = 1;
                }
                return raw;
            }
            case GameVersion.DP or GameVersion.Pt or GameVersion.HGSS:
            {
                var raw = new byte[0x80000];
                int size = game switch { GameVersion.DP => 0xC100, GameVersion.Pt => 0xCF2C, _ => 0xF628 };
                foreach (int partition in (int[])[0, 0x40000])
                {
                    BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(partition + size - 12), size);
                    BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(partition + size - 8), SAV4.MAGIC_JAPAN_INTL);
                }
                return raw;
            }
            default:
            {
                var raw = BlankSaveFile.Get(game).Write().ToArray();
                if (raw.Length != 0x80000) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(raw.Length - 0x1F0), 0x42454546); // "BEEF"
                return raw;
            }
        }
    }

    public static SaveFile Parse(byte[] raw) => SaveUtil.TryGetSaveFile(raw.ToArray(), out var sav, "game.sav") ? sav : throw new InvalidDataException("Not a save");

    /// <summary>A save with a trainer, a party and Pokémon scattered over its boxes.</summary>
    public static byte[] Filled(GameVersion game, int seed, int count = 12, int party = 3)
    {
        var rnd = new Random(seed);
        var sav = Parse(Empty(game));
        if (sav is SAV1 gen1) gen1.BoxesInitialized = true;
        sav.OT = "Ash";
        sav.SetDisplayID((uint)rnd.Next(1, 60000), (uint)rnd.Next(1, 4000));
        for (int i = 0; i < party; i++) sav.SetPartySlotAtIndex(Pokemon(sav, rnd), i, EntityImportSettings.None);
        foreach (int slot in Enumerable.Range(0, sav.SlotCount).OrderBy(_ => rnd.Next()).Take(count - 4).Concat([0, 1, 2, sav.SlotCount - 1]).Distinct())
            sav.SetBoxSlotAtIndex(Pokemon(sav, rnd), slot, EntityImportSettings.None);
        return sav.Write().ToArray();
    }

    /// <summary>One Pokémon of the save's own format with every field drawn at random within the limits of the format.</summary>
    public static PKM Pokemon(SaveFile sav, Random rnd, ushort species = 0)
    {
        var pk = sav.BlankPKM;
        do pk.Species = species != 0 ? species : (ushort)rnd.Next(1, sav.MaxSpeciesID + 1);
        while (!sav.Personal.IsPresentInGame(pk.Species, 0));
        ushort Move() => (ushort)rnd.Next(1, sav.MaxMoveID + 1);
        pk.Language = (int)LanguageID.English;
        pk.Version = sav.Generation switch { 1 => GameVersion.RBY, 2 => GameVersion.GSC, 3 => GameVersion.E, 4 => GameVersion.D, 5 => GameVersion.B, 6 => GameVersion.X, _ => GameVersion.SN };
        pk.PID = (uint)rnd.NextInt64(1, uint.MaxValue);
        pk.EncryptionConstant = pk.Format < 6 ? pk.PID : (uint)rnd.NextInt64(1, uint.MaxValue);
        pk.TID16 = (ushort)rnd.Next(1, 65536);
        if (pk.Format > 2) pk.SID16 = (ushort)rnd.Next(65536);
        pk.OriginalTrainerName = "OT" + (char)('A' + rnd.Next(26));
        pk.OriginalTrainerGender = (byte)(pk.Format > 2 ? rnd.Next(2) : 0);
        pk.CurrentLevel = (byte)rnd.Next(2, 101);
        if (pk.Format > 3) pk.Nature = (Nature)rnd.Next(25);
        if (pk.Format > 2)
        {
            pk.Gender = pk.GetSaneGender();
            pk.RefreshAbility(0);
            pk.Ball = (byte)rnd.Next(1, 13);
            pk.MetLocation = (ushort)rnd.Next(1, 60);
            pk.MetLevel = (byte)rnd.Next(1, pk.CurrentLevel + 1);
            pk.IsNicknamed = false;
        }
        if (pk.Format > 3) pk.MetDate = new DateOnly(2000 + rnd.Next(1, 20), rnd.Next(1, 13), rnd.Next(1, 28));
        (pk.Move1, pk.Move2) = (Move(), Move());
        if (rnd.Next(2) == 0) (pk.Move3, pk.Move4) = (Move(), Move());
        (pk.Move1_PP, pk.Move2_PP, pk.Move1_PPUps) = (rnd.Next(1, 30), rnd.Next(1, 30), rnd.Next(4));
        int iv = pk.Format < 3 ? 16 : 32, ev = pk.Format < 3 ? 65536 : 86;
        (pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA) = (rnd.Next(iv), rnd.Next(iv), rnd.Next(iv), rnd.Next(iv));
        if (pk.Format > 2) (pk.IV_HP, pk.IV_SPD) = (rnd.Next(iv), rnd.Next(iv));
        (pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPE, pk.EV_SPA) = (rnd.Next(ev), rnd.Next(ev), rnd.Next(ev), rnd.Next(ev), rnd.Next(ev));
        if (pk.Format > 2) pk.EV_SPD = rnd.Next(ev);
        if (pk.Format > 1 && rnd.Next(3) == 0) pk.HeldItem = sav.HeldItems[rnd.Next(sav.HeldItems.Length)];
        if (pk.Format > 1) pk.CurrentFriendship = (byte)rnd.Next(256);
        pk.Nickname = rnd.Next(2) == 0 ? "NICK" + (char)('A' + rnd.Next(26)) : SpeciesName.GetSpeciesNameGeneration(pk.Species, 2, pk.Format);
        if (pk.Format > 2) pk.IsNicknamed = pk.Nickname.StartsWith("NICK");
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        return pk;
    }

    /// <summary>A genuine encounter of the game, legal according to PKHeX, or null when that species has none.</summary>
    public static PKM? Legal(SaveFile sav, ushort species)
    {
        var template = sav.BlankPKM;
        template.Species = species;
        var game = sav switch { SAV3RS => GameVersion.R, SAV3FRLG => GameVersion.FR, SAV4DP => GameVersion.D, SAV4HGSS => GameVersion.HG, _ => sav.Version };
        var trainer = new SimpleTrainerInfo(game) { OT = "Ash", TID16 = 12345, SID16 = 543, Language = (int)LanguageID.English };
        foreach (var enc in EncounterMovesetGenerator.GenerateEncounters(template, trainer, ReadOnlyMemory<ushort>.Empty, game))
            if (enc.ConvertToPKM(trainer) is { } pk && pk.GetType() == template.GetType() && new LegalityAnalysis(pk).Valid)
                return pk;
        return null;
    }
}

/// <summary>What must hold for any input, however damaged. Shared by the tests and by the coverage-guided fuzzer.</summary>
public static class Invariants
{
    public static void Check(bool condition, string message)
    {
        if (!condition) throw new InvariantException(message);
    }

    public static string Json(Mon? m) => JsonSerializer.Serialize(m);
    public static string Sha(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));

    public static List<Mon> All(SaveService s) => [.. s.ReadBox(SaveService.PartyBox).OfType<Mon>(), .. s.ReadAll()];

    /// <summary>
    /// Loads the file, reads all of it, deposits a random selection and withdraws it again.
    /// A refusal is fine as long as it changes nothing; an accepted operation must neither lose nor duplicate a Pokémon.
    /// Returns what happened, so callers can tell whether the interesting paths were reached.
    /// </summary>
    public static string SaveRoundTrip(Sandbox box, int seed)
    {
        var raw = File.ReadAllBytes(box.SavePath);
        SaveService save;
        try { save = box.Load(); }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException) { return "rejected"; }
        for (int b = -1; b < save.BoxCount; b++) _ = save.BoxName(b);

        var rnd = new Random(seed);
        var before = All(save);
        var chosen = save.Depositable(before.Where(m => seed == 0 || rnd.Next(2) == 0));
        Check(chosen.TrueForAll(m => !m.Locked), "a locked Pokémon was offered for deposit");
        if (chosen.Count == 0) return "nothing to deposit";
        (int Added, int Clones, int FirstPos) result;
        try { result = box.Db.Deposit(save, chosen); }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException and not ObjectDisposedException)
        {
            Check(File.ReadAllBytes(box.SavePath).AsSpan().SequenceEqual(raw), "a refused deposit changed the save");
            Check(box.Db.Count() == 0, "a refused deposit left Pokémon in the Box");
            Check(box.Leftovers().Length + box.Backups().Length == 0, "a refused deposit left files behind");
            return "refused: " + e.Message;
        }
        Check(box.Leftovers().Length == 0, "temporary file left behind");
        Check(box.Backups() is [var bak] && File.ReadAllBytes(bak).AsSpan().SequenceEqual(raw), "the .bak is not the original save");
        Check(result.Added + result.Clones == chosen.Count, "deposit count does not add up");

        var after = All(box.Load());
        var stored = Enumerable.Range(0, box.Db.BoxCount()).SelectMany(n => box.Db.Box(n).Mons).OfType<Mon>().ToList();
        Check(stored.Count == result.Added, "the Box does not hold what was deposited");
        Check(stored.Select(m => m.Hash).ToHashSet().SetEquals(chosen.Select(m => m.Hash)), "a deposited Pokémon is not in the Box");
        Check(before.Select(m => m.Hash).Order().SequenceEqual(after.Concat(chosen).Select(m => m.Hash).Order()), "the save lost or kept the wrong Pokémon");
        var moved = chosen.Select(m => (m.Box, m.Slot)).ToHashSet();
        // Gen 1-2 boxes are lists without gaps: what stays moves up, but keeps its box and its order.
        int Slot(Mon m) => save.Sav.Generation < 3 ? 0 : m.Slot;
        var untouched = before.Where(m => m.Box >= 0 && !moved.Contains((m.Box, m.Slot))).Select(m => (m.Box, Slot(m), m.Hash));
        Check(untouched.SequenceEqual(after.Where(m => m.Box >= 0).Select(m => (m.Box, Slot(m), m.Hash))), "a Pokémon that was not deposited moved");

        var reloaded = box.Load();
        if (!reloaded.CanReceive) return "deposited";
        var (back, rejected) = box.Db.Withdraw(reloaded, stored, 0);
        Check(back + rejected == stored.Count && box.Db.Count() == rejected, "withdraw count does not add up");
        Check(All(box.Load()).Count == after.Count + back, "the save did not receive what left the Box");
        return "deposited and withdrawn";
    }

    /// <summary>Opens a Box database that may be damaged and reads every view of it. Refusing it is fine; crashing or hiding rows is not.</summary>
    public static string DatabaseIsReadable(BoxDatabase db)
    {
        try { db.Init(); }
        catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException) { return "rejected"; }
        try
        {
            int total = db.Count(), shown = 0, listed = 0;
            foreach (int box in Enumerable.Range(0, Math.Min(db.BoxCount(), 400))) shown += db.Box(box).Mons.Count(m => m is not null);
            for (int page = 0; page * BoxDatabase.PageSize < total && page < 400; page++) listed += db.Page(page).Count(m => m is not null);
            if (db.BoxCount() <= 400 && total < 400 * BoxDatabase.PageSize) Check(shown == total && listed == total, $"{total} rows, {shown} in boxes, {listed} listed");
            db.Stats();
            db.Saves();
            db.Reorder(0);
            Check(db.Count() == total, "reordering changed the number of Pokémon");
            db.Relocalize();
            return "read";
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { return "sqlite error"; }
    }
}

public sealed class InvariantException(string message) : Exception(message);
