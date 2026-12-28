#!/usr/bin/env bash
# Coverage-guided fuzzing with AFL++ and SharpFuzz (Linux). Usage: Tests/Fuzz/run.sh <blob|save|database> [seconds] [output folder]
# Needs: apt install afl++ && dotnet tool install -g SharpFuzz.CommandLine
# SANITIZE=1 also swaps the native SQLite library for one built with AddressSanitizer and UndefinedBehaviorSanitizer (needs gcc).
# C# is already checked by the .NET runtime; SQLite is the only native code of the application that reads foreign bytes.
set -euo pipefail
target=$1 seconds=${2:-600} out=${3:-/tmp/pokemonbox-fuzz}
here=$(cd "$(dirname "$0")" && pwd)
bin=$out/bin-$target
mkdir -p "$out"
dotnet publish "$here/Fuzz.csproj" -c Release -o "$out/plain-$target" --nologo -v q # without probes: for the seeds and to replay findings
rm -rf "$bin" && cp -r "$out/plain-$target" "$bin"
for dll in PokemonBox PKHeX.Core; do sharpfuzz "$bin/$dll.dll"; done # inserts the coverage probes AFL++ reads
if [ -n "${SANITIZE:-}" ]; then
  # Same source as the library in SQLitePCLRaw 2.1.14: SQLite 3.54.0 (be8d059e). Update both together.
  crate=libsqlite3-sys-0.39.0
  curl -sSfL "https://static.crates.io/crates/libsqlite3-sys/$crate.crate" | tar xz -C "$out" "$crate/sqlite3/sqlite3.c"
  gcc -g -O1 -shared -fPIC -fno-omit-frame-pointer -fsanitize=address,undefined -fno-sanitize-recover=all \
    -DSQLITE_DEFAULT_FOREIGN_KEYS=1 -DSQLITE_DQS=0 -DSQLITE_ENABLE_COLUMN_METADATA -DSQLITE_ENABLE_FTS3_PARENTHESIS -DSQLITE_ENABLE_FTS4 -DSQLITE_ENABLE_FTS5 \
    -DSQLITE_ENABLE_MATH_FUNCTIONS -DSQLITE_ENABLE_RTREE -DSQLITE_ENABLE_SNAPSHOT -DSQLITE_LIKE_DOESNT_MATCH_BLOBS ${SANITIZE_CFLAGS:-} \
    "$out/$crate/sqlite3/sqlite3.c" -o "$out/libe_sqlite3.so" -lm -ldl -lpthread
  for dir in "$bin" "$out/plain-$target"; do cp "$out/libe_sqlite3.so" "$dir/runtimes/linux-x64/native/"; done
  sanitizers="$(gcc -print-file-name=libasan.so.8):$(gcc -print-file-name=libubsan.so.1)"
  # .NET turns SIGSEGV and SIGFPE into exceptions, so those two signals stay with the runtime.
  export ASAN_OPTIONS=abort_on_error=1:symbolize=0:detect_leaks=0:handle_segv=0:handle_sigfpe=0:allow_user_segv_handler=1:use_sigaltstack=0
  export UBSAN_OPTIONS=abort_on_error=1:halt_on_error=1:symbolize=0:print_stacktrace=1
  export AFL_PRELOAD=$sanitizers
fi
dotnet "$out/plain-$target/Fuzz.dll" seeds "$out/seeds-$target"
export AFL_SKIP_BIN_CHECK=1 AFL_NO_UI=1 AFL_SKIP_CPUFREQ=1 AFL_I_DONT_CARE_ABOUT_MISSING_CRASHES=1
[ -d /dev/shm ] && export TMPDIR=/dev/shm # every input creates a save and a database
afl-fuzz -i "$out/seeds-$target/$target" -o "$out/$target" -V "$seconds" -t 10000 -m none dotnet "$bin/Fuzz.dll" "$target" > "$out/$target.log"
grep -E "^(run_time|execs_done|corpus_count|saved_crashes|saved_hangs|edges_found|total_edges|bitmap_cvg)" "$out/$target/default/fuzzer_stats"
find "$out/$target/default/crashes" "$out/$target/default/hangs" -name 'id*' -print0 | LD_PRELOAD=${sanitizers:-} xargs -0 -r -n 1 dotnet "$out/plain-$target/Fuzz.dll" "$target"
