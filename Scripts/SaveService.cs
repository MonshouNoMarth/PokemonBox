using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PKHeX.Core;

namespace PokemonBox;

/// <summary>Flat, UI/DB-friendly snapshot of one Pokémon. <see cref="Data"/> is the full decrypted binary.</summary>
public sealed record Mon(
    string Hash, int Generation, string Format, byte[] Data, int Box, int Slot, bool Locked,
    int Species, int Form, string SpeciesName, string Nickname, bool IsNicknamed, int Level, long Exp,
    int Nature, string NatureName, int Ability, string AbilityName, int Item, string ItemName,
    int Gender, bool Shiny, bool Egg, int Ball, string OtName, int Tid, int Sid, int OtGender, int Language,
    int[] IVs, int[] EVs, int[] Moves, string[] MoveNames,
    int OriginVersion, string OriginGame, int MetLocation, string MetLocationName, int MetLevel,
    int Friendship, long Pid, long EncryptionConstant, string Sprite,
    int[] Stats, string BallName, string MetDate, int EggLocation, string EggLocationName, string EggDate,
    string HiddenPower, int Pokerus, int[] PP, int[] PPUps, string Ribbons, int RibbonCount, int GameMarks,
    bool Legal, string LegalityReport)
{
    /// <summary>Row id in the Box database (0 while the Pokémon is still in a save).</summary>
    public long Id { get; init; }
    /// <summary>Box markings bitmask (● ▲ ■ ♥ ★ ◆ = bits 0-5); starts as the in-game markings and is edited in the Box.</summary>
    public int Marks { get; init; } = GameMarks;
    /// <summary>Fixed position in the Box: box number * BoxDatabase.PageSize + slot.</summary>
    public int Pos { get; init; }
    /// <summary>What the Pokémon was before the Box converted it to Gen 7 (empty while it is still in a save).</summary>
    public string OriginalFormat { get; init; } = "";
    public int OriginalGeneration { get; init; }
    public byte[] OriginalData { get; init; } = [];
    /// <summary>Met location before conversion; transfers from Gen 1-4 overwrite it with the transfer location.</summary>
    public string OriginalMet { get; init; } = "";
    public int Type1 { get; init; }
    public int Type2 { get; init; }
    public string Type1Name { get; init; } = "";
    public string Type2Name { get; init; } = ""; // empty for single-type Pokémon
}

/// <summary>
/// A new version of a save, already written and verified next to the original together with its .bak, waiting to replace it.
/// Disposing it without calling <see cref="Commit"/> leaves the folder exactly as it was.
/// </summary>
public sealed class PendingSave(string path, string temp, string backup, byte[] originalHash) : IDisposable
{
    private bool _attempted;

    /// <summary>Atomically swaps the new file in, unless another program has written to the save since it was read.</summary>
    public void Commit()
    {
        _attempted = true; // from here on the .bak is worth keeping, whatever happens
        SaveService.EnsureUnchanged(File.ReadAllBytes(path), originalHash);
        File.Move(temp, path, true);
    }

    public void Dispose()
    {
        File.Delete(temp); // no-op once it has been moved
        if (!_attempted) File.Delete(backup);
    }
}

/// <summary>Everything that touches PKHeX.Core: loading a save, reading boxes and removing deposited Pokémon.</summary>
public sealed class SaveService
{
    public const int PartyBox = -1; // the party is shown as an extra "box" before box 0
    public static readonly string[] Languages = ["es", "en", "fr", "it", "de", "ja", "ko", "zh-Hans"];
    private const int MaxFileSize = 16 << 20; // the largest supported save is under 1 MB; same ceiling as PKHeX
    private const string DamagedName = "Datos dañados";
    private static GameStrings Str = GameInfo.GetStrings("es");

    /// <summary>Language of every game name (species, moves, items, locations, legality reports...). Unknown codes fall back to Spanish.</summary>
    public static string Language
    {
        get;
        set => (field, Str) = Languages.Contains(value) ? (value, GameInfo.GetStrings(value)) : ("es", GameInfo.GetStrings("es"));
    } = "es";

    public SaveFile Sav { get; }
    public string Path { get; }
    public string Game => GameName(Sav.Version);
    public int BoxCount => Sav.BoxCount;
    public int SlotCount => Sav.BoxSlotCount;

