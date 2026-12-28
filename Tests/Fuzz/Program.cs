using PokemonBox;
using PokemonBox.Tests;
using SharpFuzz;

// Fuzz seeds <dir>            writes one folder of starting inputs per target
// Fuzz <target>               fuzzes that target; to be launched by afl-fuzz (see run.sh)
// Fuzz <target> <file>...     replays saved inputs, for example the crashes AFL++ found
switch (args)
{
    case ["seeds", var dir]:
        var rnd = new Random(1);
        foreach (string target in FuzzTargets.Names) Directory.CreateDirectory(Path.Combine(dir, target));
        for (int i = 0; i < SaveFactory.Games.Length; i++)
        {
            var sav = SaveFactory.Parse(SaveFactory.Empty(SaveFactory.Games[i]));
            var mon = SaveService.Describe(SaveFactory.Pokemon(sav, rnd), 0, 0, false);
            File.WriteAllBytes(Path.Combine(dir, "blob", $"{i}"), [(byte)mon.Generation, .. mon.Data]);
            foreach (byte mode in (byte[])[0, 1, 2]) File.WriteAllBytes(Path.Combine(dir, "save", $"{i}-{mode}"), [(byte)i, mode, 1, .. Edits(3)]);
            File.WriteAllBytes(Path.Combine(dir, "database", $"{i}"), [(byte)i, .. Edits(4)]);
        }
        break;
        byte[] Edits(int count) { var edits = new byte[count * 4]; rnd.NextBytes(edits); return edits; }
    case [var target]:
        Fuzzer.OutOfProcess.Run(stream => // a native crash (SQLite) ends the child process, not the campaign
        {
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            FuzzTargets.Run(target, copy.ToArray());
        });
        break;
    case [var target, .. var files]:
        foreach (string file in files)
        {
            string outcome;
            try { outcome = FuzzTargets.Run(target, File.ReadAllBytes(file)); }
            catch (Exception e) { outcome = $"FAILED {e}"; }
            Console.WriteLine($"{Path.GetFileName(file)}: {outcome}");
        }
        break;
}
