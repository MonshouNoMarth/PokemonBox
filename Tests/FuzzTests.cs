using PKHeX.Core;
using Xunit.Abstractions;

namespace PokemonBox.Tests;

/// <summary>A short, repeatable run of every fuzz target, plus the inputs that once broke something.</summary>
public class FuzzTests(ITestOutputHelper output)
{
    /// <summary>POKEMONBOX_FUZZ multiplies the number of inputs for long runs.</summary>
    private static readonly int Factor = int.TryParse(Environment.GetEnvironmentVariable("POKEMONBOX_FUZZ"), out int n) ? n : 1;

    [Theory, InlineData("blob", 3000), InlineData("save", 100), InlineData("database", 60)]
    public void Random_input_never_breaks_an_invariant(string target, int count)
    {
        var outcomes = new Dictionary<string, int>();
        var failures = new Dictionary<string, string>();
        var pool = target == "blob" ? Blobs() : [];
        for (int seed = 0; seed < count * Factor; seed++)
        {
            var input = Input(target, seed, pool);
            string outcome;
            try { outcome = FuzzTargets.Run(target, input); }
            catch (Exception e) { failures.TryAdd($"{e.GetType().Name}: {e.Message}", $"{seed}: {Convert.ToHexString(input)}\n{e.StackTrace}"); outcome = "FAILED"; }
            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
        }
        output.WriteLine($"{target}: " + string.Join("; ", outcomes.OrderByDescending(o => o.Value).Select(o => $"{o.Value} {o.Key}")));
        Assert.True(failures.Count == 0, string.Join("\n\n", failures.Select(f => $"{f.Key}\n{f.Value}")));
        Assert.True(outcomes.Count > 1, "every input took the same path");
    }

    private static List<byte[]> Blobs() => [.. SaveFactory.Games.SelectMany(game =>
    {
        var sav = SaveFactory.Parse(SaveFactory.Empty(game));
        var rnd = new Random(1);
        return Enumerable.Range(0, 8).Select(_ => SaveService.Describe(SaveFactory.Pokemon(sav, rnd), 0, 0, false)).Select(m => (byte[])[(byte)m.Generation, .. m.Data]);
    })];

    private static byte[] Input(string target, int seed, List<byte[]> pool)
    {
        var rnd = new Random(seed);
        if (target == "blob")
        {
            byte[] blob = [.. pool[rnd.Next(pool.Count)]];
            for (int i = rnd.Next(1, 6); i > 0; i--) blob[rnd.Next(1, blob.Length)] = (byte)rnd.Next(256);
            return blob;
        }
        var input = new byte[3 + 4 * rnd.Next(1, 12)];
        rnd.NextBytes(input);
        return input;
    }

    [Theory, MemberData(nameof(Regressions))]
    public void Inputs_that_once_failed_stay_fixed(string target, string hex) => FuzzTargets.Run(target, Convert.FromHexString(hex));

    public static TheoryData<string, string> Regressions => new()
    {
        // a Gen 6 Pokémon was read as Gen 7
        { "blob", "06ED360D5A00000482B4000000A1F1EC19633400000901000079D787C5080001554549052C0000000000000000000000000000000000000097000000000000000046006C0061006100660066007900000000000000000000000000B4014E026400EE001805000003000000000000BF00000000000036691E2D00000000000000000000690000000000000000000000000000000000000000000000000000000000007200000000000000000000000000004F005400510000000000000000000000000000000000000000004500000000000000000006081400000029000C1200180000000200000000" },
        // dirty name buffers made PKHeX decrypt data that was not encrypted
        { "blob", "0791C7983E0000AA8D2E0249007E5AB886D83B050005010000F466E7AC0900522242510A2A00000000000000000000000000F600000000000000000000000000004E00490043004B004B0000000000000000000000000000000075230058003F00E40010090000030000000000000000000000000085E7339A00000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000004C00000000000000B14F005400450000000000000000000000000000000000000000007800000000000000000013061200000039000206001E0000000200000000" },
        // the transfer to Gen 7 turned it into another species
        { "blob", "0568D8D7450000E64B2900180169FEECB040CC0400F42700021A554B441208000000000000000000008301FA00130230001D0F000002000000290C23A20A00000002100000000000004E004900430004005500FFFF000000000000000000E9001500000000000000DC4F0054004B00FFFF00000000000000000000000A030A00000F00000619000000" },
        // a huge number in a yes/no column overflowed the statistics
        { "database", "693E893D2AD51AF5D1352B9C7C7369034E4582" },
        // found by AFL++: species 253 does not exist in Gen 2, and its list format reads that number as "egg"
        { "blob", "02011000FD27000000700070186B009F005100660010103010101010101010105BFF5B0064A49C00101010104754107FE90121A48E01F55B21A45410BBDA266F" },
        // found by AFL++: an index that contradicts its table hid Pokémon or broke the box
        { "database", "0AACBFBFBFBFBFBFBFBFBFBFBFBFBFAABFBFBFBFBFBF5A5A5A5A5A" },
        { "database", "AC03E8FAF7335F02000A3FD954BFBF40BFBFBFBFBFBFBFBFBFBFBFBFBFBFBFBFBFBFBFBFC4D7BFBF3E5A" },
    };
}