    private readonly byte[] _hash; // SHA-256 of the file as it was read, to detect changes made by an emulator or another program

    private SaveService(SaveFile sav, string path, byte[] hash) => (Sav, Path, _hash) = (sav, path, hash);

    /// <summary>Loads a main-series Gen 1-7 save. Throws with a user-facing (Spanish) message otherwise.</summary>
    public static SaveService Load(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("El archivo no existe.");
        path = File.ResolveLinkTarget(path, true)?.FullName ?? path; // replacing a link would leave the real save untouched
        var raw = ReadFile(path);
        var sav = Parse(raw, path) ?? throw new InvalidDataException("El archivo no es una partida de Pokémon reconocible.");
        if (sav is not (SAV1 or SAV2 or SAV3 or SAV4 or SAV5 or SAV6XY or SAV6AO or SAV7SM or SAV7USUM))
            throw new NotSupportedException($"Partida no admitida ({sav.GetType().Name}): solo juegos principales de Gen 1 a Gen 7.");
        return new SaveService(sav, path, SHA256.HashData(raw));
    }

    private static byte[] ReadFile(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is 0 or > MaxFileSize) throw new InvalidDataException("El archivo no es una partida de Pokémon reconocible (tamaño no válido).");
        var raw = new byte[file.Length];
        file.ReadExactly(raw);
        return raw;
    }

    /// <summary>Parses a copy of the bytes, so the caller keeps them pristine. Returns null when PKHeX does not recognise them or chokes on them.</summary>
    private static SaveFile? Parse(ReadOnlySpan<byte> raw, string path)
    {
        try
        {
            if (!SaveUtil.TryGetSaveFile(raw.ToArray(), out var sav, path)) return null;
            sav.Metadata.SetExtraInfo(path);
            if (sav.Generation <= 3) SaveLanguage.TryRevise(sav);
            return sav;
        }
        catch (Exception) { return null; }
    }

    internal static void EnsureUnchanged(byte[] current, byte[] expectedHash)
    {
        if (!SHA256.HashData(current).AsSpan().SequenceEqual(expectedHash))
            throw new IOException("Otro programa ha modificado la partida desde que se abrió. Vuelve a abrirla e inténtalo de nuevo.");
    }

    public bool CanReceive => Sav is SAV7; // the Box stores pk7, so only Gen 7 saves can take Pokémon back

    public string BoxName(int box) => box == PartyBox ? "Equipo" : Sav is IBoxDetailNameRead n && Clean(n.GetBoxName(box)) is { Length: > 0 } name ? name : $"Caja {box + 1}";

    public Mon?[] ReadBox(int box)
    {
        if (box == PartyBox)
        {
            var party = new Mon?[6];
            int count = Sav.PartyCount; // read straight from the file: a damaged save can claim more than six
            for (int i = 0; i < Math.Clamp(count, 0, party.Length); i++)
            {
                var pk = Sav.GetPartySlotAtIndex(i);
                party[i] = TryDescribe(pk, PartyBox, i, count is <= 1 or > 6 || pk.Species == 0 || !Exists(pk) || !pk.Valid); // the last one can never leave
            }
            return party;
        }
        var result = new Mon?[SlotCount];
        for (int i = 0; i < result.Length; i++)
        {
            var pk = Sav.GetBoxSlotAtIndex(box, i);
            if (pk.Species != 0) // bad checksums and battle-team slots are shown but never deposited
                result[i] = TryDescribe(pk, box, i, !pk.Valid || !Exists(pk) || Sav.IsBoxSlotOverwriteProtected(box, i));
            else if (pk is PK3 { ChecksumValid: false }) result[i] = Damaged(box, i); // PKHeX reports a Gen 3 bad egg as species 0, like an empty slot
        }
        return result;
    }

    /// <summary>Filters a selection down to what may leave the save: no locked slots, and the party keeps its first member.</summary>
    public List<Mon> Depositable(IEnumerable<Mon> mons)
    {
        var list = mons.Where(m => !m.Locked).ToList();
        if (list.Count(m => m.Box == PartyBox) >= Sav.PartyCount) list.RemoveAll(m => m.Box == PartyBox && m.Slot == 0);
        return list;
    }

    public List<Mon> ReadAll()
    {
        var all = new List<Mon>(Sav.SlotCount);
        for (int b = 0; b < BoxCount; b++)
            foreach (var m in ReadBox(b))
                if (m is not null) all.Add(m);
        return all;
    }

    /// <summary>
    /// Clears the given slots (box or party) and leaves the updated save and its .bak ready next to the original.
    /// Call <see cref="PendingSave.Commit"/> only once the DB commit succeeded. The save in memory is never touched.
    /// </summary>
    public PendingSave PrepareRemoval(IReadOnlyCollection<Mon> mons)
    {
        var (sav, raw) = Reopen();
        int before = Occupied(sav);
        foreach (var m in mons) // a slot is only cleared if it still holds exactly what went into the Box
            if (HashOf(m.Box == PartyBox ? sav.GetPartySlotAtIndex(m.Slot) : sav.GetBoxSlotAtIndex(m.Box, m.Slot)) != m.Hash)
                throw new InvalidOperationException("Los Pokémon elegidos no coinciden con los de la partida. Vuelve a abrirla.");
        if (mons.Count(m => m.Box == PartyBox) is > 0 and var leaving && leaving >= sav.PartyCount)
            throw new InvalidOperationException("La partida no puede quedarse sin equipo.");

        // Red/Blue/Yellow: while the player has never switched boxes PKHeX does not write emptied boxes back, so the Pokémon would stay.
        if (sav is SAV1 gen1) gen1.BoxesInitialized = true;
        var blank = sav.BlankPKM;
        foreach (var m in mons.Where(m => m.Box != PartyBox))
            sav.SetBoxSlotAtIndex(blank, m.Box, m.Slot, EntityImportSettings.None);
        foreach (var m in mons.Where(m => m.Box == PartyBox).OrderByDescending(m => m.Slot)) // deleting shifts the party up
            sav.DeletePartySlot(m.Slot);
        return Stage(sav, raw, before - mons.Count);
    }

    /// <summary>
    /// Puts Box Pokémon (pk7) into free slots of this Gen 7 save, from the given box onwards, and writes the save next to the original.
    /// Returns the Pokémon that fit and exist in this game, plus the pending save to commit (null when nothing fits).
    /// </summary>
    public (List<Mon> Placed, PendingSave? Pending) PrepareWithdraw(IReadOnlyList<Mon> mons, int startBox)
    {
        var (sav, raw) = Reopen();
        int before = Occupied(sav);
        var placed = new List<Mon>(mons.Count);
        int index = Math.Max(0, startBox) * SlotCount, total = sav.SlotCount;
        foreach (var m in mons)
        {
            var pk = FromBytes(m.Data, m.Generation) as PK7;
            if (m.Locked || pk is null || !pk.Valid || !sav.Personal.IsPresentInGame(pk.Species, pk.Form)
                || Math.Max(Math.Max(pk.Move1, pk.Move2), Math.Max(pk.Move3, pk.Move4)) > sav.MaxMoveID || pk.HeldItem > sav.MaxItemID)
                continue; // damaged, or e.g. an Ultra Sun/Moon-only species, form, move or item going into Sun/Moon
            while (index < total && (sav.GetBoxSlotAtIndex(index).Species != 0 || sav.IsBoxSlotOverwriteProtected(index))) index++;
            if (index >= total) break; // save is full
            sav.SetBoxSlotAtIndex(pk, index++); // default import: registers the Pokédex and sets the handling trainer, like a trade
            placed.Add(m);
        }
        return (placed, placed.Count == 0 ? null : Stage(sav, raw, before + placed.Count));
    }

    /// <summary>A private copy to edit, read again from disk; refuses if the file is no longer the one that was opened.</summary>
    private (SaveFile Sav, byte[] Raw) Reopen()
    {
        if (new FileInfo(Path).IsReadOnly) throw new UnauthorizedAccessException("La partida es de solo lectura.");
        var raw = ReadFile(Path);
        EnsureUnchanged(raw, _hash);
        return (Parse(raw, Path) ?? throw new InvalidDataException("No se pudo releer la partida."), raw);
    }

    private static int Occupied(SaveFile sav)
    {
        int count = sav.PartyCount;
        for (int i = 0; i < sav.SlotCount; i++)
            if (sav.GetBoxSlotAtIndex(i).Species != 0) count++;
        return count;
    }

    /// <summary>Serializes the save, checks that it reads back with the expected number of Pokémon, and writes it and the .bak to disk.</summary>
    private PendingSave Stage(SaveFile sav, byte[] raw, int expected)
    {
        var output = sav.Write();
        if (Parse(output.Span, Path) is not { ChecksumsValid: true } check || check.GetType() != sav.GetType() || Occupied(check) != expected)
            throw new InvalidDataException("La partida resultante no supera la verificación; no se ha cambiado nada.");
        string backup = $"{Path}.{DateTime.Now:yyyyMMdd-HHmmss-fff}.bak", temp = $"{Path}.{System.IO.Path.GetRandomFileName()}.tmp";
        var pending = new PendingSave(Path, temp, backup, _hash);
        try
        {
            WriteNew(backup, raw);
            WriteNew(temp, output.Span);
            return pending;
        }
        catch { pending.Dispose(); throw; }
    }

    /// <summary>Writes a file that must not exist yet (so a planted link is never followed), with the permissions of the save, flushed to disk.</summary>
    private void WriteNew(string path, ReadOnlySpan<byte> data)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file.SafeFileHandle, File.GetUnixFileMode(Path));
        file.Write(data);
        file.Flush(true);
    }

    /// <summary>Whether the species exists in its generation. Numbers beyond the last one have other meanings: in a Gen 2 list, 253 marks an egg.</summary>
    private static bool Exists(PKM pk) => pk.Species <= pk.MaxSpeciesID;

    /// <summary>
    /// Reads a copy of a stored binary exactly as it was saved. PKHeX's own readers guess: EntityFormat deduces the format from the contents,
    /// and the PK3-PK7 constructors decrypt whatever looks encrypted. An unusual Pokémon would come back as another one, so its bytes are copied in.
    /// </summary>
    private static PKM? FromBytes(ReadOnlySpan<byte> data, int generation)
    {
        PKM? pk = (generation, data.Length) switch
        {
            (1 or 2, _) => EntityFormat.GetFromBytes(data.ToArray(), (EntityContext)generation), // never encrypted, and told apart by size alone
            (3, 80) => new PK3(), (4, 136) => new PK4(), (5, 136) => new PK5(), (6, 232) => new PK6(), (7, 232) => new PK7(),
            _ => null,
        };
        if (generation > 2 && pk is not null) data.CopyTo(pk.Data);
        return pk?.Format == generation && Exists(pk) ? pk : null;
    }

    /// <summary>Rebuilds a Pokémon from the blob stored in the database.</summary>
    public static Mon FromBlob(byte[] data, int generation, int box = 0, int slot = 0)
    {
        if (FromBytes(data, generation) is not { Species: not 0 } pk)
            throw new InvalidDataException("Datos de Pokémon ilegibles.");
        return Describe(pk, box, slot, false);
    }

    /// <summary>Stand-in for a Pokémon whose data cannot be read, so one bad slot never hides the rest of its box. Always locked.</summary>
    public static Mon Damaged(int box, int slot) =>
        Describe(new PK7(), box, slot, true) with { Hash = "", Data = [], SpeciesName = DamagedName, Nickname = "", Sprite = "b_unknown", Legal = false, LegalityReport = DamagedName };

    private static Mon TryDescribe(PKM pk, int box, int slot, bool locked)
    {
        try { return Describe(pk, box, slot, locked); }
        catch (Exception) { return Damaged(box, slot); }
    }

    /// <summary>Identity of a Pokémon: SHA-256 of its decrypted stored binary.</summary>
    private static string HashOf(PKM pk)
    {
        Span<byte> buffer = stackalloc byte[512];
        return Convert.ToHexString(SHA256.HashData(buffer[..pk.WriteDecryptedDataStored(buffer)]));
    }

    /// <summary>Removes control, bidirectional and invisible characters: names come from untrusted files and end up in dialogs and SQL clients.</summary>
    public static string Clean(string text) => text.AsSpan().ContainsAnyExceptInRange(' ', '~') ? string.Concat(text.EnumerateRunes().Where(r =>
        Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))) : text;

    /// <summary>
    /// Converts a Pokémon to the Gen 7 format (PK7) through PKHeX's transfer chain, so the whole Box shares one system.
    /// Identity (hash), legality verdict and markings stay those of the original, which is kept untouched alongside.
    /// </summary>
    public static Mon ToLatest(Mon m)
    {
        var source = FromBytes(m.Data, m.Generation);
        // Eggs stay in their own format: no game can transfer them, and the converter would hatch them.
        var pk7 = source is null or PK7 || source.IsEgg ? null : Transfer(source);
        if (pk7 is not null && pk7.HeldItem == 0) // the official Gen 4 -> 5 transfer strips held items; keep them when Gen 7 has the item
        {
            int item = source switch { PK2 p => ItemConverter.GetItemFuture2((byte)p.HeldItem), PK3 p => ItemConverter.GetItemFuture3((ushort)p.HeldItem), PK4 p => p.HeldItem, _ => 0 };
            if (item != 0 && ItemRestrictions.IsHeldItemAllowed(item, EntityContext.Gen7))
            {
                pk7.HeldItem = item;
                pk7.RefreshChecksum();
            }
        }
        var converted = pk7 is null ? m : Describe(pk7, m.Box, m.Slot, m.Locked); // already pk7, egg or no transfer route: stored as it is
        return converted with
        {
            Hash = m.Hash, Legal = m.Legal, LegalityReport = m.LegalityReport, Id = m.Id, Pos = m.Pos, Marks = m.Marks,
            OriginalFormat = m.Format, OriginalGeneration = m.Generation, OriginalData = m.Data, OriginalMet = m.MetLocationName,
        };
    }

    /// <summary>PKHeX's transfer, or null when there is no route or the binary is so unusual that it chokes on it or turns it into something else.</summary>
    private static PKM? Transfer(PKM source)
    {
        try { return EntityConverter.ConvertToType(source, typeof(PK7), out _) is { } pk && pk.Species == source.Species ? pk : null; }
        catch (Exception) { return null; }
    }

    public static Mon Describe(PKM pk, int box, int slot, bool locked)
    {
        Span<byte> buffer = stackalloc byte[512]; // largest stored format (PK6/PK7) is 232 bytes
        var data = buffer[..pk.WriteDecryptedDataStored(buffer)].ToArray();
        ReadOnlySpan<ushort> moves = [pk.Move1, pk.Move2, pk.Move3, pk.Move4];
        var moveIds = new int[4];
        var moveNames = new string[4];
        for (int i = 0; i < 4; i++)
            (moveIds[i], moveNames[i]) = (moves[i], moves[i] == 0 ? "" : Name(Str.movelist, moves[i]));

        var pi = pk.PersonalInfo;
        var (type1, type2) = ((int)((MoveType)pi.Type1).GetMoveTypeGeneration(pk.Format), (int)((MoveType)pi.Type2).GetMoveTypeGeneration(pk.Format)); // Gen 1-2 number the types differently
        var st = pk.GetStats(pi); // PKHeX order: HP/Atk/Def/Spe/SpA/SpD
        var la = new LegalityAnalysis(pk);
        var ribbons = new List<string>();
        foreach (var r in RibbonInfo.GetRibbonInfo(pk))
            if (r.HasRibbon || r.RibbonCount > 0)
                ribbons.Add(Str.Ribbons.GetNameSafe(r.Name, out var n) ? n : r.Name);

        return new Mon(
            Convert.ToHexString(SHA256.HashData(data)), pk.Format, pk.Extension, data, box, slot, locked,
            pk.Species, pk.Form, Name(Str.specieslist, pk.Species), Clean(pk.Nickname), pk.IsNicknamed, pk.CurrentLevel, pk.EXP,
            (int)pk.Nature, pk.Format < 3 ? "" : Name(Str.natures, (int)pk.Nature), pk.Ability, pk.Format < 3 ? "" : Name(Str.abilitylist, pk.Ability),
            pk.HeldItem, pk.HeldItem == 0 ? "" : Name(Str.GetItemStrings(pk.Context, pk.Version), pk.HeldItem),
            pk.Gender, pk.IsShiny, pk.IsEgg, pk.Ball, Clean(pk.OriginalTrainerName), pk.TID16, pk.SID16, pk.OriginalTrainerGender, pk.Language,
            [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE],
            [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE],
            moveIds, moveNames,
            (int)pk.Version, GameName(pk.Version), pk.MetLocation,
            pk.MetLocation == 0 && pk.Format < 3 ? "" : pk.Format >= 5 && pk.Generation is 3 or 4
                ? Str.GetLocationName(false, pk.MetLocation, 5, 5, GameVersion.W2) // transferred up: the met location is Gen 5's "Poké Transfer"
                : Str.GetLocationName(false, pk.MetLocation, pk.Format, pk.Generation, pk.Version),
            pk.MetLevel, pk.CurrentFriendship, pk.PID, pk.EncryptionConstant, SpriteName(pk),
            [st[0], st[1], st[2], st[4], st[5], st[3]], pk.Ball == 0 ? "" : Name(Str.balllist, pk.Ball), Date(pk.MetDate),
            pk.EggLocation, pk.EggLocation == 0 ? "" : Str.GetLocationName(true, pk.EggLocation, pk.Format, pk.Generation, pk.Version), Date(pk.EggMetDate),
            pk.Format < 2 ? "" : Name(Str.HiddenPowerTypes, pk.HPType), pk.IsPokerusCured ? 2 : pk.IsPokerusInfected ? 1 : 0,
            [pk.Move1_PP, pk.Move2_PP, pk.Move3_PP, pk.Move4_PP], [pk.Move1_PPUps, pk.Move2_PPUps, pk.Move3_PPUps, pk.Move4_PPUps],
            string.Join(", ", ribbons), ribbons.Count, GameMarks(pk), la.Valid, la.Valid ? "" : la.Report(Language))
        {
            Type1 = type1, Type2 = type2, Type1Name = Name(Str.types, type1), Type2Name = type2 == type1 ? "" : Name(Str.types, type2),
        };
    }

    private static string Date(DateOnly? d) => d?.ToString("yyyy-MM-dd") ?? "";

    /// <summary>In-game markings as a ● ▲ ■ ♥ ★ ◆ bitmask (Gen 3 stores ● ■ ▲ ♥, so its middle bits are swapped).</summary>
    private static int GameMarks(PKM pk)
    {
        int bits = 0;
        if (pk is IAppliedMarkings<bool> b)
            for (int i = 0; i < b.MarkingCount; i++) bits |= b.GetMarking(i) ? 1 << i : 0;
        else if (pk is IAppliedMarkings<MarkingColor> c)
            for (int i = 0; i < c.MarkingCount; i++) bits |= c.GetMarking(i) != MarkingColor.None ? 1 << i : 0;
        return pk.Format == 3 ? (bits & 0b1001) | ((bits & 2) << 1) | ((bits & 4) >> 1) : bits;
    }

    private static string Name(ReadOnlySpan<string> list, int index) => (uint)index < (uint)list.Length ? list[index] : "";

    private static string GameName(GameVersion v) => v switch
    {
        GameVersion.RBY => "Rojo/Azul/Amarillo", // Gen 1-2 Pokémon do not record their exact game
        GameVersion.GSC => "Oro/Plata/Cristal",
        GameVersion.DP => "Diamante/Perla", // the save itself cannot tell the two apart
        GameVersion.RB => "Rojo/Azul",
        GameVersion.GS => "Oro/Plata",
        _ => Name(Str.gamelist, (int)v) is { Length: > 0 } n ? n : v.ToString(),
    };

    /// <summary>File name (without extension) of the PKHeX box sprite; mirrors PKHeX.Drawing's SpriteName rules up to Gen 7.</summary>
    private static string SpriteName(PKM pk)
    {
        if (pk.IsEgg) return "b_egg";
        int form = (Species)pk.Species is Species.Mothim or Species.Scatterbug or Species.Spewpa or Species.Rockruff or Species.Mimikyu ? 0 : pk.Form;
        var name = $"b_{pk.Species}";
        if (form != 0)
            name += $"-{form}" + (pk.Species == (int)Species.Pikachu && pk.Context == EntityContext.Gen6 ? "c" : "");
        if (pk.Gender == 1 && (Species)pk.Species is Species.Hippopotas or Species.Hippowdon or Species.Unfezant or Species.Frillish or Species.Jellicent or Species.Pyroar)
            name += "f";
        return pk.IsShiny ? name + "s" : name;
    }
}
