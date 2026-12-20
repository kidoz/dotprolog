# Runtime performance measurements

These workloads separate warmed execution from program growth. Run them in Release from the
benchmark project directory so BenchmarkDotNet can identify the project unambiguously:

```sh
cd benchmarks/DotProlog.Benchmarks
dotnet run -c Release -- --filter '*TermOrderBenchmarks*' '*SortingBenchmarks*' '*HostCallBenchmarks*' --job Short
dotnet run -c Release -- --filter '*LargeClauseBenchmarks*' '*EngineBenchmarks*' --job Short
dotnet run -c Release -- --filter '*ReloadBenchmarks*' --inProcess --warmupCount 3 --iterationCount 8 --launchCount 1 --outliers DontRemove --invocationCount 1 --unrollFactor 1
dotnet run -c Release -- --measure-reload-indexes
DOTNET_TieredCompilation=0 dotnet run -c Release -- --filter '*StaticIndexBenchmarks*' --inProcess --warmupCount 4 --iterationCount 8 --launchCount 1 --outliers DontRemove --invocationCount 512 --unrollFactor 1
DOTNET_TieredCompilation=0 dotnet run -c Release -- --filter '*IndexedQueryBenchmarks*' --inProcess --warmupCount 4 --iterationCount 8 --launchCount 1 --outliers DontRemove --iterationTime 50
DOTNET_TieredCompilation=0 dotnet run -c Release -- --measure-query-setup
DOTNET_TieredCompilation=0 dotnet run -c Release -- --measure-reader-chains
DOTNET_TieredCompilation=0 dotnet run -c Release -- --measure-consult
DOTNET_TieredCompilation=0 dotnet run -c Release -- --measure-reload-gc
DOTNET_TieredCompilation=0 dotnet run -c Release -- --filter '*LargeSourceBenchmarks*' --inProcess --warmupCount 3 --iterationCount 8 --launchCount 1 --outliers DontRemove --invocationCount 32 --unrollFactor 1
DOTNET_TieredCompilation=0 dotnet run -c Release -- --filter '*SourcePathBenchmarks*' --inProcess --warmupCount 3 --iterationCount 8 --launchCount 1 --outliers DontRemove --invocationCount 256 --unrollFactor 1
DOTNET_TieredCompilation=0 dotnet run -c Release -- --filter '*QueryBindingBenchmarks*' --inProcess --warmupCount 4 --iterationCount 8 --launchCount 1 --outliers DontRemove --iterationTime 50
dotnet run -c Release -- --profile-churn dynamic 30 1000 --verify-storage
dotnet run -c Release -- --profile-churn dynamic-rules 30 1000 --verify-storage
dotnet run -c Release -- --profile-churn dynamic-held 30 1000 --verify-storage
dotnet run -c Release -- --profile-churn dynamic 100 1000 --verify-memory
dotnet run -c Release -- --profile-churn dynamic-rules 100 1000 --verify-memory
dotnet run -c Release -- --profile-churn float 10 1000
dotnet run -c Release -- --profile-churn big 10 1000
dotnet run -c Release -- --profile-churn rational 10 1000
dotnet run -c Release -- --profile-churn text 10 1000
```

Comparison covers atoms, fixnums, finite compounds and cycles. Sorting covers 32 and 1,024 atomic or
compound keys; its timing includes list construction. Large-table measurements cover 20 and 4,096
clauses on consulted bytecode, generated C#, and direct IL. Roslyn compilation, installation and
JIT warmup are outside the timed operations. Hit selects the last clause, miss rejects an absent
key, and scan exhausts every clause. These tables contain distinct integer keys; wildcard-heavy
and heavily duplicated tables need separate measurements.

The churn profile is a bounded experiment rather than a stationary BenchmarkDotNet case. Each
round creates another batch of distinct values or asserts and retracts another batch of facts.
It reports retained managed bytes after full GC, process working set, bytes allocated while
minting, average latency of 10,000 live-fact lookups, emitted code words, linked clause records,
and intern-table counts. It also reports constant-pool slots, code/constant array capacities, and
whether a retained reader is active. `dynamic-rules` asserts clauses with conditional bodies;
`dynamic-held` keeps a reader open for the first half of the run, then resets it. The optional
`--verify-storage` flag checks that code/constant high-water marks and capacities stay fixed after
the first batch, or after reader release in the held-reader case. `--verify-memory` runs a separate
experiment without per-round logging or OS process sampling: after ten warmup batches, it checks
that full-GC managed memory stays within a 64 KiB range, as well as checking code/constant storage.
It requires at least twenty batches of fact or rule churn. Round zero includes initial JIT effects; use later rounds for warmed
lookup comparisons. Working set includes native/JIT/runtime memory and varies with the host.
Managed allocation and retained memory measure different things.

## Named source reloads

`ReloadBenchmarks` measures a batch of 64 replacements of one named file and reports
time per replacement. Each version defines 3 or 64 distinct integer facts. Growth
starts each iteration with a fresh engine seeded with one fact. Replay starts with
all 64 versions already published. Setup builds the strings, checks every answer in
order and verifies that replay leaves code and constant counts unchanged. The timed
operation includes parsing, compilation and installation.

On 2026-12-16, two local Release builds compared the same reload cache with doubling
and with 50% growth from 64 slots plus reuse of the empty slot found by a failed
search. Runs used BenchmarkDotNet 0.15.8 on Apple M4 Max, macOS Arm64, .NET SDK
10.0.405 and runtime 10.0.16. Separate processes ran in baseline, candidate,
candidate, baseline order. Rates are the reciprocal of median time across 16
measured batches per case, retaining outliers.

| Facts per version | Workload | Doubling, reloads/s | Smaller increments, reloads/s |
|---:|---|---:|---:|
| 3 | Growth | 403.8 | 407.5 |
| 3 | Replay | 410.1 | 427.8 |
| 64 | Growth | 405.9 | 405.3 |
| 64 | Replay | 401.8 | 392.1 |

Run-to-run variation limits conclusions about speed. A separate memory check loaded
4,608 disjoint three-fact versions and proved a bound query after each replacement.
At 133 checkpoints around both policies' resize boundaries, code, constant and atom
counts matched. Full-GC managed heap size was lower at 100 checkpoints and higher
at 33. At 4,096 replacements the new build retained 49,552 more bytes. At 4,608 it
retained 180,256 fewer bytes.

Separate instrumented builds sampled `GC.GetAllocatedBytesForCurrentThread()`
immediately around each slot array allocation for the same 4,608 versions.
Each version adds three clause entries and one ordered index. The overlap figure
sums the measured sizes of both active arrays and the incoming replacement while
the loader copies entries. It excludes other objects and arrays awaiting collection.

| Lookup storage | Doubling | Smaller increments |
|---|---:|---:|
| Resizes | 24 | 34 |
| Largest replacement array | 393,240 B | 223,984 B |
| Maximum overlap during a resize | 688,200 B | 439,696 B |
| Total array allocation | 983,568 B | 969,872 B |
| Final active arrays | 491,568 B | 323,552 B |

These figures describe the lookup arrays only. Peak process memory depends on
other allocations and collection timing. Distinct published code still accumulates.

### Bytecode retained by distinct facts

A separate comparison kept the smaller lookup increments in both builds and
changed how the compiler emits reloaded static facts with constant arguments.
The same 4,608 three-fact replacements each added two words for the ordered
index. Omitting the empty frame reduced each one-argument fact from seven
words to four. Both runs started with 27,066 words of code and finished with
14,021 constants and 626 atoms. Every bound query succeeded.

| Storage after 4,608 replacements | With frames | Without empty fact frames |
|---|---:|---:|
| Bytecode words added | 105,984 | 64,512 |
| Total bytecode words | 133,050 | 91,578 |
| Code array capacity in words | 262,144 | 131,072 |
| Managed heap after full GC | 4,459,272 B | 3,922,664 B |

The 39% reduction in added words includes the index instructions. Heap savings
depend on array growth boundaries. At 4,096 replacements both code arrays
still held 131,072 words. A host can retain and run an earlier entry address,
so the engine keeps distinct published blocks even when no reader is active.

The same four-run benchmark protocol on the same host gave the following
median rates. Measured allocation per replacement increased by 2.1 to 2.5 KB
on a base of 2.7 to 2.9 MB. These short runs establish no general speedup.

| Facts per version | Workload | With frames, reloads/s | Without empty fact frames, reloads/s |
|---:|---|---:|---:|
| 3 | Growth | 448.3 | 482.9 |
| 3 | Replay | 523.7 | 532.4 |
| 64 | Growth | 489.6 | 511.6 |
| 64 | Replay | 516.2 | 510.7 |

For comparison, a separate Modern run declared `:- dynamic(item/1).` in every
version and enumerated the three answers in order after each reload. With no
suspended reader, the 133 post-reload samples ranged from 27,089 to 27,103 code
words and 200 to 202 constant slots. The code array stayed at 32,768 words.
Dynamic clauses can be reclaimed when no active call can see them. Use this
option only for predicates that should allow runtime updates. The workload
used small integers and introduced no new atoms during the replacements.

### Repeated constants across definitions

Two Release builds with the same fact instructions compared local constant
deduplication with an additional lookup of published constants. Each run
started with `item(0,0,0,0).` and loaded 2,048 different single-fact versions
of the same named file. Each replacement returned exactly one answer with
all four expected arguments. Both builds added 26,624 code words per workload.

| Values in each fact | Slots added with local lookup | Slots added with sharing |
|---|---:|---:|
| Version number and three fixed integers | 8,192 | 2,051 |
| Four consecutive integers, shifted by one per version | 8,192 | 2,051 |
| Four base-eight digits of the version number | 6,781 | 8 |
| Four entirely new integers | 8,192 | 8,192 |

For the first two workloads, final constant array capacity fell from 16,384
to 4,096 cells, saving 96 KiB of array payload. The extra lookup uses 254
integer indices per reload cache (1,016 bytes of payload) even if every value
is new. A hash collision can evict an index and cause a later duplicate.
New values and distinct published instructions can still accumulate.

On the same host, the four-run `ReloadBenchmarks` comparison with disjoint
integer facts was repeated with the build order reversed. Rates below use
the median of all 32 timed batches per build and case. The largest slowdown
was in 64-fact replay, down 5.7% in the first comparison and 1.4% on repeat.
Pooled median allocation differed by less than 1.3 KB per reload on a base
of 2.7 to 2.9 MB.

| Facts per version | Workload | Local lookup, reloads/s | With sharing, reloads/s |
|---:|---|---:|---:|
| 3 | Growth | 460.8 | 477.7 |
| 3 | Replay | 537.3 | 530.0 |
| 64 | Growth | 502.3 | 492.8 |
| 64 | Replay | 510.9 | 499.4 |

### Static indexes with changing clause addresses

`--measure-reload-indexes` registers 2,048 tables of 64 clauses each, with new
addresses for every table. It counts bytes allocated by registration on the
calling thread. After construction, it checks the first address of each table
and counts distinct key arrays by comparing the underlying spans. The two
Release builds used the same measurement code on the host above. This first
comparison isolated key sharing while both builds used dictionary buckets.

| First-argument keys | Before, allocated bytes | After, allocated bytes | Key arrays before | Key arrays after |
|---|---:|---:|---:|---:|
| Same 64 integers | 15,712,576 | 712,248 | 2,048 | 1 |
| Four rotating orders | 15,712,464 | 734,120 | 2,048 | 4 |
| Repeated integers and wildcards | 7,405,776 | 708,080 | 2,048 | 1 |
| Last key changes | 15,712,464 | 15,712,552 | 2,048 | 2,048 |
| All keys change | 15,712,464 | 15,712,552 | 2,048 | 2,048 |

With unchanged keys, the retained key array payload fell from 1 MiB to 512
bytes. Matching buckets are shared too. Each table still needs its own
addresses. The bounded lookup added 88 bytes of allocation when every key
sequence was different. These figures exclude parsing and code emission.

The separate end-to-end `ReloadBenchmarks` workload uses distinct keys for
each new version. Across 32 timed batches per build and case, median reload
rates changed by −0.7% to +6.1%. The 64-fact growth case was 3.0% slower
in the first comparison and 6.8% faster when build order was reversed.
The timing results are inconclusive. In separate lookup checks, 100,000
bound hits and 100,000 misses allocated zero bytes for 64 distinct keys.

### Static indexes with changing keys

The next comparison kept key sharing enabled in both Release builds. The new
lookup stores clause positions and checks the keys already held by the table.
The same registration benchmark measured the following allocations for 2,048
tables of 64 clauses each.

| First-argument keys | Dictionary, bytes | With compact buckets, bytes |
|---|---:|---:|
| Same 64 integers | 712,248 | 705,704 |
| Four rotating orders | 734,120 | 708,296 |
| Repeated integers and wildcards | 708,080 | 708,208 |
| Last key changes | 15,712,552 | 3,055,144 |
| All new consecutive integers | 15,712,552 | 2,490,664 |
| All new scattered integers | 15,712,552 | 2,507,464 |
| Seven new integers repeated per table | 7,897,384 | 7,930,152 |
| New integers with every thirteenth key a wildcard | 15,319,336 | 2,588,968 |

With new consecutive integers, registration allocated 84% fewer bytes. Both
builds kept 2,048 distinct key arrays. Each new lookup needed 64 four-byte
bucket heads and no links, or 512 KiB of array payload across all versions.
The seven-key case exceeded the limit of eight entries in one bucket and
used the dictionary fallback, costing an extra 16 bytes per table.

A separate engine run replaced a named file with 256 versions of 64 facts
each, using new consecutive integers in both arguments of `item/2`. Managed
heap growth after full GC fell from 3,112,488 to 2,171,288 bytes in that run.
Both builds finished with 142,269 code words and 16,581 constants. Replaying
all versions in reverse order left both counts unchanged.

An isolated bound lookup test used equal numbers of present and absent
integer keys. It requested the next candidate once if the first lookup
succeeded. With tiered compilation disabled, each process warmed up for
four batches and timed eight batches of 524,288 requests. Median times
below cover four processes per build with the launch order reversed halfway
through. All timed batches allocated zero bytes.

| 64-clause table | Before, ns per request | After, ns per request |
|---|---:|---:|
| Consecutive integers | 5.45 | 3.31 |
| Scattered integers | 5.77 | 3.48 |
| Consecutive integers and wildcards | 51.05 | 48.07 |
| Repeated integers and wildcards | 68.91 | 70.49 |
| Public registration with consecutive integers | 5.45 | 5.78 |

The last two cases used dictionaries in both builds. Public registration was 6% slower
in this test. End-to-end `ReloadBenchmarks` rates for 64 facts barely changed
across 32 timed batches per build. Growth went from 499.9 to 499.8 reloads/s
and replay from 503.1 to 502.3. For three facts, which use linear search,
growth fell 2.3% and replay held at 527.4 reloads/s.

### Repeated keys and public indexes

The next comparison used commit `c1a099d` as the baseline on the same host.
The dictionary fallback now counts repeated keys before filling their ranges
in a single array. Large public tables can use ordinal buckets with a private
copy of the keys. The fallback needs no copy.

The table gives bytes allocated during registration of 2,048 tables with
64 clauses each. The reload rows use `--measure-reload-indexes`. A separate
public registration probe prepared the input arrays before measuring
`AddStaticIndex`, so the figures include any copies made by the runtime.

| Registration | Keys per table | Before, bytes | After, bytes |
|---|---|---:|---:|
| Reload | Seven new integers repeated | 7,930,152 | 3,440,936 |
| Reload | 64 new consecutive integers | 2,490,664 | 2,490,664 |
| Public | Seven new integers repeated | 6,258,896 | 1,769,768 |
| Public | 64 new consecutive integers | 14,074,064 | 1,917,136 |
| Public | 64 distinct integers with the same hash | 14,074,064 | 13,893,840 |
| Public | Wildcards only | 2,425,040 | 983,248 |

The 57% saving for repeated reload keys covers index construction. Total
engine memory also depends on the code and constants retained by each version.

`StaticIndexBenchmarks` checks each result against linear search before timing.
Half the bound requests use absent integers. The public case has consecutive
keys. The reload cases use seven repeated integers, with every thirteenth
clause in the mixed case accepting any key. `FirstAndNext` asks for a second
candidate when the first lookup succeeds. `FromVaryingPosition` makes one
lookup from a position distributed across the table.

On 2026-12-17, four processes per build ran the command above in alternating
build order, reversing the order halfway through. Each median covers 32 timed
batches of 524,288 requests. All timed batches allocated zero bytes.

| Clauses | Workload | First and next before, ns | After, ns | Varying position before, ns | After, ns |
|---:|---|---:|---:|---:|---:|
| 64 | Public | 5.85 | 3.36 | 4.36 | 2.69 |
| 64 | Repeated | 30.38 | 7.07 | 18.26 | 7.04 |
| 64 | Mixed | 71.96 | 12.68 | 37.85 | 14.59 |
| 4,096 | Public | 5.58 | 3.40 | 4.03 | 3.30 |
| 4,096 | Repeated | 38.48 | 8.93 | 21.88 | 12.44 |
| 4,096 | Mixed | 98.34 | 16.36 | 52.97 | 28.02 |

These timings isolate candidate selection. They exclude unification, clause
execution and the cost of registering a table. In a separate repeat of the
earlier 64-clause lookup test, public registration went from 5.61 to 3.00 ns
per request. The reload control with fresh consecutive keys went from 2.96
to 3.00 ns.

## Complete indexed queries

`IndexedQueryBenchmarks` measures a warmed call to `item(Key, Row)` through
exhaustion. Each query writes every returned row number into a reusable buffer.
Setup checks the exact sequence against the source facts on all three paths.
Consultation, goal compilation and predicate binding happen before timing.

- `MachineCall` builds the arguments, calls the predicate and uses `Redo` until
  failure. It reads each row from the machine before backtracking.
- `TypedHost` enumerates `PrologHost.CallAll` with prebuilt inputs and reads
  the detached integer from each output array.
- `QuerySolutions` enumerates a compiled `PrologQuery` and reads the named
  `Row` binding from each solution.

Hit selects the last consecutive key. Miss looks for an absent key.
Scan leaves both arguments unbound and bypasses key lookup. These three cases
use a first consultation. Repeated and mixed replace a named file and query
`item(3, Row)` over seven repeating keys. In the mixed case every thirteenth
fact has a wildcard first argument, starting at row zero.

On 2026-12-17, the same Release benchmark ran against the runtime from
`c1a099d` and the runtime with packed ranges and public ordinal buckets.
Only the runtime assembly differed. The host was an Apple M4 Max running
macOS Arm64, .NET SDK 10.0.405, runtime 10.0.16 and BenchmarkDotNet 0.15.8.
With tiered compilation disabled, the four processes ran in candidate,
baseline, baseline, candidate order. Each median covers 16 measured batches
per build with a 50 ms target per batch and all outliers retained.

Median time per complete query in nanoseconds, before → after.

| Clauses | Workload | Answers | MachineCall | TypedHost | QuerySolutions |
|---:|---|---:|---:|---:|---:|
| 64 | Hit | 1 | 41.7 → 40.1 | 125.4 → 123.7 | 214.9 → 211.3 |
| 64 | Miss | 0 | 19.5 → 18.6 | 89.0 → 86.7 | 82.8 → 81.0 |
| 64 | Repeated | 9 | 597.4 → 296.3 | 920.3 → 545.1 | 1,605 → 1,295 |
| 64 | Mixed | 13 | 1,171 → 527 | 1,613 → 855 | 2,573 → 1,946 |
| 64 | Scan | 64 | 2,135 → 2,160 | 3,621 → 3,683 | 8,841 → 8,643 |
| 4,096 | Hit | 1 | 41.9 → 39.0 | 126.5 → 122.1 | 217.4 → 210.9 |
| 4,096 | Miss | 0 | 19.3 → 18.9 | 85.8 → 85.3 | 82.1 → 79.8 |
| 4,096 | Repeated | 585 | 45,764 → 28,687 | 62,719 → 42,817 | 103,600 → 83,780 |
| 4,096 | Mixed | 856 | 97,481 → 58,323 | 121,970 → 77,991 | 178,779 → 138,430 |
| 4,096 | Scan | 4,096 | 135,592 → 135,271 | 221,932 → 223,318 | 549,971 → 539,535 |

Both run orders showed shorter times for repeated keys and wildcards. With
4,096 clauses, the reduction was 37–40% for machine calls, 32–36% for the
typed host and 19–23% for named solutions. Single hits and misses saved at
most 3.4% on the two higher-level APIs. Full scans changed by at most 2.3%
in either direction, so the results give little evidence of a scan benefit.

A separate check measured current-thread allocation over 348,672 queries
across both builds after 32 warmup calls per case. It ran 256 queries for
each 4,096-clause case with multiple answers and 8,192 for each other case.
Machine calls allocated zero bytes. In the 856-answer mixed case, the typed
host allocated 48,152 bytes per query and named solutions allocated 226,080.
Average allocation differed by less than 0.1 byte per query between builds
in every case.

### Sharing variable names across answers

The next comparison kept the faster indexes in both builds. Only the compiler
assembly changed. The baseline built a dictionary for each answer. The new
implementation shares variable names across answers and stores a single value
directly. The same host, build order and timing settings were used with the
filter `*IndexedQueryBenchmarks.QuerySolutions*`. The allocation figures use the
separate current-thread check described above.

| Clauses | Workload | Answers | Bytes per query before → after | Median µs per query before → after |
|---:|---|---:|---:|---:|
| 64 | Hit | 1 | 360 → 168 | 0.214 → 0.130 |
| 64 | Miss | 0 | 96 → 96 | 0.082 → 0.083 |
| 64 | Repeated | 9 | 2,472 → 744 | 1.341 → 0.601 |
| 64 | Mixed | 13 | 3,528 → 1,032 | 2.000 → 0.940 |
| 64 | Scan | 64 | 18,528 → 8,800 | 8.92 → 4.03 |
| 4,096 | Hit | 1 | 360 → 168 | 0.211 → 0.131 |
| 4,096 | Miss | 0 | 96 → 96 | 0.082 → 0.081 |
| 4,096 | Repeated | 585 | 154,536 → 42,216 | 86.51 → 42.47 |
| 4,096 | Mixed | 856 | 226,080 → 61,728 | 143.14 → 80.27 |
| 4,096 | Scan | 4,096 | 1,179,744 → 557,152 | 550.97 → 248.27 |

For the mixed query with 856 answers, allocation fell 73% and elapsed time
fell 44%. Each answer with one integer binding took 72 bytes, down from 264.
The scan returned two integer bindings per answer. Misses produced no
solutions and showed little change.

There are two tradeoffs. Compiling a query now allocates shared metadata
once, including a name lookup table above four variables. A separate probe
compiled 128 goals per width after 64 warmups. Setup allocated 32 extra bytes
for one variable and about 2.1 KB extra for 64 variables. For a wide query
that runs only once, this can outweigh the saving on its first answer.

In another probe, capturing a 64-variable answer with `FirstOrDefault()` and
reading each value by name took 2.21 µs, down from 2.72 µs. Rereading all
64 names on an already saved answer took 754 ns, up from 656 ns. Rereading
one, two or four names became faster. These medians cover ten batches per
build and width with the build order reversed halfway through.

### Wide query variables

This follow-up compares `44868d2` with the compiler that reuses parsed
variables and builds a compact name lookup for wide queries. Both builds
ran the same benchmark assembly on an Apple M4 Max, macOS Arm64, .NET SDK
10.0.405 and runtime 10.0.16. Only the compiler assembly differed.

The goal binds `X1=1` through `Xn=n`. Setup measures current-thread allocation
inside `PrologEngine.Query` for 128 compilations after 64 warmups, with a
fresh engine per batch. Each compiled goal is checked outside the measurement.
The table gives median bytes per compilation across ten batches, rounded to
whole bytes. The two timing columns use BenchmarkDotNet with the settings
above and independently constructed lookup names. Each median covers 16
iterations per build, reversing build order for the second pair of runs.

| Variables | Setup bytes before → after | Read all saved bindings, ns before → after | Capture and read, ns before → after |
|---:|---:|---:|---:|
| 1 | 3,696 → 3,160 | 2.86 → 2.98 | 71.9 → 70.2 |
| 4 | 9,984 → 9,280 | 24.2 → 23.6 | 179 → 173 |
| 5 | 11,576 → 10,480 | 44.8 → 22.2 | 225 → 206 |
| 16 | 24,016 → 21,960 | 157 → 83.5 | 628 → 555 |
| 64 | 99,624 → 92,936 | 724 → 321 | 2,446 → 1,962 |

At 64 variables, setup allocated 6.7% less, reading all saved bindings took
56% less time and capturing and reading an answer took 20% less time. Saved
reads allocated zero bytes at every width. Capture still allocated 2,120
bytes at 64 variables. Allocation also held steady across the ten indexed
query cases above, including 61,728 bytes for 856 mixed answers.

The timing gains depend on the names. Five variables ending in the same
four characters force a fallback to an ordinal dictionary. The temporary
lookup array then adds to setup allocation. The one-variable read increased
by 0.12 ns in this run.

Compilation timings varied with batch order and garbage collections. At
16 variables the first ten batches showed a 17% slowdown. A follow-up
with 60 batches per build interleaved with other widths showed an 11%
speedup. Setup allocation was more consistent across runs.

### Query compilation allocations

The next comparison uses `83de2ab` as the baseline on the same host. The
benchmark and runtime assemblies stayed fixed while the syntax and compiler
assemblies changed. Run `--measure-query-setup` above to measure both the
complete `Query` call and an independent `TermReader.ReadTerm` call with
the same operators, character conversions and flags. The query already
includes reading, so the two columns overlap.

Each run measured 128 calls after 64 warmups at each width. Both runs
per build produced the same rounded allocation figures, with the build
order reversed for the second pair.

| Variables | Reader bytes before → after | Complete setup bytes before → after |
|---:|---:|---:|
| 0 (`true`) | 800 → 688 | 1,440 → 1,248 |
| 1 | 1,312 → 968 | 3,160 → 2,464 |
| 2 | 2,112 → 1,424 | 6,200 → 5,096 |
| 4 | 4,208 → 2,832 | 9,280 → 7,024 |
| 5 | 5,096 → 3,376 | 10,480 → 7,816 |
| 16 | 15,408 → 9,848 | 21,960 → 13,792 |
| 64 | 60,096 → 37,640 | 92,936 → 59,584 |

At 64 variables, allocation fell by 33,352 bytes (36%). A separate build
with current-thread allocation counters around each phase identified three
sources of the saving.

- Reading saved 22,456 bytes. The lexer copies unchanged text directly
  from the source and reuses the converted digits of decimal integers.
- Normalization saved 6,272 bytes. The quoted-text check indexes arguments
  directly and visits earlier goals before the rest of the conjunction.
- Compiler construction and emission saved 4,624 bytes. After collecting
  the names, the compiler clears that dictionary and uses its capacity
  for variable slots. Both builds emitted 714 instruction words and 64
  constants per query.

The reader still accounts for 63% of setup allocation in this example.
Tokenization took 7,096 bytes and term depth validation took 4,208 bytes
of its 37,640 bytes. The workload uses unquoted names and decimal integers.
Actual conversions, quoted text and different term shapes can change these
costs. The setup totals also include occasional growth of the engine's
code and constant arrays.

In a separate timing probe, median setup time for 64 variables fell from
50.5 µs to 39.3 µs. Each build ran ten batches with the same warmup and
query counts. Only `Query` was timed. Both run pairs showed a decrease,
though the magnitude can vary with garbage collection and machine load.

### Syntax trees and depth validation

The next comparison starts from the optimized compiler and lexer above.
Only the syntax assembly changed. The same `--measure-query-setup` runs
measured allocation, with compiler and benchmark binaries held fixed.

| Variables | Reader bytes before → after | Complete setup bytes before → after |
|---:|---:|---:|
| 1 | 968 → 936 | 2,464 → 2,432 |
| 2 | 1,424 → 1,328 | 5,096 → 5,000 |
| 4 | 2,832 → 2,384 | 7,024 → 6,576 |
| 16 | 9,848 → 7,768 | 13,792 → 11,712 |
| 64 | 37,640 → 29,320 | 59,584 → 51,264 |

At 64 variables the reader allocated 22% less and total setup allocated
14% less. Checking earlier goals before the tail reduced the depth stack
from 4,208 to 120 bytes. Storing each pair of operands together saved
4,064 bytes across 127 binary operators. Collecting each left operand
with its operator span saved another 168 bytes.

The reader still reports the rightmost depth violation. It skips the
descendants of each offending term and finishes checking the remaining
branches. Malformed input with several deep branches can therefore require
more work. The nesting limit remains 512.

In the ten-batch timing probe, median 64-variable setup stayed near
37.5 µs. At two variables it increased from 1.56 to 1.59 µs. A separate
reader probe with 20,000 copies of the atom `a` in a list reduced allocation
from 5.57 MB to 3.89 MB. These measurements describe the tested shapes.

### Temporary storage for operator chains and lists

The first implementation kept four pending items locally and rented
blocks of 16, 64, 256 and then 1,024 entries from the shared array pool.
The reader builds the tree in reverse order. The resulting syntax tree
owns its operands and source spans.

The `--measure-reader-chains` command compares shapes using the same
operator table, character conversions and flags. The baseline was
`086a166`. Only the syntax assembly changed. After three warmups per
case, the command measures current-thread allocation for
`max(2, floor(8192 / length))` reads.

| Input | Items | Bytes per read before → after |
|---|---:|---:|
| Conjunction of `x=1` goals | 3 | 1,848 → 1,696 |
| Conjunction of `x=1` goals | 64 | 28,368 → 25,208 |
| Conjunction of `x=1` goals | 1,024 | 443,184 → 393,848 |
| Conjunction of `x=1` goals | 20,000 | 9,253,800 → 7,681,152 |
| Alternatives of `x=1` goals | 20,000 | 9,733,776 → 8,161,128 |
| List of `a` atoms | 3 | 1,280 → 1,192 |
| List of `a` atoms | 64 | 12,584 → 11,528 |
| List of `a` atoms | 1,024 | 189,320 → 172,808 |
| List of `a` atoms | 20,000 | 3,885,312 → 3,361,296 |
| Ordinary arguments in `f(a,...,a)` | 20,000 | 1,805,368 → 1,805,368 |

These are warmed allocations. The pool can retain empty blocks for reuse.
In fresh processes, the first 64-element list allocated 14,176 bytes,
up from 12,608. At 20,000 elements, even the first list allocated less,
falling from 3.89 MB to 3.53 MB.

The 64-variable setup probe above measured a further decrease from
51,264 to 48,104 bytes per query. Timing varied by input size. In ten
batches per build with the order reversed halfway through, median list
reading time rose about 6% at 64 elements and 4% at 1,024 elements.
At 20,000 elements it fell about 15%, though the unchanged argument
control also sped up by a similar amount. The allocation savings were
more consistent than the timing changes.

### First use and repeated reads

Lists, operator chains and depth checks keep four items locally.
The reader combines the first two rentals into a reusable 80-entry
buffer. This leaves the threshold for requesting 256 entries at
85 pending items. Further blocks hold 1,024 entries each. Nested
reads rent a separate buffer while an outer read is using the first one.

Each thread can retain one buffer shared by lists and program clauses,
one for operator chains and one for depth checks. The reader allocates
these buffers on demand.
On success or failure, it clears their references and returns all other
blocks to the pool. Reading a bare atom also reuses the prefix lookup
when determining its priority.

The following measurements compare the two buffer strategies above
with the same benchmark, compiler and runtime assemblies. Each first-use
case ran in a fresh process after eight reads of `f(a,3)=X` to initialize
the reader without using sequence buffers.

| Input | First read, bytes before → after | Warmed read, bytes before → after |
|---|---:|---:|
| 64 list elements | 14,176 → 12,136 | 11,528 → 11,440 |
| 64 goals | 29,136 → 27,096 | 25,208 → 25,120 |
| 1,024 list elements | 185,032 → 185,040 | 172,808 → 172,808 |
| 20,000 list elements | 3,534,824 → 3,534,832 | 3,361,296 → 3,361,296 |

The `first_read_bytes` column in `--measure-reader-chains` captures the
first read of each case in a single process. Earlier cases may already
have initialized the pool. For example, the first 85-element list now
initializes pooled list storage, and that read can allocate more even
though its warmed allocation is unchanged.

A separate timing probe used four paired runs in alternating order,
five batches per run and the median of 20 batches per build. Each batch
read the same list of atoms `max(2, floor(16384 / length))` times.
At 64 elements, the median fell from 12.40 to 11.78 µs. At 1,024 it fell
from 195.6 to 182.8 µs. The 64-element result improved in three of four
pairs, and the 1,024-element result improved in all four. These timings
include the operator lookup change. The ordinary argument control also
improved by about 3% at both sizes.

## Loading and reloading source files

`--measure-consult` reports median elapsed microseconds and managed bytes allocated on the
calling thread. Each operation has three warmups and eleven measurements. Every trial starts
with a fresh Modern engine. Setup, disposal and execution of queued initialization goals are
outside the measurement.

- `text` passes the source string and its absolute path to `ConsultText`. Greymere still reads
  its art module from disk.
- `file` calls `ConsultFile` with the same path. The file has already been read during setup,
  so this measures a warm filesystem.
- `reload` loads the file once before timing a second `ConsultFile` on the same engine.
  The second call includes checking the replacement before publishing it.

The reader copies operator tables when it saves and restores module state. Previously, installing
each default or copied definition sorted the table and kept a snapshot for `current_op/3`.
The reader now saves one snapshot of the completed table. Ordinary `op/3` updates still
preserve earlier snapshots for backtracking. Replacing the table ends an enumeration that
started on the old table.

On 2026-12-17, four paired Release runs compared `b14a158` with this change on an Apple
M4 Max running macOS Arm64 and .NET 10.0.16. Both builds used the same benchmark with
tiered compilation disabled. The order alternated between pairs. Each cell shows the
median of four process medians in bytes per call, before → after.

| Program | Text | File | Reload |
|---|---:|---:|---:|
| Pricing rules | 727,672 → 319,176 | 988,248 → 579,752 | 3,702,680 → 2,291,560 |
| Text grammar | 604,608 → 307,968 | 866,616 → 569,976 | 3,409,160 → 2,295,528 |
| Natural language | 741,592 → 444,952 | 1,021,784 → 725,144 | 3,991,424 → 2,877,792 |
| Greymere | 3,926,608 → 3,109,616 | 4,360,472 → 3,543,480 | 7,282,708 → 5,573,992 |
| ISO conformance | 2,339,896 → 2,043,256 | 2,834,184 → 2,537,544 | 7,274,644 → 6,157,304 |

Allocations fell in all four pairs for every workload. Median reload time fell from
9.12 to 6.72 ms for pricing and from 14.11 to 12.55 ms for Greymere. First-load
timings varied more. Loading the natural language file improved in only two pairs,
with an overall median of 4.45 ms before and 4.31 ms after.

### Memory used to validate replacements

Before publishing a replacement, the loader compiles it in a private engine. That
engine needs heap space to copy dynamic clauses. It never executes goals, so it can
start with empty arrays for environments, trail entries, choice points and saved
arguments. In the build measured here, its heap started at 256 cells
and grew first to 4,096 and then to 65,536 cells. The current build
defers the first allocation until a clause needs heap space. Larger
requests and configured limits use the same capacity checks as ordinary
machines.

A separate allocation probe around machine construction during validation measured
1,076,072 bytes before and 14,088 bytes after this change. The growth steps matter
for large clauses. Doubling from 256 cells at each resize allocated about 505 KB
more than the baseline when reloading a dynamic fact with a list of 16,384 atoms
and a shared variable. Skipping intermediate sizes saved about 229 KB against the
same baseline. The probe checked that the reloaded clause still returned the
expected list length and shared the variable with its first argument.

Eight paired Release runs of `--measure-consult` compared this change with
`39bc3e0` on the same machine and runtime. Each build ran first in four pairs.
The table gives the median of eight process medians for the second file load.

| Program | Allocated bytes before → after | Reduction | Elapsed ms before → after |
|---|---:|---:|---:|
| Pricing rules | 2,291,560 → 1,229,576 | 46.3% | 6.97 → 6.81 |
| Text grammar | 2,295,528 → 1,233,544 | 46.3% | 6.33 → 6.24 |
| Natural language | 2,877,792 → 1,815,808 | 36.9% | 6.92 → 6.68 |
| Greymere | 5,574,176 → 4,512,192 | 19.1% | 12.32 → 12.34 |
| ISO conformance | 6,157,304 → 5,095,320 | 17.2% | 11.21 → 11.28 |

Every pair used fewer bytes on reload. Allocation on the first load stayed the same
for both text and files. Timings varied in both directions across runs.
The first ISO text load was 5.4% slower at the median in the full sequence. Running
just the ISO case in eight more pairs gave a 4.4% higher median, with four pairs
faster and four slower. These measurements establish no consistent speedup.

### Resolving source paths

The loader uses the original file name for diagnostics, relative includes and
imports. It also resolves the spelling and symbolic links to identify the file
for cycle checks, module lookup and clause replacement. Each load now shares
that identity across these operations. When the loader validates a replacement,
it keeps the identity with the dependency text it read. A later independent
request resolves the path again, so it can observe a changed symbolic link.

In a separate instrumented run, reloading the pricing rules called
`SourcePath.Canonical` once, down from 16 calls. Allocations inside that method
fell from 796,032 to 49,752 bytes. Looking up the spelling of directory entries
accounted for 45,904 of the remaining bytes. These figures depend on the directory
layout and the number of entries the filesystem enumerates before finding a match.
Greymere also checks an imported module. Its reload went from 20 calls to three.

Eight paired Release runs of `--measure-consult` compared `b2690d0` with this change
on the same machine and runtime. Each build ran first in four pairs. The table shows
the median of eight process medians, before → after, with a warm filesystem.

| Program | First file load (ms) | Reload (ms) | Allocated bytes per reload |
|---|---:|---:|---:|
| Pricing rules | 4.63 → 0.62 | 7.15 → 0.73 | 1,229,576 → 483,328 |
| Text grammar | 4.24 → 0.74 | 6.40 → 0.81 | 1,233,544 → 595,224 |
| Natural language | 4.08 → 0.88 | 7.05 → 1.23 | 1,815,808 → 1,190,904 |
| Greymere | 13.07 → 3.03 | 12.36 → 6.06 | 4,512,192 → 3,689,312 |
| ISO conformance | 6.74 → 3.10 | 11.86 → 5.52 | 5,095,320 → 4,401,672 |

Every pair recorded less time and fewer allocated bytes for all five programs
across the named text, file and reload operations.

### Scanning directory entries

The loader compares each path component with the name in the directory enumeration
buffer. It reuses the requested string for an exact match and keeps a differently
cased spelling only if the filesystem accepts the requested name. Hidden files
and directories participate in the same lookup.

`SourcePathBenchmarks` resolves a path to `Rules.pl`, `rules.pl` or `absent.pl` in
a temporary directory containing `Rules.pl` and either zero or 1,024 unrelated files.
The exact lookup can stop early, so its cost depends on directory order. The other
two lookups scan the whole directory. Setup and cleanup run outside the measurement.

On 2026-12-17, BenchmarkDotNet compared `94c07ab` with this change on the same
Apple M4 Max running .NET 10.0.16. Both runs used a dedicated `TMPDIR` on a
case-insensitive volume. The lookup walks all parent directories too, so a busy
system temporary directory can obscure the effect of adding files.

| Lookup | Unrelated files | Allocated KiB before → after | Mean µs before → after |
|---|---:|---:|---:|
| Exact | 0 | 77.09 → 6.72 | 431.5 → 390.2 |
| Exact | 1,024 | 195.72 → 6.74 | 589.2 → 512.0 |
| Other case | 0 | 77.98 → 7.00 | 429.2 → 393.7 |
| Other case | 1,024 | 380.42 → 7.00 | 845.8 → 681.7 |
| Missing | 0 | 78.79 → 7.55 | 443.3 → 395.8 |
| Missing | 1,024 | 381.23 → 7.55 | 858.2 → 694.2 |

The pricing rules probe measured 1,152 bytes for directory scans, down from
45,904. Resolving the complete path took 5,000 bytes, down from 49,752.
In eight paired Release runs of `--measure-consult`, each build ran first in
four pairs. Median allocated bytes fell by 2.3–34.0% on first file loads and
1.1–9.3% on reloads across the five programs. Timings varied. The pricing file's
median first load improved from 495 to 474 µs, while the ISO corpus reload rose
from 4.78 to 4.82 ms.

### Reading large programs and compiling clause heads

`LargeSourceBenchmarks.Read` parses in-memory text using an existing operator table
and flags. `Compile` loads the parsed clauses into a fresh bytecode program. The
benchmarks cover the ISO conformance file, 2,000 facts with distinct names, 1,536
repetitions of one fact and a fact containing a list of 20,000 atoms.

The lexer shares one fixed table of single ASCII characters. On inputs of at least
1,024 UTF-16 code units it can also reuse strings of 2–64 code units within that
read. The table holds 64 pairs. Each lookup checks the full spelling before reuse,
so collisions can evict a string without changing the token. The lexer still
records a separate position, kind and quoting information for each occurrence.
Escapes and character conversions that change the text follow the decoding path.

The compiler matches nested head structures breadth-first. It now removes each
structure from a queue before adding its children and reads arguments by index.
Queue capacity therefore depends on how many structures are waiting at once.
Sibling clauses reuse that capacity.

An instrumented build compared named ISO text reloads with `db97533`. Across both
validation and publication, producing token strings fell from 463,680 to 85,824
allocated bytes. Walking heads and their structure arguments fell from 290,912
to 512 bytes, counting variable lookup, constants and bytecode buffer growth
separately. Growing the bytecode buffer still allocated 778,384 bytes.

On 2026-12-17, the same benchmark harness ran against uninstrumented Release
builds of `db97533` and the candidate on an Apple M4 Max running macOS Arm64
and .NET 10.0.16 with tiered compilation disabled. BenchmarkDotNet reported
the following allocations per operation.

| Input | Read before (KiB) | Read after (KiB) | Compile before (KiB) | Compile after (KiB) |
| --- | ---: | ---: | ---: | ---: |
| ISO conformance | 840.86 | 656.37 | 928.14 | 786.66 |
| Distinct names | 1,235.62 | 1,189.77 | 4,524.40 | 4,477.37 |
| Repeated fact | 932.88 | 694.04 | 1,119.64 | 1,071.67 |
| List of 20,000 atoms | 3,282.92 | 2,814.13 | 3,891.57 | 2,086.69 |

For end-to-end file loads, eight pairs of `--measure-consult` runs alternated
which build went first. ISO allocations fell in every pair. The median first
load fell from 2,062,328 to 1,728,400 bytes (16.2%) and the median reload from
4,353,304 to 3,685,448 bytes (15.3%). Greymere reloads fell from 3,560,504
to 3,400,680 bytes (4.5%).

Elapsed times varied. Median ISO reload time rose from 4.81 to 4.85 ms and
the text grammar reload rose from 0.668 to 0.704 ms. In the isolated benchmarks,
mean compilation time fell from 2.45 to 1.56 ms for the long list and rose
from 2.15 to 2.28 ms for distinct names. These short runs support a reduction
in allocations without establishing a general speedup.

### Bytecode buffers at startup and during reload

The bundled libraries occupy 27,059 words in either language mode. A new
`PrologEngine` now reserves 32,768 words immediately, the same capacity it
previously reached after five resizes. A standalone `BytecodeProgram` still
starts with 1,024 words.

Replacement validation rents an initial array from `ArrayPool<int>.Shared`.
It requests one word per three UTF-16 code units in the parent source, with
a minimum of 512 and a maximum of 32,768 words. This estimate only determines
the initial size. Includes and dense clauses can grow into a private array
using the ordinary capacity checks. The validator returns the original array
cleared on success, rejection or exception, before the live engine publishes
any code. The pool can retain that memory for reuse.

On 2026-12-17, eight alternating pairs compared the preceding reader and
compiler changes with the same build plus the buffer changes on an Apple
M4 Max, macOS Arm64, .NET 10.0.16, Release, tiered compilation disabled.
The table gives medians of process medians in allocated bytes. Construction
uses `--measure-startup Engine 1 12 32`. The `--measure-consult` reloads
exclude construction and the initial file load.

| Warm operation | Before | After | Savings |
| --- | ---: | ---: | ---: |
| Engine construction | 3,436,624 | 3,309,528 | 3.7% |
| Pricing rules reload | 435,456 | 431,336 | 0.9% |
| Text grammar reload | 543,416 | 539,296 | 0.8% |
| Natural language reload | 1,111,808 | 1,083,064 | 2.6% |
| Greymere reload | 3,400,680 | 3,273,584 | 3.7% |
| ISO conformance reload | 3,685,448 | 3,427,256 | 7.0% |

All five reloads allocated less in every pair. In a separate fresh process,
the first ISO reload fell from 3,685,568 to 3,559,696 bytes. The first text
grammar reload cost 1,224 extra bytes. The first natural language file load
in the paired runs also cost 224 extra bytes. Timing varied across runs.
Median ISO reload time moved from 5.11 to 5.13 ms and Greymere from 4.71
to 4.93 ms.

At this point the live ISO program grew from 46,773 to 66,463 words on the
first reload. Doubling its private array from 65,536 to 131,072 words
allocated 524,312 bytes. Later identical reloads stayed at 66,463 words.

### Reusing indexed clauses from the first load

The initial load of a named source emits indexed clause bodies consecutively.
The loader records the end of the last body alongside the index. On a reload
cache miss, the compiler can now compare the newly emitted body with the one
at the same position in the original definition of that predicate in that
file. Reuse requires equal lengths, matching instructions, constant values
and relative branch targets. The compiler discards only the unpublished copy.
It can also reuse the original index when all addresses and keys match in
order. A saved entry or suspended call keeps its original alternatives.

This comparison works on compiled code. An unchanged fact that compiles to
a shorter sequence on reload still needs new code. Later tables can contain
repeated or reordered addresses, so they use the existing reload cache.

In both Modern and StrictIso, a separate check loaded predicates with 32,
512 and 3,072 clauses of the form `probe(N,X) :- (fail ; X = V).` with
distinct integer keys. The first replacement changed none, half or all of the values.
With 3,072 clauses the previous build added 86,018 words in all three cases.
The new build added 0, 43,010 and 86,018 words respectively. Every key
returned the expected value through the saved and current entries. Replaying
the replacement added no words in either build.

On 2026-12-17, eight alternating pairs of `--measure-consult` compared the
preceding buffer changes with the same build plus initial clause reuse.
Both ran in Release on an Apple M4 Max, macOS Arm64 and .NET 10.0.16 with
tiered compilation disabled. Values are medians of process medians in bytes.

| File | Extra bytes on first load | Reload before | Reload after |
| --- | ---: | ---: | ---: |
| Pricing rules | 32 | 431,336 | 431,072 |
| Text grammar | 32 | 539,296 | 536,016 |
| Natural language | 88 | 1,083,064 | 820,024 |
| Greymere | 336 | 3,273,584 | 3,264,024 |
| ISO conformance | 64 | 3,427,256 | 2,882,584 |

Recording the original code boundaries costs a little memory on first load.
All five reloads allocated less in every pair. The largest savings came from
avoiding a resize. The natural language example stayed below 32,768 words
and ISO stayed below 65,536. In both language modes, ISO grew from 46,773
to 47,633 words on the first reload and stayed there on the second. All
604 cases passed after both reloads in each mode.

Timing was noisy. The median ISO reload rose from 7.89 to 9.21 ms in the
five-file benchmark. A follow-up measured ISO alone in 20 alternating pairs
of fresh processes, with six warmups and 31 timed reloads per process.
The median fell from 5.08 to 4.90 ms and 12 pairs were faster. The two
comparisons agree on allocation savings. Neither establishes a reliable
change in speed.

### Parsing once during a replacement

The private validator starts with the live engine's operators, character
conversions and flags. After a successful check, the loader can pass the
parsed clauses and their source locations to the live compiler. Reuse lasts
for one replacement. A later consult reads the source again with the reader
settings then in force. The live compiler still resolves calls, emits code
and handles directives in source order.

ISO module text and `include/1` still go through the live reader so that it
records module state and included files. Source mapping and generated
directive observation also keep the full read. Even when syntax is reused,
the reader closes its scope so suspended operator and character conversion
enumerations end as they would after a fresh read.

An instrumented Release build measured current-thread allocations inside
`ReadProgramWithIncludes`. Reloading the ISO corpus used 744,136 bytes
for each of two reads. Reusing the validation result eliminated the second
read. The loader also stopped building a location dictionary for top-level
clauses whose file and depth it already knows. That brought the remaining
read to 682,520 bytes. Nested sources still record their locations for
relative paths and dependency depth checks.

On 2026-12-18, eight alternating pairs of `--measure-consult` compared
`5426806` with these changes on an Apple M4 Max running macOS Arm64 and
.NET 10.0.16. Both Release builds had tiered compilation disabled. Each
number is the median of the process medians in allocated bytes.

| File | First load before | First load after | Reload before | Reload after |
| --- | ---: | ---: | ---: | ---: |
| Pricing rules | 85,512 | 84,312 | 431,072 | 415,248 |
| Text grammar | 129,040 | 126,680 | 536,016 | 506,264 |
| Natural language | 279,648 | 273,808 | 820,024 | 736,528 |
| Greymere | 2,222,072 | 2,193,528 | 3,264,024 | 2,831,608 |
| ISO conformance | 1,728,464 | 1,666,776 | 2,882,584 | 2,086,680 |

Allocations fell in every pair for all five files. A separate timing check
used a copy of the ISO file at `5426806` in ten alternating pairs of fresh
processes, each with six warmups and 31 timed reloads. The median fell from
5.11 to 3.66 ms, with a shorter time in all ten pairs. After two reloads
all 604 ISO cases passed in each language mode.

An instrumented ISO reload still made 3,818 scans for quoted text during
normalization. These scans allocated 336,336 bytes and found no string terms
in this workload.

### Scanning for double-quoted text

The normalizer checks a compound for quoted text before it builds any
rewrite frames. In five instrumented reloads, one per file below, at most
five compounds waited on the traversal stack at once. The scan now keeps
eight references in a local buffer. It allocates a stack for extra entries
only when the buffer fills. This preserves the iterative walk for wide and
deep terms without imposing a limit on their size.

The scan itself allocated zero bytes on all five reloads, including the
text grammar and natural language examples where it found quoted text.
Converting that text still allocates the requested representation.

Eight alternating pairs of `--measure-consult` on 2026-12-18 compared the
previous parser change with and without the local buffer. Both Release
builds used the same machine and settings as above. The ISO fixture now
includes longer case identifiers (Git blob `a877eda`), so both sides were
measured again. The table shows median allocated bytes per operation.

| File | First load before | First load after | Reload before | Reload after |
| --- | ---: | ---: | ---: | ---: |
| Pricing rules | 84,312 | 80,488 | 415,248 | 407,152 |
| Text grammar | 126,680 | 120,960 | 506,264 | 494,824 |
| Natural language | 273,808 | 255,768 | 736,528 | 700,448 |
| Greymere | 2,193,528 | 2,089,336 | 2,831,608 | 2,649,272 |
| ISO conformance | 1,699,336 | 1,530,944 | 2,120,544 | 1,784,208 |

Allocations fell in every pair. A separate timing run on a copy of the ISO
fixture used ten alternating process pairs with six warmups and 31 timed
reloads per process. Median reload time fell from 3.35 to 3.21 ms, with a
shorter time in all ten pairs. The compiled bytecode and constants matched
across all five inputs for first loads and reloads from both text and files.
All 604 ISO cases passed in each mode after two reloads.

### Reusing the compiled head for indexing

The clause compiler returns the normalized head it used to emit matching
instructions. The loader reads the first argument directly from that head
for both static and dynamic clauses. This matters when a host contributes
reader syntax through `ModuleTable.AppendMultifileClauses`. Such clauses
can still contain double-quoted literals when they reach the compiler.
The loader uses the compiler's interpretation of each literal and keeps
the existing wildcard and source-order rules.

On 2026-12-18, an instrumented reload of the same ISO fixture counted
1,246 scans for quoted text in the index builder. All 5,306 compound
visits repeated work done earlier in the load. Reusing the normalized
head removed those scans, bringing total scans from 3,818 to 2,572.
The five files above produced identical bytecode and constants before
and after the change. Reload allocations were unchanged in eight pairs
of `--measure-consult` runs, and timings varied across files.

Two separate Release measurements used the same machine and settings
as above, each with ten alternating process pairs, six warmups and 31
timed operations per process.

| Workload | Median before | Median after | Faster pairs |
| --- | ---: | ---: | ---: |
| ISO file reload | 3.43 ms | 3.27 ms | 9 of 10 |
| Load a host-supplied multifile predicate | 207.35 µs | 150.80 µs | 10 of 10 |

The second probe supplied 128 raw `p/2` facts with a 16-character quoted
first argument under `double_quotes=codes`. It timed `ProgramLoader.Load`
of one more fact, which compiled all 129 clauses. Allocations fell from
1,084,464 to 688,176 bytes because the index builder no longer constructed
a second code list for each literal. Ordinary file loads already convert
quoted text during the first pass.

### Compiling clauses after the first pass

The loader converts each clause using the `double_quotes` setting at its
source position. It now tells the compiler when all the input has passed
through that conversion. This covers ordinary static clauses, dynamic
clauses from source and directives. Runtime compilation and multifile
predicates still check for raw literals. A host can contribute a rule
that bypasses the loader's first pass, and a reload can compile it again
under a different quote mode.

On 2026-12-18, the same ISO reload dropped from 2,572 scans to 1,268.
The compiler avoided 1,262 head scans and 42 body scans, saving 5,640
compound visits. All remaining scans were in the loader's first pass.
Median reload allocations stayed unchanged for all five files above
across eight pairs of `--measure-consult` runs.

Wider clauses can exceed the scan's eight local slots. A separate probe
passed 256 previously parsed facts to `ProgramLoader.Load`, each argument
of the form `k(N)`. The median of 11 loads after four warmups stayed at
350,096 bytes with eight arguments. With nine or twelve arguments it fell
from 395,152 to 372,624 bytes, saving one overflow stack per fact.

Timing was sensitive to other work on the machine. Ten alternating
process pairs measured a median ISO reload of 4.43 ms before and 4.81 ms
after. Alternating individual reloads instead, with six process pairs and
80 measured reloads per process after ten warmups, gave 3.59 and 3.52 ms.
These results do not establish a consistent change in reload time.

### Sharing quoted-text conversions during replacement

When validation and the live loader share a parse, validation records
only the clauses that changed during normalization. The live loader uses
the original clause for its source location. It reuses the converted
syntax if the quote mode and character settings match at that point in
the file. An unchanged clause contained no quoted literals and needs no
second scan. The loader still processes directives in order.

The saved conversions belong to one parse. A failed validation discards
them. Includes, ISO module text, source mapping and generated directive
observation still require a fresh live read with its own source context.

On 2026-12-18, instrumented Release builds compared `7e6fc67` with this
change on the same machine and runtime as above. Reloading the ISO
fixture (Git blob `9d8b69f`) went from 1,268 scans to 634, eliminating
2,843 repeated compound visits. Across eight alternating pairs of
`--measure-consult` runs, median reload allocations fell from 494,824 to
481,080 bytes for text grammar and from 700,448 to 670,624 bytes for
natural language. The ISO fixture contained no quoted literals and its
allocations changed by less than 0.1%.

To isolate the conversion cost, a separate probe reloaded a named text
of 256 indexed facts using `double_quotes=codes`. Each second argument
was either a plain atom or a 16-character quoted literal. These are
median allocated bytes for 11 reloads after four warmups.

| Quoted arguments | Before | After |
| ---: | ---: | ---: |
| 0 | 635,248 | 635,128 |
| 1 | 641,856 | 638,880 |
| 16 | 1,024,584 | 976,136 |
| 256 | 2,400,720 | 1,636,584 |

Elapsed times varied under load. Alternating whole benchmark processes
gave an ISO reload median of 4.56 ms before and 4.12 ms after. Alternating
160 individual reloads per build gave 6.50 and 6.70 ms. These measurements
show no consistent timing improvement.

### Recording quoted literals while reading source

The reader marks a clause when it consumes a token that produces a
`StringTerm`. This accounts for character conversion and excludes
comments, lookahead and quotes already read as atoms. The mark resets
at the start of every clause, including after a syntax error.

The loader uses the marked clause references to go straight to
conversion under the current reader settings. It leaves unmarked
clauses alone. The same per-parse dictionary holds the conversions
saved during validation. Host and runtime terms without reader
metadata still use the general scan.

On 2026-12-18, instrumented Release builds compared `fd50de2` with
this change on the same machine and runtime as above. Reloading the
ISO fixture (`9d8b69f`) eliminated all 634 quoted-text scans and
2,843 compound visits. Across 160 alternating reloads per build,
the medians were 3.021 and 3.024 ms. This showed no clear speedup.

Across eight alternating pairs of `--measure-consult` runs, the
dictionary added 544 bytes to the first load of text grammar and
240 bytes to natural language. Median reload allocations for both
samples were unchanged. Sources without literals need no dictionary.
In the 256-fact probe above, quoting every second argument increased
first-load allocation from 1,268,640 to 1,297,200 bytes. Reloads
remained at 1,636,584 bytes.

A separate probe reloaded 256 facts whose arguments were all
`k(I)`, with the same integer in every argument of a fact. At
arity eight the old scan fit in its local buffer. At arities nine
and twelve, skipping the scan saved 88 bytes per fact, or 22,528
bytes per reload. These are medians of 11 reloads after four warmups.

### Reusing the reader's temporary storage for depth checks

The depth check keeps four pending terms and their depths locally.
Wider branches use the reader's existing block stack. The first
overflow block holds 80 entries and stays with the thread after its
references are cleared. Larger blocks return to the array pool.
Traversal order and the 512-level limit are unchanged.

On 2026-12-18, Release builds compared `6a56f30` with the updated
syntax assembly on an Apple M4 Max running macOS Arm64, .NET SDK
10.0.405 and runtime 10.0.16 with tiered compilation disabled.
Instrumentation around `ValidateDepth` measured 76,232 bytes before
and zero after for the 634 checks in an ISO fixture reload (`9d8b69f`).
Reading the fixture from memory with the same operator table and flags
went from 681,896 to 605,664 bytes per read (median of 11 reads after
four warmups).

The tradeoff is the first allocation on a thread. For a term with five
`g(a)` arguments, the depth check on a fresh worker thread went from
272 to 1,336 bytes on the first read and from 272 to zero on the
second. With 2,048 such arguments, the second read went from 65,744
to 88 bytes.

Across six alternating pairs of uninstrumented `--measure-consult`
runs, median ISO reload allocation fell from 1,885,264 to 1,808,984
bytes (4.0%). All five fixtures allocated less on reload. Alternating
160 individual ISO reloads per build gave median times of 3.29 and
3.26 ms. The timing difference was too small to establish a speedup.

### Reading three-argument compounds

This version kept the first three arguments in local variables. When
the closing parenthesis followed, it created an array of exactly the
required length. A fourth argument started a growable list.

On 2026-12-18, the same Release setup as above compared the reader
with reusable depth storage (`TermReader.cs` blob `be08850`) against
this change. Only the syntax assembly changed. The ISO fixture has
800 three-argument compounds. Instrumentation measured 70,400 bytes
for their argument storage before and 38,400 after. Storage for the
other arities was unchanged.

These are median bytes allocated per in-memory read of the
`LargeSourceBenchmarks` inputs over 11 reads after four warmups.

| Input | Before | After |
| --- | ---: | ---: |
| ISO conformance | 605,664 | 573,664 |
| 2,000 distinct facts | 978,328 | 898,328 |
| 1,536 repeated facts | 526,224 | 464,784 |
| List of 20,000 atoms | 2,881,392 | 2,881,392 |

Across six alternating pairs of `--measure-consult` runs, median
ISO reload allocation fell from 1,808,984 to 1,776,984 bytes.
Reload times varied with the measurement order. Whole processes
gave medians of 3.12 and 2.97 ms, while alternating 160 individual
reloads per build gave 2.96 and 3.04 ms. These measurements do
not establish a speedup.

### Reusing colliding token spellings

The lexer keeps the two most recently used spellings in each of 64
buckets. It checks the newest first. A match in the second slot moves
that spelling to the front. A miss replaces the older spelling. The
table still holds at most 128 strings and belongs to a single read.

On 2026-12-18, the same Release setup as above compared the original
lexer (`Lexer.cs` blob `3814fdc`, `TermReader.cs` blob `0bb4bd1`) with
this change. A probe counted a duplicate each time a cache miss created
a string already seen in the same read. Of 49 tracked Prolog files, 29
used the table. All 29 created fewer duplicates. Across those files the
count fell from 1,273 to 582 and duplicate allocations fell from 51,584
to 23,440 bytes.

| Input | Duplicate strings before → after | Bytes per read before → after |
| --- | ---: | ---: |
| ISO conformance | 437 → 241 | 573,664 → 565,792 |
| Greymere adventure | 340 → 209 | 333,168 → 327,912 |

The last column measures the entire in-memory read without instrumentation.
Four process pairs alternated the builds for 30 batches each after six
warmups. Each batch read the input four times. Median time per read rose
from 1.164 to 1.169 ms for ISO and from 0.553 to 0.555 ms for Greymere.
The second lookup can cost time even when it saves no allocations.
Reading 2,000 distinct facts took 1.607 and 1.633 ms, with 898,328
bytes allocated in both builds.

Across six alternating pairs of `--measure-consult` runs, median ISO
reload allocation fell from 1,776,984 to 1,769,112 bytes. Alternating
160 individual reloads per build gave median times of 3.02 and 3.15 ms.

### Collecting source clauses

The reader collects clauses in the same kind of temporary blocks it
uses for list elements. A nested read borrows separate storage while
the outer read holds a block. At the end of the read, the reader copies
the blocks into one array in source order. The result owns that array
and keeps the original clause references, including those from includes.
The array size depends on the number of clauses that survived parsing.

On 2026-12-18, the same Release setup as above compared the reader
after the lexer change (`TermReader.cs` blob `0bb4bd1`, `Lexer.cs`
blob `aacc54e`) with this change. The original list grew nine times
while reading the 634-clause ISO fixture. Its backing arrays allocated
16,568 bytes, including 8,352 bytes in discarded arrays. The final
clause array now occupies 5,096 bytes.

These are bytes allocated for the entire in-memory read. Each input
ran in a fresh process after eight single-fact reads. Warm figures are
medians of 11 reads after four warmups with that input.

| Input | First read before → after | Warm read before → after |
| --- | ---: | ---: |
| 5 facts | 1,608 → 2,192 | 1,608 → 1,496 |
| 84 facts | 18,160 → 17,360 | 18,160 → 16,664 |
| ISO conformance | 571,280 → 573,160 | 565,792 → 554,376 |
| 20,000 facts | 4,205,136 → 4,010,840 | 4,205,136 → 3,841,144 |
| One clause with a 20,000-element list | 3,051,088 → 3,051,032 | 2,881,392 → 2,881,336 |

Allocating the first temporary blocks can cost more on the first read.
Across six alternating pairs of `--measure-consult` runs, median ISO
reload allocation fell from 1,769,112 to 1,757,680 bytes. Median time
rose from 2.87 to 2.92 ms in those runs and fell from 4.03 to 3.59 ms
when alternating 160 individual reloads per build. The timing results
do not establish a consistent speedup.

### First read of a source program

Each source read now reserves 32 clause references locally, up from
four. That adds 224 bytes of reference storage per active source on
a 64-bit host. Nested lists and operator chains still reserve four
entries each. After the local and reusable buffers fill, the reader
requests 256 entries, then two blocks of 512 as needed, then blocks
of 1,024. This avoids renting a full 1,024 entries for a program that
needs only the first half.

On 2026-12-18, the fresh-process probe above compared `TermReader.cs`
blob `571c864` to this change with the same Release settings. These
are managed bytes allocated per read.

| Input | First read before → after | Warm read before → after |
| --- | ---: | ---: |
| 5 facts | 2,192 → 1,496 | 1,496 → 1,496 |
| 32 facts | 7,376 → 6,680 | 6,680 → 6,680 |
| 33 facts | 7,568 → 7,568 | 6,872 → 6,872 |
| 85 facts | 20,960 → 17,552 | 16,944 → 16,856 |
| ISO conformance | 573,160 → 569,064 | 554,376 → 554,376 |
| 3,072 facts | 620,472 → 621,912 | 590,448 → 590,536 |
| 20,000 facts | 4,010,840 → 4,012,192 | 3,841,144 → 3,841,144 |

Larger programs can pay for an extra block and for growing the stack
that tracks full blocks. At 3,072 facts the number of full blocks rose
from four to five, increasing the stack allocation from 88 to 176 bytes.
Reading one clause with a 20,000-element list used the same number
of bytes in both builds.

Across four alternating pairs of `--measure-startup Engine 1 4 11`
runs, first engine construction allocated 3,195,192 bytes, down from
3,199,288. The median for warmed construction stayed at 2,959,296
bytes. Median ISO reload time went from 3.19 to 3.16 ms across six
alternating pairs of `--measure-consult` runs and from 3.22 to 3.07 ms
across 160 alternating reloads per build. Reload allocation stayed
at 1,757,680 bytes.

### Reusing the stack of full buffers

The reader now starts the stack with eight slots when it first needs
to track a full buffer. Each thread can reuse one empty stack per item
type. The reader takes it out of the cache while in use, so a nested
read gets its own stack. On disposal the reader releases all buffers
and caches the empty stack only if its capacity is at most 32 slots.
This keeps the size of recursive parser frames unchanged.

On 2026-12-18, the same fresh-process probe compared `TermReader.cs`
blob `d559f86` with this change. These figures cover the entire read
in managed bytes.

| Input | First read before → after | Warm read before → after |
| --- | ---: | ---: |
| 32 facts | 6,680 → 6,680 | 6,680 → 6,680 |
| 113 facts | 26,336 → 26,352 | 22,320 → 22,232 |
| ISO conformance | 569,064 → 569,112 | 554,376 → 554,288 |
| 3,072 facts | 621,912 → 621,840 | 590,536 → 590,360 |
| 20,000 facts | 4,012,192 → 4,012,120 | 3,841,144 → 3,840,536 |

In a separate probe, tracking five full buffers at 3,072 facts went
from 176 bytes to zero on warm reads. At 31,088 facts all 32 slots
were in use. The next fact forced growth beyond the cache limit, so
repeated reads of 31,089 facts still allocated 1,088 bytes for the stack.

Median ISO reload allocation fell from 1,757,680 to 1,757,592 bytes.
Median reload time went from 3.10 to 3.11 ms across six alternating
pairs of `--measure-consult` runs and from 3.08 to 3.06 ms across
160 alternating reloads per build. The measurements show no consistent
speedup.

### Reading four or more arguments

The reader keeps the first three arguments that precede commas in
local variables. It places the last argument directly into the result
for compounds with up to four arguments. A comma after the
fourth argument starts an eight-slot list, avoiding the immediate
resize that a four-slot list would require.

On 2026-12-18, `--measure-reader-chains` compared `TermReader.cs`
blob `042bc0d` with this change under the same Release settings.
Only the syntax assembly differed between runs. The table shows
warmed managed bytes per read of `f(a,...,a)`.

| Arguments | Before | After |
| ---: | ---: | ---: |
| 3 | 776 | 776 |
| 4 | 856 | 824 |
| 5 | 984 | 928 |
| 8 | 1,104 | 1,048 |
| 9 | 1,296 | 1,240 |
| 20,000 | 1,325,232 | 1,325,176 |

The ISO source contains 21 four-argument compounds and 13 larger
ones in functional notation. Reading it from memory saved 1,400
bytes, from 554,288 to 552,888 on warm reads. Median reload allocation
fell by the same amount, from 1,757,592 to 1,756,192 bytes.

Median ISO reload time rose from 3.35 to 3.54 ms across six pairs of
`--measure-consult` runs and from 3.27 to 3.70 ms across 160 alternating
reloads per build. A repeat with alternating process launch order
gave 3.16 to 3.14 ms across 192 reloads per build. These runs show
no consistent change in reload speed.

### Reading and copying two arguments

The reader now uses the same read-only pair for `f(a,b)`, binary
operators and list cells. The pair implements `ICollection<SyntaxTerm>`
so `List.AddRange` and `ToArray` can copy both references without
allocating an enumerator. This matters when the compiler scans branches
for variables. With the pair alone, reloading Greymere allocated 2,840
bytes more than the baseline. With bulk copying it allocated 7,800
bytes less.

On 2026-12-18, the same Release setup compared `TermReader.cs` blob
`ee0bb80` with this change. In `--measure-reader-chains`, a warm read
of `f(a,a)` fell from 728 to 720 bytes. The other 47 cases were
unchanged. The ISO source has 552 two-argument compounds in functional
notation, saving 4,416 bytes per read.

| Workload | Managed bytes before | Managed bytes after |
| --- | ---: | ---: |
| Read 3,072 copies of `p(a,a).` | 737,816 | 713,240 |
| Read the ISO source from memory | 552,888 | 548,472 |
| Reload the ISO file | 1,756,192 | 1,750,256 |
| Reload Greymere | 2,596,304 | 2,588,504 |

A separate probe used the same pair 10,000 times through its
`IReadOnlyList<SyntaxTerm>` interface. Indexing and `AddRange` into
a preallocated list allocated zero bytes in both builds. `ToArray`
used 40 bytes per copy in both. A `foreach` rose from 32 to 40 bytes
and `Select(t => t.Span.Start).Sum()` rose from 48 to 96 bytes.
The checks for conflicting meta-predicate declarations and shared
variables in clause heads now read arguments by index.

Median ISO reload time rose from 3.18 to 3.37 ms across six pairs of
`--measure-consult` runs and fell from 3.66 to 3.12 ms across 160
alternating reloads per build. With alternating process launch order,
192 reloads per build gave 3.25 ms for both. The measurements show no
consistent speedup.

### Reading one argument

The reader now uses the same single-element collection for `f(a)`
as for prefix operators and braces. The `[argument]` expression targets
`IReadOnlyList<SyntaxTerm>`. The compiler can store the reference
directly, and callers can no longer replace the operand by casting
the collection to an array.

On 2026-12-18, the same Release setup compared `TermReader.cs` blob
`262eccd` with this change. A warm read of `f(a)` in
`--measure-reader-chains` fell from 680 to 672 bytes. The other
47 cases were unchanged. The ISO source contains 643 one-argument
compounds in functional notation, saving 5,144 bytes per read.

| Workload | Managed bytes before | Managed bytes after |
| --- | ---: | ---: |
| Read 3,072 copies of `p(a).` | 590,360 | 565,784 |
| Read the ISO source from memory | 548,472 | 543,328 |
| Reload the ISO file | 1,750,256 | 1,745,112 |
| Reload Greymere | 2,588,504 | 2,584,240 |

In the 10,000-use probe above, indexing and `AddRange` into a
preallocated list still allocated zero bytes. Both `foreach` and
`ToArray` stayed at 32 bytes per use. The LINQ expression
`Select(t => t.Span.Start).Sum()` rose from 48 to 88 bytes.

Median ISO reload time rounded to 3.14 ms in both builds across
six alternating pairs of `--measure-consult` runs. In a separate
sequence that reloaded the four samples before the ISO file, the
median for 160 ISO reloads per build rose from 2.93 to 3.36 ms.
Varying the workload and process launch order gave 3.26 and 3.24 ms
across 192 reloads per build.

Repeating the five-file sequence with `GC.CollectionCount(0)` showed
that collection timing shifted. Both builds recorded 164 generation-zero
collections over 160 cycles of engine construction, first ISO load and
reload. The number of reloads that included a collection rose from
30 to 100. Median time for the whole cycle went from 9.46 to 9.65 ms.
These results show an allocation saving and a workload-dependent
reload cost.

### Collection timing during file reloads

`--measure-reload-gc` runs the five files from `--measure-consult` in
order. For each file and engine mode it performs eight warmups, then
writes one CSV row for each of 40 measured reloads. In `fresh` mode the cycle
includes engine construction, the first load and the reload. In
`reused` mode one engine per file is loaded once before warmup, so
each cycle covers a single reload. Disposal and CSV output are outside
the measurements. No collection is forced.

The `construct_`, `first_load_` and `reload_` columns split a fresh
cycle into engine construction, first file load and reload. The first
two groups are zero in reused mode. Each `_us` column gives elapsed
microseconds and each `_bytes` column counts managed allocations on
the calling thread.
The `gen0` and `gen2` columns report changes in process-wide
`GC.CollectionCount` during each interval. A generation-two collection
also collects generation zero, so the counts overlap. Compare both
intervals to distinguish fewer collections from a shift into setup.

Reading the ISO file with `File.ReadAllText` alone allocated about
231 KB, including a decoded string of about 110 KB. The loader now
rents a character buffer for seekable files with a reported length
from one byte through 1 MiB. It uses the byte length as a size hint,
reads through the end of the file and clears the buffer on return.
Other files use `StreamReader.ReadToEnd`. Renting a buffer can cost
more on first use, and the pool may retain the cleared array.

Each engine keeps one weak reference to a decoded string of at least
32,768 UTF-16 code units. If the string survives, an exact comparison
with the newly decoded characters can avoid another large allocation.
This works even when timestamps are unreliable. The loader still
checks the source, resolves dependencies and runs directives on reload.

On 2026-12-18, four alternating pairs of Release runs compared
`PrologEngine.cs` blob `a77e867` with this change on macOS Arm64,
.NET 10.0.16, with tiered compilation disabled. Each row covers 160 ISO
reloads per build. Bytes are medians, and collection counts are totals.

| Engine | Reload bytes before → after | Reload Gen 0 | Reload Gen 2 | Cycle Gen 0 | Cycle Gen 2 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Fresh | 1,745,112 → 1,522,024 | 79 → 25 | 44 → 0 | 164 → 144 | 80 → 64 |
| Reused | 1,664,552 → 1,441,464 | 34 → 27 | 6 → 1 | 34 → 27 | 6 → 1 |

The 95th percentile of ISO reload time fell from 13.27 to 10.53 ms
with fresh engines and rose from 8.19 to 9.63 ms with reused engines.
Other builds were running on the host.

After the integration builds finished, four more alternating pairs
again saved about 223 KB per ISO reload at the median. Generation-two
collections during reload fell from 80 to zero on fresh engines and
from six to two on reused engines. Across the full fresh-engine cycle
the count again fell from 80 to 64. The 95th percentile rose from
4.57 to 4.73 ms on fresh engines and from 3.60 to 3.77 ms on reused
engines. The allocation savings were repeatable, and the measurements
show no consistent latency improvement.

### Initial machine buffers

The build measured here reduced the initial heap from 65,536 to 8,192
cells, the environment stack from 16,384 to 8,192 cells and the choice-point
stack from 1,024 to 512 entries. Each array then fit below the default
large object heap threshold. The heap grew to 65,536 entries on first
overflow, subject to the requested size and configured limits. Both
stacks doubled when full. Replacement validation kept its smaller
starting buffers. Later changes deferred allocation of visit marks
and both stacks until first use.

Four alternating pairs of Release runs on 2026-12-18 compared `b81aa5f`
with the smaller buffers on macOS Arm64, .NET 10.0.16, with tiered
compilation disabled. Both builds used the same measurement code.
Across 128 warm constructions per build (`--measure-startup Engine 1 12 32`),
median allocation fell from 2,903,264 to 2,100,448 bytes (27.7%).
Generation-two collections fell from 43 to four.

In `--measure-reload-gc`, 160 fresh ISO cycles per build gave these
generation-two collection counts. Each collection is counted in the
phase where it occurred, even if earlier allocations contributed.

| Build | Construction | First load | Reload | Full cycle |
| --- | ---: | ---: | ---: | ---: |
| Before | 30 | 32 | 1 | 63 |
| Smaller buffers | 12 | 12 | 0 | 24 |

Median reload allocation held at 1,522,024 bytes. Other builds were
running on the host. Median cycle time went from 13.01 to 13.20 ms,
and the 95th percentile from 34.67 to 53.92 ms.

Four more alternating pairs after the integration tests finished gave
the same median construction allocations. Full-cycle generation-two
collections fell from 64 to 24. Median cycle time rose from 13.68 to
14.48 ms and the 95th percentile from 41.78 to 43.77 ms. Other host
workloads were still active. Neither comparison showed a latency gain.

Large queries pay for resizing once. A separate probe ran the growth
test in `ChoicePointProtectionTests` twice per engine in each language
mode. It kept 2,200 alternatives live while building a term 5,000 links
deep. Over 15 fresh engines per mode after three warmups, the median
allocation for construction, loading and the first query increased by
213,088 bytes. The second query allocated the same 3,807,176 bytes on
both builds. Both runs returned the two expected answers in order.

### Parsing the bundled libraries once

A probe separated reading the bundled Prolog clauses from compiling
them into each engine. Over 32 warm constructions in each language
mode, the four bootstrap clauses took 5,184 bytes to read and 26,448
bytes to compile at the median. The 689 standard library clauses took
774,776 bytes to read and 774,088 bytes to compile.

The engine now keeps one set of parsed clauses for the two fixed
sources. The first engine initializes them with the default Modern
reader. Host overrides, user files and compiled program state stay
local to each engine. In a separate lifetime probe, the live managed
heap after a compacting collection grew by 740,560 bytes, measured
as heap size minus fragmentation. The difference stayed constant as
more engines were created and disposed. Weak references confirmed
that the engines themselves were collectible.

On 2026-12-18, eight alternating pairs of Release runs compared
`b81aa5f` plus the smaller machine buffers (`Machine.cs` blob
`a6572af`) with that baseline plus shared library syntax on macOS
Arm64, .NET 10.0.16. Each process ran `--measure-startup Engine 1 12 32`
with tiered compilation disabled. Every engine emitted 27,059 words.

| Construction | Samples per build | Median bytes before → after | Median ms before → after |
| --- | ---: | ---: | ---: |
| First in process | 8 | 2,336,464 → 2,357,928 | 724.29 → 768.01 |
| Warm | 256 | 2,100,448 → 1,320,488 | 7.97 → 3.94 |

Warm allocations fell by 37.1%. Across those samples, generation-zero
collections fell from 64 to 48 and generation-two collections stayed
at eight. Other builds were active on the host. Warm median time fell
in every pair, while first-use timing included JIT work and varied
too much to draw a conclusion.

Four alternating pairs of `--measure-reload-gc` runs covered 160 fresh
ISO cycles per build. Generation-zero collections fell from 100 to
72. Both builds recorded 12 generation-two collections in construction,
12 during the first file load and none during reload. Median allocation
for the first load and reload stayed at 1,318,272 and 1,522,024 bytes.

### Compiling the bundled libraries

After parsing, the standard library's 689 clauses define 300 predicates.
In a probe of `3bfe3ea`, emitting bytecode allocated 326,792 of the
774,088 bytes spent compiling the library. Resolving and grouping
clauses accounted for another 210,432 bytes.

Ordinary static predicates in one source unit now reuse a clause
compiler. Each clause starts with empty variable slots and a fresh cut
scope. If the variable dictionary or the queue for nested head terms
grows to hold more than 256 entries, the next predicate gets a fresh
compiler. This avoids repeatedly clearing a large dictionary for
subsequent predicates. Reloads with private constant pools and
multifile contributions that can contain raw syntax keep separate
compilers.

The loader also records the first unpublished clause of each predicate
instead of building a second list of resolved clauses. At a directive,
static definitions use the whole list. Dynamic and multifile predicates
only add the new clauses. ISO module bodies still retain original goals
for `clause/2` and `retract/1`.

On 2026-12-19, a Release probe on macOS Arm64, .NET 10.0.16, measured
32 warm compilations per language mode after five warmups. The table
shows median bytes allocated on the calling thread, excluding parsing.
Both modes gave the same results.

| Library | Before | Compiler reuse alone | Both changes |
| --- | ---: | ---: | ---: |
| Bootstrap | 26,448 | 25,584 | 24,680 |
| Standard | 774,088 | 613,096 | 550,312 |

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs
compared the same baseline with both changes, with tiered compilation
disabled. Across 256 warm constructions per build, median allocation
fell from 1,320,496 to 1,094,952 bytes (17.1%). Generation-zero
collections fell from 48 to 32. Both builds recorded eight generation-two
collections. Median time fell from 3.84 to 3.65 ms, with a lower median
in five of eight pairs. Other builds were active on the host. The timing
results are inconclusive. Every engine emitted 27,059 words.

Four alternating pairs of `--measure-reload-gc` runs covered 160 fresh
ISO cycles per build. Median allocation fell from 1,318,272 to 1,270,808
bytes for the first load and from 1,522,032 to 1,437,032 for the reload.
Generation-zero collections across the full cycles rose from 72 to 76.
Generation-two collections stayed at 24.

### Sizing loader collections and building clause indexes

The loader knows the size of the source unit before collection and the
number of distinct predicate indicators after it. It uses those counts
to reserve space. Each directive visits only the predicates with new
clauses, so even a directive after every clause avoids repeatedly
clearing a dictionary sized for the entire file.

For indexed predicates the compiler writes each successful clause's
address and first-argument key to the same position in two arrays. A
rejected clause takes no position. Only a rejection requires trimming
the arrays. Reloads still copy entries into runtime-owned storage so
older choice points keep their original tables.

A Release probe on 2026-12-19 compared `9bd5a0e` with these changes on
macOS Arm64, .NET 10.0.16, with tiered compilation disabled. The table
breaks down managed bytes allocated on the calling thread during
standard-library compilation, excluding parsing. Both language modes
gave the same totals over 32 measured runs each after five warmups.

| Work | Before | After |
| --- | ---: | ---: |
| Collect source items and register definitions | 154,032 | 127,744 |
| Prepare and group predicates | 191,416 | 159,848 |
| Resolve heads and bodies | 34,096 | 34,096 |
| Build first-argument indexes | 59,576 | 26,688 |
| Other bytecode emission | 106,216 | 106,216 |
| Other loader work | 4,976 | 4,976 |
| **Total** | **550,312** | **459,568** |

Bootstrap compilation fell from 24,680 to 24,000 bytes. Across eight
alternating pairs of `--measure-startup Engine 1 12 32` runs, median
allocation for 256 warm constructions per build fell from 1,094,952
to 1,003,528 bytes (8.3%). Every engine emitted 27,059 words. Both builds
recorded 32 generation-zero and eight generation-two collections.
Median time rose from 3.33 to 3.50 ms. Each build was faster in four
pairs while other builds ran on the host. Timing was inconclusive.

Four alternating pairs of `--measure-reload-gc` runs covered 160 fresh
ISO cycles per build. Median allocation fell from 1,270,808 to 1,247,536
bytes for the first load and from 1,437,032 to 1,398,288 for the reload.
Both builds recorded 76 generation-zero and 24 generation-two collections
across those cycles.

### Reserving space for engine symbols

In both language modes a new engine interns 625 atoms and 569 functors
before it loads user code. Registering the standard library's predicate
names alone allocated 64,352 bytes as the two symbol dictionaries and
their reverse lookup lists grew.

Before registering builtins, the engine now requests space for 768 entries
in each dictionary and 1,024 in each list. On .NET 10 these requests
produce the same capacities the collections previously reached at startup.
The lists keep their normal doubling sequence as a program adds symbols.
An earlier trial with 768 slots in the lists moved the growth thresholds
and cost nearly 1 MB extra at 50,000 added symbols. Standalone symbol
tables, standalone bytecode programs and replacement validators kept
their existing initial sizes in this comparison. The later
[validation measurements](#reserving-symbol-tables-for-replacement-validation)
cover a separate change to the validator.

On 2026-12-19, a Release probe on macOS Arm64, .NET 10.0.16, compared
the loader and index changes above with the same build plus the symbol
reservation. The table shows median managed bytes allocated on the calling
thread over 32 runs per mode after five warmups, excluding parsing.

| Phase | Before | After |
| --- | ---: | ---: |
| Setup including builtins, Modern | 519,136 | 546,464 |
| Setup including builtins, StrictIso | 514,504 | 541,832 |
| Bootstrap compilation, either mode | 24,000 | 11,880 |
| Standard-library compilation, either mode | 459,568 | 387,000 |

With tiered compilation disabled, eight alternating pairs of
`--measure-startup Engine 1 12 32` runs gave 256 warm constructions per
build. Median allocation fell from 1,003,528 to 946,168 bytes (5.7%).
Each engine emitted 27,059 words. Both builds recorded 32 generation-zero
and eight generation-two collections. Median time fell from 4.11 to
4.01 ms, with a lower median in five of eight pairs. Other builds ran
on the host, so the timing is inconclusive.

A separate probe interned up to 65,536 distinct unary functors using
preconstructed names. The cumulative saving including engine construction
was 57,360 bytes at all 24 checkpoints. Both builds assigned identical
atom and functor IDs. Across four alternating pairs of
`--measure-reload-gc` runs, median first-load and reload allocations
for the ISO corpus and Greymere were unchanged.

### Building compound arguments

The clause compiler now emits a flat compound argument without allocating
a traversal stack or a slot array. For nested terms it saves each parent,
the next argument to visit and the start of that parent's child slots.
Only compound children need slots. Each child receives its slot on descent
and is emitted before its parent. This preserves the order of variable
bindings and bytecode instructions.

The compiler reuses the empty stack and slot list only when each has
capacity for at most 256 entries. A deeper or wider term can grow either
buffer as needed. The compiler releases its reference to oversized buffers
when it finishes the argument.

A Release probe on 2026-12-19 compared the symbol reservation above with
the same build plus this change on macOS Arm64, .NET 10.0.16, with tiered
compilation disabled. The table shows median managed bytes allocated on
the calling thread over 32 compilations per mode after five warmups.
Parsing is excluded. Both modes gave the same results.

| Library | Before | After |
| --- | ---: | ---: |
| Bootstrap | 11,880 | 11,888 |
| Standard | 387,000 | 339,040 |

For the standard library, a separate trace counted 48,768 bytes for the
original traversal frames, lists and slot arrays. Allocating and growing
the new buffers used 800 bytes.
The extra reference on each clause compiler costs eight bytes even when
it never needs the buffers. Across eight alternating pairs of
`--measure-startup Engine 1 12 32` runs, median allocation for 256 warm
constructions per build fell from 946,168 to 898,216 bytes (5.1%).
Both builds emitted 27,059 words per engine and recorded 32 generation-zero
and eight generation-two collections. Median time fell from 3.94 to
3.76 ms, with a lower median in five of eight pairs. Other builds ran
on the host, so the timing is inconclusive.

Four alternating pairs of `--measure-reload-gc` runs covered 160 fresh
cycles per workload per build. Median reload allocation fell from
1,398,288 to 1,392,952 bytes for the ISO corpus and from 2,256,304 to
2,207,976 for Greymere.

A separate probe compiled a prebuilt unary term at 14 depths from 1 to
100,000 into a preallocated bytecode buffer. The instruction streams
matched at every depth. At depth 100,000, compilation allocated 5,244,328
bytes, down from 10,098,272.

### Grouping clauses in source order

Of the standard library's 300 predicates, 137 have one clause and 105
have two. Each group now holds its first two clauses directly. The third
clause moves them into a growable array. The group also tracks how many
clauses it has published. A separate trace measured 31,880 bytes for the
groups and their arrays, down from 43,576 bytes for the lists and their
arrays.

The first pass stores head and body pairs together. Each directive records
the number of clauses that precede it. The second pass resolves clauses up
to that position before executing the directive. Consecutive directives
therefore see the same definitions unless a directive changes them.
Static predicates use the whole group. Dynamic and multifile predicates
receive only the new clauses, and the module catalog keeps its own copy
of each multifile contribution. The loader calls `ensure_loaded/1` and
`use_module` handlers directly. This avoids allocating a closure for each
source term, even when the file has no dependencies.

On 2026-12-19, a Release probe on macOS Arm64, .NET 10.0.16, compared
the build with the compound argument changes above to three successive
loader revisions. Tiered compilation was disabled. The table shows median
managed bytes allocated on the calling thread, excluding parsing, over
32 runs per mode after five warmups. Both modes gave the same results.

| Loader revision | Bootstrap | Standard |
| --- | ---: | ---: |
| Before | 11,888 | 339,040 |
| Compact clause groups | 11,384 | 320,144 |
| Separate clause and directive lists | 11,184 | 276,104 |
| Direct dependency calls | 10,936 | 242,976 |

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs gave
256 warm constructions per build. Median allocation fell from 898,216
to 801,200 bytes (10.8%). Generation-zero collections fell from 32 to 16.
Both builds recorded eight generation-two collections and emitted 27,059
words per engine. With other builds running, median time rose from
2.47 to 3.33 ms. The revised loader was faster in two of eight pairs.

After the builds finished, eight more pairs with
`--measure-startup Engine 1 32 128` reproduced the same allocation
figures across 1,024 warm constructions per build. Median time changed
from 1.37 to 1.35 ms, with the revised loader faster in five pairs.
The measurements show a consistent allocation reduction. The timing
difference was too small to establish a speedup.

Across four alternating pairs of `--measure-reload-gc` runs, median reload
allocation for 160 fresh cycles per workload fell from 1,392,952 to
1,246,984 bytes for the ISO corpus and from 2,207,976 to 2,124,824 for
Greymere. Separate probes produced identical bytecode at 11 group sizes
from one to 65,536 clauses and with 32,768 interleaved directives.
All 11 directive-only inputs used less memory. For 4,097 directives the
loader allocated 1,750,272 bytes, down from 1,848,592.

### Module catalog allocation

The catalog used to create an empty clause list for each predicate.
It now creates the list when the module first retains a static clause
for `clause/2`. Replacing a definition leaves the old list available to
suspended queries. A fresh query sees the replacement. When validating
a reload, the loader sizes the copy of each module's predicate and
import dictionaries from the live declarations.

A Release probe on 2026-12-19 compared the clause grouping revision above
with these catalog changes on macOS Arm64, .NET 10.0.16, with tiered
compilation disabled. Registering 300 predicates after four bootstrap
predicates allocated 31,960 bytes, down from 41,560. The 9,600-byte
difference accounts for the entire reduction in standard library
compilation. The table shows median managed bytes on the calling thread
over 32 compilations per mode after five warmups, excluding parsing.
Modern and StrictIso gave the same results.

| Library | Before | After |
| --- | ---: | ---: |
| Bootstrap | 10,936 | 10,808 |
| Standard | 242,976 | 233,376 |

Across eight alternating pairs of `--measure-startup Engine 1 12 32`
runs, median allocation for 256 warm constructions per build fell from
801,200 to 791,472 bytes (1.2%). Both builds emitted 27,059 words per
engine and recorded 16 generation-zero and eight generation-two
collections. Median time changed from 3.28 to 3.03 ms. Individual
process medians ranged from 1.52 to 3.54 ms, so timing was inconclusive.

A separate probe copied two modules with 300 exported predicates in one
and 300 matching imports in the other. Copying their declarations and
reader state allocated 79,736 bytes, down from 120,776. Across four
alternating pairs of `--measure-reload-gc` runs, median reload allocation
for 160 fresh cycles per workload fell from 1,246,984 to 1,220,768
bytes for the ISO corpus and from 2,124,824 to 2,086,096 for Greymere.

### Resolving control chains

The resolver walks the right side of conjunctions, disjunctions and
conditionals in source order. It copies links only when a goal changes.
A later change can require copying earlier links, but the resolver never
resolves those goals a second time. Unchanged tails stay shared with the
input. The walk uses constant temporary space regardless of chain length.

On 2026-12-19, a Release probe on macOS Arm64, .NET 10.0.16, compared
the catalog revision above with the new resolver. Tiered compilation
was disabled. In both Modern and StrictIso, resolving the 508 standard
library rule bodies returned the original syntax. The old resolver
allocated 34,096 bytes across 323 of those bodies. The new one allocated
zero. Median managed bytes on the calling thread over 32 compilations
per mode after five warmups, excluding parsing, were identical in both
modes.

| Library | Before | After |
| --- | ---: | ---: |
| Bootstrap | 10,808 | 10,504 |
| Standard | 233,376 | 199,280 |

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs gave
256 warm constructions per build. Median allocation fell from 791,472
to 757,072 bytes (4.3%). Both builds emitted 27,059 words per engine and
recorded 16 generation-zero and eight generation-two collections.
Median time changed from 3.52 to 3.49 ms. Each build was faster in four
pairs, so timing was inconclusive.

Across four alternating pairs of `--measure-reload-gc` runs, median reload
allocation for 160 fresh cycles per workload fell from 1,220,768 to
1,215,344 bytes for the ISO corpus and from 2,086,096 to 2,045,776 for
Greymere.

A separate probe resolved prebuilt chains of 100,000 control operators.
An unchanged chain went from 4,194,656 bytes to zero. Changing only
the first goal took 448 bytes. Changing only the last required copying
all the links and took 13,600,312 bytes, down from 17,794,984. A further
2,048 generated trees produced matching results and diagnostic order
for direct calls, clause bodies and goals passed as terms.

### Compiling branches and disjunctions

Before emitting a choice point, the compiler assigns slots to named
variables in every branch. It visits arguments from right to left as
before, skipping constants. A local buffer holds 16 pending terms.
Larger walks grow into a managed array that the compiler releases
after the scan.

Each disjunction needs to patch its exit jumps once it knows where
execution should resume. While compiling, the compiler uses each jump's
target operand to record the preceding jump that needs patching. Nested
disjunctions have separate chains. All the jumps receive their final
targets before the compiler finishes the clause.

On 2026-12-19, a Release probe on macOS Arm64, .NET 10.0.16, compared
the resolver revision above with these compiler changes. Tiered compilation
was disabled. The standard library required 108 variable scans and 102
disjunctions. The old lists allocated 22,768 and 7,600 bytes respectively.
The largest scan had 12 pending terms. The new compiler needed no heap
storage for either task on this library.

Median managed bytes allocated on the calling thread over 32 compilations
per mode after five warmups, excluding parsing, were identical for
Modern and StrictIso.

| Library | Before | After |
| --- | ---: | ---: |
| Bootstrap | 10,504 | 10,040 |
| Standard | 199,280 | 168,912 |

Across eight alternating pairs of `--measure-startup Engine 1 12 32`
runs, median allocation for 256 warm constructions per build fell from
757,072 to 726,240 bytes (4.1%). Both builds emitted 27,059 words per
engine and recorded 16 generation-zero and eight generation-two
collections. Median time changed from 3.50 to 3.38 ms. The revised
compiler was faster in six pairs. Other builds ran concurrently, so
timing was inconclusive.

Across four alternating pairs of `--measure-reload-gc` runs, median
reload allocation for 160 fresh cycles per workload fell from 1,215,344
to 1,213,936 bytes for the ISO corpus and from 2,045,776 to 2,017,488
for Greymere.

A separate probe compiled a prebuilt chain of 100,000 `fail` alternatives
followed by `true` with preallocated code storage. Median allocation fell
from 3,146,584 bytes to zero. A chain of 4,096 nested alternatives still
needed a larger variable buffer and used 65,472 bytes, down from 885,376.
The instruction streams matched. The two builds also produced identical
code, constants, clause entry addresses and diagnostics for 2,048
generated clauses per language mode.

### Preparing bundled predicate definitions once

The bootstrap and standard libraries contain ordinary facts and rules.
Their predicate indicators and normalized head/body pairs depend only
on the source. The engine now prepares these collections once, replacing
the cache of complete parsed clauses. Each engine still registers the
definitions in source order, resolves goals and emits its own bytecode.
Ordinary source loading is unchanged. A bundled source with directives
or grammar rules also takes the ordinary path.

On 2026-12-19, a Release probe on macOS Arm64, .NET 10.0.16, compared
the branch compiler revision above with the new loader. Tiered compilation
was disabled. The table shows median managed bytes allocated on the
calling thread over 32 runs per mode after five warmups. Modern and
StrictIso gave the same results. Preparation includes reading the source.
The probe repeated that stage for measurement. In the engine it runs only
on first use.

| Library and stage | Before | After |
| --- | ---: | ---: |
| Bootstrap preparation | 15,768 | 16,416 |
| Bootstrap compilation per engine | 10,040 | 5,016 |
| Standard library preparation | 785,360 | 821,656 |
| Standard library compilation per engine | 168,912 | 128,240 |

The standard library previously allocated 22,232 bytes per engine to
grow the set of 300 predicate indicators. The remaining savings include
reusing the 689 clause pairs and skipping source-file setup for these
embedded definitions.

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs gave
256 warm constructions per build. Median allocation fell from 726,240
to 680,544 bytes (6.3%). Median first construction in each process fell
from 1,763,608 to 1,742,784 bytes. Both builds emitted 27,059 words per
engine. Generation-zero collections rose from 16 to 24 while both builds
recorded eight generation-two collections.

Eight more pairs with `--measure-startup Engine 1 32 128` reproduced
the same warm allocation figures over 1,024 constructions per build.
Both builds recorded 88 generation-zero and 40 generation-two
collections. Median warm time fell from 3.93 to 0.86 ms. The revised
loader was faster in every pair, but concurrent builds limit how far
these timings generalize.

In five fresh processes per build, all 20 disposed engines per process
were collectible. Median live managed memory after collection fell from
1,877,712 to 1,784,304 bytes. Across four alternating pairs of
`--measure-reload-gc` runs, median reload allocation over 160 fresh cycles
per workload stayed at 1,213,936 bytes for the ISO corpus and 2,017,488
for Greymere.

### Reusing bundled clause groups

All four bootstrap predicates and all 300 standard library predicates
occupy contiguous runs in their respective sources. The loader records
the start of each run and the end of the last one during preparation.
Each engine resolves all clauses in source order before emitting the
first predicate. If resolution changes a head or goal, the engine copies
the clause list privately. Otherwise it compiles directly from the
shared clauses. An interleaved predicate or an existing dynamic or
multifile declaration sends the unit through ordinary grouping.

The same Release probe on 2026-12-19 measured median managed bytes on
macOS Arm64, .NET 10.0.16, with tiered compilation disabled. Each mode
had five warmups and 32 measured runs. Modern and StrictIso agreed.

| Library and stage | Before | After |
| --- | ---: | ---: |
| Bootstrap preparation | 16,416 | 16,552 |
| Bootstrap compilation per engine | 5,016 | 4,232 |
| Standard library preparation | 821,656 | 825,968 |
| Standard library compilation per engine | 128,240 | 84,960 |

Preparing the boundaries once allocates an extra 4,448 bytes. Skipping
the grouping tables and clause buffers saves 44,064 bytes per engine.
Eight alternating pairs of `--measure-startup Engine 1 12 32` runs and
eight more with `--measure-startup Engine 1 32 128` both showed a drop
from 680,544 to 636,480 median warm bytes (6.5%). Across the 1,280 warm
constructions per build, each build recorded 112 generation-zero and
48 generation-two collections. Concurrent builds made timings variable.
In the longer run the median fell from 0.62 to 0.59 ms, while the 95th
percentile rose from 2.76 to 5.89 ms. Repeating the longer run after
the integration builds finished reproduced the allocation figures.
Median warm time fell from 545 to 514 µs and the 95th percentile from
841 to 792 µs in that repeat.

Bytecode, constants, atom and functor order and predicate entry points
matched across 216 sequential and parallel engine constructions per
build. All 20 disposed engines in each of five fresh processes per build
were collectible. Four alternating pairs of `--measure-reload-gc` runs
showed unchanged median reload allocation over 160 fresh cycles per
workload, at 1,213,936 bytes for the ISO corpus and 2,017,488 for Greymere.

### Registering builtins by functor ID

The registry stores the functor ID for each builtin. The compiler and
linter use it directly, avoiding a round trip through a `name/arity`
string. Calling `BuiltinRegistry.NameOf` now formats a string on demand.
If atom interning repairs an unpaired surrogate, the registry keeps the
original display text for that registration.

Core registration reserves space for 256 entries. The current set has
215 builtins. The tables grow normally beyond that capacity. Reload
validation reserves one entry per distinct builtin functor in the live
program, even if a host registered the same predicate several times.

On 2026-12-19, a Release probe on macOS Arm64, .NET 10.0.16, measured
managed allocations on the calling thread with tiered compilation
disabled. Five warmups and 32 measured runs per mode gave the same
medians for Modern and StrictIso. Registering the core set fell from
40,376 to 12,432 bytes. The field for exceptional display names adds
eight bytes to each registry, leaving a net saving of 27,936 bytes
per engine.

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs
covered 256 warm constructions per build. Median allocation fell from
636,480 to 608,544 bytes (4.4%). Both builds recorded 24 generation-zero
and eight generation-two collections.

Four alternating pairs of `--measure-reload-gc` runs covered 160 fresh
cycles per workload per build. Median reload allocation fell by 29,832
bytes for each workload. First-load allocation stayed unchanged.

| Workload | Reload before | Reload after |
| --- | ---: | ---: |
| ISO corpus | 1,213,936 | 1,184,104 |
| Greymere | 2,017,488 | 1,987,656 |

### Deferring occurs-check storage

A machine allocates its occurs-check traversal stack and visit marks
when it first checks a variable against a compound term. Ordinary
unification and checked bindings to atomic values need neither buffer.
The first traversal sizes the visit table to the current heap capacity.
Later heap growth replaces both arrays together. A traversal cannot
grow the heap, so old visit marks need no copying.

Release measurements on 2026-12-19 compared `a4bd7fd` with this change
on macOS Arm64, .NET 10.0.16, with tiered compilation disabled. Eight
alternating pairs of `--measure-startup Engine 1 12 32` runs covered 256
warm constructions per build. Median managed allocation on the calling
thread fell from 608,544 to 573,680 bytes (5.7%). Both builds recorded
24 generation-zero and eight generation-two collections.

In a separate probe with five warmups and 32 measured runs per mode,
Modern and StrictIso showed the same costs. On the initial 8,192-cell
heap, the first compound check allocated 34,864 bytes, exactly the
amount saved at startup. In a second run the probe created 70,000
variables before the first compound check. Growing the heap to 131,072
cells allocated 786,480 fewer bytes, then the first check allocated
526,384 bytes. The next 2,048 attempts to unify `X` with `f(X)` failed
as expected and allocated no additional memory.

Four alternating pairs of `--measure-reload-gc` runs covered 160 fresh
cycles per workload per build. The smaller validation machine saved
3,120 bytes per reload. Median reload allocation fell from 1,184,104
to 1,180,984 bytes for the ISO corpus and from 1,987,656 to 1,984,536
bytes for Greymere. Whole-cycle generation-two collections stayed at
24 for the ISO corpus and rose from 20 to 24 for Greymere.

### Saving arguments on the first choice point that needs them

A new machine used to reserve 4,096 cells for argument registers saved
across alternatives. It now starts with an empty buffer. A choice point
that saves no arguments needs no storage. The first small save reserves
64 cells. Wider calls can reserve 256 cells directly. Above 256 live
cells, the buffer grows to 4,096 and doubles on later overflows. Skipping
the intermediate sizes limits copying on deep searches.

A temporary counter in `PushChoicePoint` measured the peak number of
live saved arguments on the previous build. The 604 ISO cases peaked
at five cells in both modes. Running the NaturalLanguage and TextGrammar
samples in Modern mode used 63 and 62 respectively. A recursive walk
with 2,201 live alternatives of arity two needed 4,402 cells.

A Release probe on 2026-12-19 compared the preceding occurs-check change
with the new buffer on macOS Arm64, .NET 10.0.16, with tiered compilation
disabled. Each row gives the median managed bytes allocated on the
calling thread over 32 fresh machines after five warmups. The probe
pushed nested alternatives with `TryMeElse`, checked the arguments
after each redo and exhausted the call. The final column includes
construction and the first call. The deepest walk also grew the
choice-point stack by the same amount in both builds.

| Arity | Live alternatives | Saved cells | First call before → after | Net bytes saved |
| ---: | ---: | ---: | ---: | ---: |
| 0 | 20 | 0 | 0 → 0 | 32,792 |
| 1 | 64 | 64 | 0 → 536 | 32,256 |
| 1 | 65 | 65 | 0 → 2,608 | 30,184 |
| 255 | 1 | 255 | 0 → 2,072 | 30,720 |
| 1 | 257 | 257 | 0 → 35,400 | −2,608 |
| 255 | 21 | 5,355 | 65,560 → 100,424 | −2,072 |
| 2 | 2,201 | 4,402 | 753,760 → 789,160 | −2,608 |

Repeating the call on the same machine allocated zero bytes in every
row on both builds. A query that grows past 256 cells can therefore
pay for one or two smaller arrays on its first run.

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs
covered 256 warm constructions per build. Median allocation fell from
573,680 to 540,888 bytes (5.7%). Each build recorded 24 generation-zero
and eight generation-two collections. Other builds were active on the
host. Median warm time rose from 0.98 to 1.05 ms while the 95th
percentile fell from 65.42 to 56.95 ms.

After the integration builds finished, eight more pairs of
`--measure-startup Engine 1 32 128` reproduced the same allocation
figures over 1,024 warm constructions per build. Median warm time
rounded to 496 µs on both builds. Four alternating pairs of
`--measure-reload-gc` runs showed unchanged median reload allocation
over 160 fresh cycles per workload per build. Generation-two collections
per 160 full cycles rose from 24 to 28 for the ISO corpus and stayed
at 24 for Greymere.

### Allocating the trail on first use

The machine previously reserved 4,096 trail entries at construction.
Temporary counters at the four trail writes showed that the countdown
needed none. Greymere peaked at 3 entries, TextGrammar at 35 and
NaturalLanguage at 203. The 604 ISO cases peaked at 1,180 entries in
both language modes. The new buffer grows to 64, 256 and 4,096 entries,
then doubles. A configured limit can cap each allocation.

A Release probe on 2026-12-19 compared the preceding saved-argument
change with the new trail on macOS Arm64, .NET 10.0.16, with tiered
compilation disabled. It created variables before a zero-argument
choice point, bound them, then checked that redo restored every variable
and the trail mark. Each row shows median managed bytes allocated on
the calling thread over 32 fresh machines after five warmups. The last
column includes construction and the first call.

| Live entries | First call before → after | Net bytes saved |
| ---: | ---: | ---: |
| 0 | 0 → 0 | 16,408 |
| 1–64 | 0 → 280 | 16,128 |
| 65–256 | 0 → 1,328 | 15,080 |
| 257–4,096 | 0 → 17,736 | −1,328 |
| 4,097 | 32,792 → 50,528 | −1,328 |
| 10,000 | 98,352 → 116,088 | −1,328 |

The two smaller arrays account for the extra cost on long trails.
Repeating the same call on the same machine allocated zero bytes at
every tested depth on both builds.

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs
covered 256 warm constructions per build. Median allocation fell from
540,888 to 524,480 bytes (3.0%). Median time was 598 µs before and
594 µs after, with other builds running. Each build recorded 24
generation-zero and eight generation-two collections.

Eight more pairs of `--measure-startup Engine 1 32 128` reproduced
the same allocation figures over 1,024 warm constructions per build.
Median time moved from 623 to 628 µs. Both builds recorded 80
generation-zero and 40 generation-two collections.

Four alternating pairs of `--measure-reload-gc` runs showed unchanged
median reload allocation over 160 fresh cycles per workload per build.
Generation-two collections across those cycles fell from 28 to 24 for
the ISO corpus and held at 24 for Greymere.

For a throughput check, six interleaved runs per build each timed 11
batches of 500 successful `Reverse30` calls after two warmup batches.
Median time per call moved from 27.00 to 26.85 µs on bytecode and
from 26.34 to 25.80 µs on direct IL. Both paths allocated 15,840 bytes
per call on both builds. The small timing differences under load do
not establish a speedup.

### Allocating the choice-point stack on first use

Each new execution machine previously reserved 512 choice points of
96 bytes each on macOS Arm64. A counter in `PushChoicePoint` showed
that the 604 ISO cases peaked at four live choice points in both
language modes. Greymere peaked at five, TextGrammar at 20 and
NaturalLanguage at 21. The new stack starts empty and grows to 8, 32
and 512 slots, then doubles. A configured limit can cap each allocation.

A Release probe on 2026-12-19 compared the preceding trail change with
the new stack on macOS Arm64, .NET 10.0.16, with tiered compilation
disabled. Each call pushed zero-argument alternatives with `TryMeElse`,
checked the remaining depth at every redo and ran to exhaustion.
The table shows median managed bytes allocated on the calling thread
over 32 fresh machines after five warmups. Net savings include machine
construction and the first call.

| Live choice points | First call before → after | Net bytes saved |
| ---: | ---: | ---: |
| 0 | 0 → 0 | 49,176 |
| 8 | 0 → 792 | 48,384 |
| 9 | 0 → 3,888 | 45,288 |
| 32 | 0 → 3,888 | 45,288 |
| 33 | 0 → 53,064 | −3,888 |
| 513 | 98,328 → 151,392 | −3,888 |
| 2,202 | 688,200 → 741,264 | −3,888 |

Repeating the call allocated zero bytes at every tested depth on both
builds. The two smaller arrays become collectible after the stack grows
to 512 slots. A separate probe kept 128 machines alive after exhausting
each call and measured live heap bytes after compacting collections.
Across five batches after two warmups, median retained memory per
machine fell by 48,384 bytes at depth 4 and 46,080 at depth 21.
It was unchanged at depths 33 and 513.

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs
covered 256 warm constructions per build. Median allocation fell from
524,480 to 475,304 bytes (9.4%). Generation-zero collections fell
from 24 to 16. Both builds recorded eight generation-two collections.
Median time rose from 935 to 968 µs while other builds ran.

Eight more pairs of `--measure-startup Engine 1 32 128` reproduced the
same allocation figures across 1,024 warm constructions per build.
Median time moved from 535 to 526 µs. Generation-zero collections
fell from 80 to 40 and generation-two collections held at 40.

Four alternating pairs of `--measure-reload-gc` runs showed unchanged
median reload allocation over 160 fresh cycles per workload per build.
Both builds recorded 24 generation-two collections across those cycles
for each of the ISO and Greymere workloads.

Early `Reverse30` timings during the integration builds varied from
29 to 802 µs per call across batches. After those builds finished,
two comparisons measured batches of 500 successful calls, alternating
build order. Both paths allocated 15,840 bytes per call on both builds.

| Median µs per call | Bytecode before → after | Direct IL before → after |
| --- | ---: | ---: |
| Separate processes, 16 pairs of 11 batches | 24.41 → 24.57 | 24.39 → 24.29 |
| Both builds in one process, 10 runs of 24 paired batches | 24.95 → 26.16 | 24.74 → 24.66 |

The second comparison loaded each build in its own assembly load
context and alternated batches within the process. The bytecode
slowdown was larger in that setup (4.9% versus 0.7%). Median CPU time
in the paired run also rose from 24.94 to 26.16 µs per bytecode call.
The startup allocation saving was consistent across runs.

### Allocating the environment stack on first use

The machine previously reserved 8,192 cells for clause frames at
construction. A temporary counter in `Allocate` measured a peak of
six cells for the 10,000-step countdown and 244 for `Reverse30`.
TextGrammar used 208, Greymere 240 and NaturalLanguage 541. The
604 ISO cases peaked at 4,845 in both language modes. A recursive
walk with 2,202 live alternatives needed 15,413.

The stack now starts empty. Small frames grow it through 32, 256,
1,024 and 8,192 cells before doubling. Wide frames can skip sizes.
Growth preserves frames still protected by a choice point, even when
the current environment has already returned.

A Release probe on 2026-12-19 compared `698303d` with this change
on macOS Arm64, .NET 10.0.16, with tiered compilation disabled.
It pushed four-cell frames, added any remaining slots to the last
frame, then popped every frame and checked for success and exhaustion.
Each row gives median managed bytes allocated on the calling thread
over 32 fresh machines after five warmups. Net savings include
construction and the first call.

| Peak cells | First call before → after | Net bytes saved |
| ---: | ---: | ---: |
| 0 | 0 → 0 | 65,560 |
| 32 | 0 → 280 | 65,280 |
| 244 | 0 → 2,352 | 63,208 |
| 541 | 0 → 10,568 | 54,992 |
| 1,025 | 0 → 76,128 | −10,568 |
| 4,845 | 0 → 76,128 | −10,568 |
| 15,413 | 131,096 → 207,224 | −10,568 |

Repeating the call allocated zero bytes at each tested depth on both
builds. With one wide frame of 541 cells, the first call allocated
8,216 bytes because it skipped the two smallest buffers.

A separate probe measured live heap bytes after compacting collections
with 128 machines still alive. Across five batches after two warmups,
median retained memory per machine fell by 63,488 bytes at 244 cells
and 57,344 bytes at 541 cells. At 4,845 and 15,413 cells the smaller
buffers had become collectible and retained memory was unchanged.

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs
covered 256 warm constructions per build. Median allocation fell from
475,304 to 409,744 bytes (13.8%). Generation-zero collections fell
from 16 to eight. Both builds recorded eight generation-two collections.
Median time moved from 626 to 625 µs during other builds.

After the integration builds finished, eight more pairs of
`--measure-startup Engine 1 32 128` reproduced the same allocation
figures over 1,024 warm constructions per build. Median time moved
from 513 to 511 µs. Both builds recorded 40 generation-zero and
40 generation-two collections.

Four alternating pairs of `--measure-reload-gc` runs showed unchanged
median reload allocation over 160 fresh cycles per workload per build.
Generation-two collections across those cycles stayed at 24 for the
ISO corpus and fell from 24 to 20 for Greymere.

Two follow-up comparisons used batches of 500 successful `Reverse30`
calls, alternating build order. The first ran each build in a separate
process. The second alternated batches between two assembly load
contexts in one process. Both paths allocated 15,840 bytes per call
on both builds. Median times stayed within 0.5% of the baseline.

| Median µs per call | Bytecode before → after | Direct IL before → after |
| --- | ---: | ---: |
| Separate processes, 16 pairs of 11 batches | 24.36 → 24.48 | 24.27 → 24.26 |
| Same process, 10 runs of 24 paired batches | 24.71 → 24.61 | 24.25 → 24.29 |

### Allocating the term heap on first use

The machine previously reserved 8,192 cells for terms at construction.
A counter in `EnsureHeap` recorded no requests during startup or a
simple call to a zero-argument fact. Greymere needed 124 cells,
TextGrammar 487, `Reverse30` 1,638 and NaturalLanguage 2,978.
The 604 ISO cases peaked at 38,775 cells in Modern mode and 38,660
in StrictIso mode.

Small requests now grow the heap through 128, 512, 3,072 and 8,192
cells before the existing jump to 65,536. The first three sizes
cover the samples. The fourth keeps mid-sized queries below the
large object heap threshold. Replacement validation grows through
256 and 4,096 cells before the same jump. A single large reservation
can skip sizes. A configured limit can cap the spare capacity.

A Release probe on 2026-12-19 compared `751ee73` with this change
on macOS Arm64, .NET 10.0.16, with tiered compilation disabled.
It created one variable per cell and checked the addresses across
growth. Each row gives median managed bytes allocated on the calling
thread over 32 fresh machines after five warmups. Net savings include
construction and the first call.

| Cells requested | First call before → after | Net bytes saved |
| ---: | ---: | ---: |
| 0 | 0 → 0 | 65,560 |
| 124 | 0 → 1,048 | 64,512 |
| 487 | 0 → 5,168 | 60,392 |
| 2,978 | 0 → 29,768 | 35,792 |
| 3,073 | 0 → 95,328 | −29,768 |
| 8,192 | 0 → 95,328 | −29,768 |
| 38,775 | 524,312 → 619,640 | −29,768 |

The smaller arrays account for the extra cost on long runs. With a
compound occurs check before growth, resizing the visit table as well
raised the first-run overhead to 44,688 bytes at 38,775 cells. A single
`TermBuffer` reservation of 38,775 cells skipped the smaller arrays and
saved the full 65,560 bytes. Repeating each operation after resetting
the machine allocated zero bytes at every tested size on both builds.

A separate probe measured live heap bytes after compacting collections
with 128 machines still alive. Across five batches after two warmups,
median retained memory per machine fell by 64,512 bytes at 124 cells,
61,440 at 487 and 40,960 at 2,978. It was unchanged at 4,097 and
38,775 cells.

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs
covered 256 warm constructions per build. Median allocation fell from
409,744 to 344,184 bytes (16.0%). Both builds recorded eight
generation-zero and eight generation-two collections. Median time
moved from 1.134 to 1.126 ms during other builds.

After the integration builds finished, eight more pairs of
`--measure-startup Engine 1 32 128` reproduced the same allocation
figures over 1,024 warm constructions per build. Median time moved
from 502 to 504 µs. Both builds recorded 40 generation-zero and
40 generation-two collections.

Four alternating pairs of `--measure-reload-gc` runs covered 160 fresh
cycles per workload per build. Median ISO reload allocation fell from
1,183,232 to 1,181,160 bytes. Greymere allocated 1,048 more bytes
on first load and the same amount on reload. Generation-two collections
across those cycles held at 24 for the ISO corpus and 20 for Greymere.
A separate reload check in both modes verified list contents and
variable sharing in dynamic facts with up to 16,384 atoms.

Two comparisons timed batches of 500 successful `Reverse30` calls
with alternating build order. The first ran each build in a separate
process. The second alternated batches between two assembly load
contexts in one process. Both paths allocated 15,840 bytes per call
on both builds.

| Median µs per call | Bytecode before → after | Direct IL before → after |
| --- | ---: | ---: |
| Separate processes, 16 pairs of 11 batches | 24.35 → 24.89 | 23.98 → 24.39 |
| Same process, 10 runs of 24 paired batches | 24.62 → 24.56 | 24.31 → 24.52 |

In separate processes, median time rose by 2.2% on bytecode and 1.7%
on direct IL. The differences were below 1% in the paired comparison.

### Allocating unification and callable stacks on first use

The machine previously reserved two 256-cell arrays at startup.
Neither stack saw a push during construction or a call to a
zero-argument fact. Across all 604 ISO cases, unification peaked
at six cells and callable validation at nine in both language modes.
Each stack now starts empty and grows independently to 12, 48 and
256 cells, then doubles as before. The first allocation fits six
pairs of terms or four goals with their error and module context.

A Release probe on macOS Arm64 with .NET 10.0.16 and tiered
compilation disabled compared the same build with and without this
change. Both builds included the heap change above. At each depth
the probe unified two equal, separately built binary trees and
validated a conjunction. Each level nested on the left, leaving one
more right argument pending. Depth zero used atoms. The table shows
median managed bytes saved over 32 fresh machines after five warmups.
It includes construction and both walks, excluding term creation.

| Depth | Peak cells for unification | Peak cells for validation | Net bytes saved |
| ---: | ---: | ---: | ---: |
| No calls | 0 | 0 | 4,144 |
| 0 | 2 | 3 | 3,904 |
| 3 | 8 | 12 | 3,904 |
| 4 | 10 | 15 | 3,496 |
| 6 | 14 | 21 | 3,088 |
| 16 | 34 | 51 | 1,016 |
| 24 | 50 | 75 | −1,056 |
| 512 | 1,026 | 1,539 | −1,056 |

Growing past 48 cells costs an extra 528 bytes per stack for the
two smaller arrays. Repeating the walks on the same machine
allocated zero bytes at every tested depth on both builds.

After a reset and compacting collections, median live memory per
machine fell by 3,904 bytes at depth three and 3,328 at depth six.
At depths 24, 128 and 512 it was unchanged. These measurements
kept 128 machines alive per batch and used five batches after
two warmups.

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs
covered 256 warm constructions per build. Median allocation fell
from 344,184 to 340,040 bytes (1.2%). In four alternating pairs of
`--measure-reload-gc` runs, median allocation per reload also fell
by 4,144 bytes for both Greymere and the ISO corpus. Across 160
fresh cycles per workload, generation-two collections held at 20
for Greymere and 24 for the ISO corpus.

After the integration builds finished, eight alternating pairs of
`--measure-startup Engine 1 32 128` runs reproduced the allocation
saving across 1,024 warm constructions per build. Median construction
time moved from 501 to 503 µs. Both builds recorded 40 generation-zero
and 40 generation-two collections.

The following medians cover batches of 500 successful `Reverse30`
calls with alternating build order. Both paths allocated 15,840 bytes
per call on both builds. Differences in median time were below 1%.

| Median µs per call | Bytecode before → after | Direct IL before → after |
| --- | ---: | ---: |
| Separate processes, 16 pairs of 11 batches | 25.04 → 24.99 | 24.55 → 24.73 |
| Same process, 10 runs of 24 paired batches | 24.99 → 25.06 | 24.41 → 24.47 |

A separate probe alternated 240 pairs of 6,000 walks at depth 24
on existing terms. Median unification time fell from 329 to 306 ns
and validation from 646 to 578 ns. Both walks allocated zero bytes
after warmup. These isolated timings do not establish a general
speedup.

### Sizing the initial bytecode buffer

The bundled libraries emit 27,059 words in either mode. The first
NaturalLanguage load reached 30,067 words. Its first reload finished
at 31,979 but temporarily needed 32,019. The second reload peaked
at 32,899. These peaks include instructions discarded during reload.

A new engine now reserves 32,256 words, down from 32,768. That
keeps the first reload in the original array. On growth the program
rounds the doubled capacity up to a power of two within the runtime
array limit. Doubling 32,256 directly would have triggered another
resize at 64,513 words and moved each later resize forward. The
first replacement instead holds 65,536 words, as before. Standalone
programs still start at 1,024 words. Replacement validation still
requests at most 32,768 words from the array pool.

A Release probe on macOS Arm64 with .NET 10.0.16 and tiered
compilation disabled compared this change with `288ad5b`. It
appended one-word instructions to fresh engines, checked the
library prefix after growth and patched and restored `findall/3`
while another engine retained its own definition. The table shows
median managed bytes allocated on the calling thread, including
construction, over 32 Modern engines per size after five warmups.
StrictIso allocated 4,632 fewer bytes per engine on both builds,
so the savings were the same.

| Peak words | Allocated bytes before → after | Net bytes saved |
| ---: | ---: | ---: |
| 27,059–32,256 | 340,040 → 337,992 | 2,048 |
| 32,257–32,768 | 340,040 → 600,160 | −260,120 |
| 32,769–65,536 | 602,208 → 600,160 | 2,048 |
| 65,537–131,072 | 1,126,520 → 1,124,472 | 2,048 |

Only the second row incurs an extra resize. Once both builds have
grown, they retain the same array size. Runs of `--profile-churn`
with 20 batches of 1,000 updates each passed memory checks for
facts and rules and the storage check with a suspended reader.
All three finished with 65,536 words of capacity on both builds.

Eight alternating pairs of `--measure-startup Engine 1 12 32` runs
reproduced the 2,048-byte reduction over 256 warm constructions per
build. Four pairs of `--measure-reload-gc` runs covered 160 fresh
cycles per workload. Median first-load and reload allocations were
unchanged for all five workloads. Generation-two collections fell
from eight to four each for Pricing, TextGrammar and NaturalLanguage,
rose from 20 to 24 for Greymere and held at 24 for the ISO corpus.

After the integration builds finished, eight alternating pairs of
`--measure-startup Engine 1 32 128` runs reproduced the same saving
over 1,024 warm constructions per build. Median construction time
moved from 536 to 535 µs. Both builds recorded 40 generation-zero
and 40 generation-two collections.

Each `Reverse30` batch ran 500 successful calls. Median allocation
held at 15,840 bytes per call on both paths. The two comparisons
gave different directions for the change in bytecode time.

| Median µs per call | Bytecode before → after | Direct IL before → after |
| --- | ---: | ---: |
| Separate processes, 16 pairs of 11 batches | 25.54 → 25.01 | 25.13 → 25.07 |
| Same process, 10 runs of 24 paired batches | 25.76 → 25.91 | 24.90 → 24.92 |

### Reusing compiled libraries within each language mode

The previous loader kept the parsed library clauses and compiled them
again for each engine. Now the first engine in a mode compiles the
libraries and saves the result before extension visibility is applied.
Later engines copy the instructions and constants, recreate symbol IDs
and register predicates locally. They share the 163 immutable clause
indexes. Reserving the original index list capacity avoids a 2,632-byte
resize when the first user predicate adds an index.

Release probes on macOS Arm64 with .NET 10.0.16 and tiered compilation
disabled compared the 32,256-word buffer above with the same build
plus library caching. Each of eight fresh processes per build and
starting mode constructed six engines, alternating modes. The table
gives median managed bytes allocated on the calling thread, starting
in Modern mode.

| Construction | Before | After |
| --- | ---: | ---: |
| First Modern engine | 1,397,776 | 1,539,656 |
| First StrictIso engine | 333,360 | 1,305,368 |
| Later Modern engine | 337,992 | 290,600 |
| Later StrictIso engine | 333,360 | 285,968 |

Each warm construction saves 47,392 bytes. The first engine creates
a private copy for the cache. First use of the other mode also incurs
parsing and compilation because the cache releases the syntax trees.
Starting in StrictIso gave the same warm allocations. Weak references
confirmed that the engines, machines, programs, symbols, module
catalogs and writable buffers were collectible after disposal.

A separate probe compared 216 constructions per build across both
mode orders, parallel startup and every accepted double-quote
override. Instructions, constants, symbol order, builtin IDs, predicate
entry points, module metadata, index keys and clause addresses matched.
Patching `findall/3` and changing a constant and module definition
in one engine left other engines unaffected.

Four alternating pairs of `--measure-reload-gc` runs covered 160 fresh
cycles per workload per build. Median first-load and reload allocations
were unchanged for Pricing, TextGrammar, NaturalLanguage, Greymere and
the ISO corpus.

After integration builds finished, eight alternating pairs of
`--measure-startup Engine 1 32 128` runs measured 1,024 warm
constructions per build. Median time fell from 496 to 55 µs and
allocation from 337,992 to 290,600 bytes (14.0%). Both builds
recorded 40 generation-zero and 40 generation-two collections.
For the eight first constructions per build, median time rose from
96.5 to 101.7 ms and allocation from 1,396,792 to 1,541,768 bytes.
At those allocation rates, a process that uses only Modern mode
recovers the initial cost on the fifth construction.

Each `Reverse30` batch ran 500 calls, alternating build order. Both
execution paths allocated 15,840 bytes per call on both builds.
The first two same-process runs used the first engine for bytecode.
The last constructed a separate engine first to populate the cache.

| Median µs per call | Bytecode before → after | Direct IL before → after |
| --- | ---: | ---: |
| Separate processes, 16 pairs of 11 batches | 23.95 → 23.84 | 23.73 → 23.88 |
| Same process, 240 paired batches | 23.85 → 24.64 | 23.63 → 23.68 |
| Same process, 240 more paired batches | 24.01 → 24.73 | 23.59 → 23.89 |
| Same process after warmup, 240 paired batches | 24.07 → 24.38 | 23.96 → 24.07 |

In the same process, median bytecode execution took about 3% longer
on the first engine and 1.3% longer after warming the cache. The
separate-process comparison showed a 0.4% decrease. The observed
speedup applies to repeated engine construction.

### Predicate lookup and the last indexed clause

A repeat of the same-process `Reverse30` comparison above showed
24.99 µs per bytecode call before library caching and 26.01 µs after
it, across 192 paired batches. In separate controls, two copies of
the same build differed by 2.1% for the earlier build and 1.5% for
the cached build. The generated ARM64 dispatch instructions matched
after accounting for address constants. The timing difference alone
does not identify the library cache as the cause.

Two sources of repeated work were present in both builds. Dispatch
read the predicate entry point and then looked it up again to check
whether the predicate was defined. An indexed call also searched for
a later match when it had already selected the last clause. A local
counter in the cached build measured the following calls. The last
two columns count selections of the final clause on entry and retry.

| Workload | Indexed calls | Final on entry | Final on retry |
| --- | ---: | ---: | ---: |
| `Reverse30` | 527 | 495 | 0 |
| `Countdown10000` | 10,001 | 10,000 | 0 |
| `FactScan20` | 1 | 0 | 1 |
| 604 ISO cases | 3,073 | 1,774 | 673 |

The machine now checks the address it just read and skips those
empty searches. A later call still sees any intervening redefinition.
The same clause keys, table order and retry positions apply to
bytecode and direct IL.

The follow-up used Release builds on macOS Arm64 with .NET 10.0.16
and tiered compilation disabled. Every row compares a baseline
with the cached build after both dispatch changes. The first three
use the cached build before those changes as the baseline. The last
two start from the earlier build without caching.

Same-process tests used both load orders across ten runs of 24
paired batches each. The warm-cache test created an extra engine
before measurement. Separate-process tests rotated all six build
orders twice, with 11 batches per process. Each batch ran 500
successful `Reverse30` calls. Both paths allocated 15,840 bytes
per call on all three builds.

| Median µs per call | Bytecode before → after | Direct IL before → after |
| --- | ---: | ---: |
| Cached baseline, first engine, same process | 25.14 → 24.08 | 24.97 → 24.51 |
| Cached baseline, warm cache, same process | 24.72 → 24.67 | 24.75 → 23.83 |
| Cached baseline, separate processes | 24.54 → 23.88 | 24.56 → 24.16 |
| Uncached baseline, first engine, same process | 24.90 → 25.41 | 24.54 → 24.44 |
| Uncached baseline, separate processes | 24.50 → 23.88 | 24.56 → 24.16 |

Against the cached baseline, first-engine bytecode time fell in
all ten paired runs. Median CPU time per call fell from 25.14 to
24.06 µs. With the cache warm, six runs were faster and four
were slower.

A separate control used one copy of the runtime to alternate
between the first and second engines. Their instructions matched
byte for byte and their median times differed by less than 0.1%
after the dispatch changes. The comparison with the uncached
build still showed a 2.0% slowdown in the same process, concentrated
in the runs that loaded the uncached build first. The direction
reversed in separate processes. Background load varied between
runs, so compare values within a row. These measurements do not
establish a general speedup.

Eight processes per build ran `--measure-startup Engine 1 32 128`.
Across 1,024 warm constructions per build, median time was 551 µs
before caching, 61 µs with caching and 61 µs after the dispatch
changes. Both cached builds allocated 290,600 bytes per warm engine
and 1,541,768 bytes on first construction. The uncached build
allocated 337,992 and 1,396,792 bytes respectively.

### Reducing the first engine's cache allocation

The first engine stores 27,059 instruction and operand words per
language mode. They range from 0 to 27,001 in the bundled libraries.
The cache now stores them as signed 16-bit integers after checking
the entire range. If any word falls outside that range, it keeps a
32-bit copy. Installation widens the compact stream directly into
the engine's writable 32-bit array. It uses hardware vectors where
available and a scalar loop for the remaining words.

Capturing defined module predicates in a single pass removes the
intermediate LINQ query. When installing the cache, the engine checks
the existing builtin atom and functor IDs in order and interns only
the remaining names and functors. A mismatched ID still fails
installation.

Release probes on macOS Arm64 with .NET 10.0.16 used the same
compiler and benchmark assemblies with each runtime. Eight pairs of
`--measure-startup Engine 1 32 128` runs alternated build order per
configuration. The table shows median managed bytes allocated on the
calling thread and median elapsed time for eight first constructions
and 1,024 warm constructions per build.

| Configuration | First bytes before → after | Warm bytes on both | First ms before → after | Warm µs before → after |
| --- | ---: | ---: | ---: | ---: |
| Tiered compilation | 1,597,240 → 1,533,560 | 351,432 | 49.44 → 49.45 | 255 → 248 |
| Tiering off | 1,541,768 → 1,478,088 | 290,600 | 107.4 → 105.2 | 56.4 → 54.3 |
| Tiering and hardware intrinsics off | 1,541,712 → 1,478,032 | 290,600 | 138.1 → 133.6 | 52.8 → 55.2 |

A separate probe alternated modes in both starting orders. The
first engine allocated 63,680 fewer bytes in either mode and first
use of the other mode saved another 54,248 bytes. The cached
instruction array alone saves 54,120 bytes per mode including
alignment. Engine-owned instruction arrays are unchanged.

The second engine is the first to restore the cache. To measure it
without warmup, 16 alternating pairs of `--measure-startup Engine 1 0 4`
runs recorded the first five constructions in each process. The
second construction took 0.56 → 0.82 ms with tiering and 1.21 → 2.02 ms
without it. The first construction with tiering took 50.6 → 50.7 ms.
Background load varied between runs. The consistent first-engine
saving was in allocated bytes. The scalar path also costs a few
extra microseconds per warm construction.

With tiering off, both `Reverse30` execution paths still allocated
15,840 bytes per call. Each batch ran 500 successful calls. Median
bytecode time changed by less than 1% in both comparisons.

| Median µs per call | Bytecode before → after | Direct IL before → after |
| --- | ---: | ---: |
| Same process, 240 paired batches | 24.19 → 24.21 | 24.51 → 24.02 |
| Separate processes, 16 pairs of 11 batches | 24.04 → 24.22 | 24.11 → 24.07 |

### Preparing bundled clauses without building the outer rule

The standard library contains 689 clauses defining 300 predicates.
For the 508 top-level infix rules, the reader now hands the loader
the head and body directly. This avoids creating a `:-/2` node and
a pair of arguments only to split them apart. The reader also
reports which clauses contain double-quoted text so the loader
can skip the normalization walk for the others. The loader reserves
space for 700 clauses and 300 predicates at startup. Both collections
grow when needed.

A local Release probe on macOS Arm64 with .NET 10.0.16 compared the
change with `1423eb5`. It measured the bundled loader's constructor
separately from loading its result into a program. Each process
performed five warmups and 32 measured constructions per mode with
tiered compilation disabled. Eight process pairs alternated build
order. Median managed bytes per construction were identical across
the two language modes.

| Stage | Before | After | Saved |
| --- | ---: | ---: | ---: |
| Bootstrap preparation | 16,552 | 15,888 | 664 |
| Standard library preparation | 825,968 | 724,736 | 101,232 |
| Standard library compilation | 84,960 | 84,960 | 0 |

The public `TermReader.ReadProgram` still builds full syntax trees.
A warm read of the same standard library source allocated 785,360
bytes on both builds. All 48 cases of `--measure-reader-chains`
also matched for first-read and warm allocations.

For the whole engine, eight alternating pairs of
`--measure-startup Engine 1 32 128` runs measured eight first
constructions and 1,024 warm constructions per build. The table
gives medians. Warm allocation was unchanged.

| Configuration | First bytes before → after | Warm bytes on both | First ms before → after | Warm µs before → after |
| --- | ---: | ---: | ---: | ---: |
| Tiered compilation | 1,533,560 → 1,422,280 | 351,432 | 50.85 → 48.14 | 251 → 249 |
| Tiering off | 1,478,088 → 1,366,824 | 290,600 | 106.09 → 104.29 | 53.8 → 54.3 |

A separate probe constructed six engines per process, alternating
modes in both orders. With tiering off, the first engine saved
111,264 bytes and the first engine in the other mode saved 101,896
bytes. First-engine elapsed time varied by mode order and system
load. The repeatable improvement was in allocations.

Six pairs of `--measure-consult` runs and a repeat of twelve pairs
gave the same median allocations for all five workloads on initial
text and file loads and on reload. Median ISO file load time rose
from 2.22 to 2.45 ms in the first comparison and from 4.50 to
4.87 ms in the repeat. A same-process check alternated both builds
across 192 paired batches of three fresh engine constructions and ISO
file loads. Median elapsed time per construction and load went from
5.51 to 5.55 ms and CPU time from 4.64 to 4.66 ms. CPU time rose in
three of eight processes. In 96 paired batches with source text,
median CPU time including construction rose from 3.85 to 4.03 ms.
Reading the ISO source alone took 1.48 to 1.44 ms of CPU time.
These runs leave the effect on ordinary consultation speed uncertain.

### Reading names with one lookahead token

The reader now consumes a name before checking for an argument list.
Only ambiguous operator operands require lookahead. The lexer checks
once per token whether any character mappings are active. With none,
it can scan ASCII name characters directly and reuse source text.

On 2026-12-20, twelve rounds of Release `--measure-consult` compared
three builds on an Apple M4 Max running macOS Arm64 and .NET 10.0.16
with tiering off. Each of the six build orders ran twice. The table
shows medians of process medians in milliseconds for `2312c40` and
the updated reader. Each cell gives before → after.

| Program | Text | File | Reload |
| --- | ---: | ---: | ---: |
| Pricing rules | 0.570 → 0.566 | 0.582 → 0.581 | 0.682 → 0.688 |
| Text grammar | 0.581 → 0.595 | 0.597 → 0.587 | 0.766 → 0.742 |
| Natural language | 0.776 → 0.719 | 0.773 → 0.712 | 0.991 → 0.924 |
| Greymere | 2.820 → 2.495 | 2.815 → 2.528 | 3.646 → 3.502 |
| ISO conformance | 2.676 → 2.297 | 2.808 → 2.339 | 3.640 → 3.188 |

The third build reversed just the library preparation changes from
`5b0dbfe` on the same baseline. Its median ISO file load took 2.737 ms.
The updated reader loaded that file faster in all twelve rounds against
this build and eleven against `2312c40`. Small samples varied more.
Pricing file loads improved in six rounds against each comparison build.

A separate probe alternated readers within six processes, each with
24 paired batches of three reads of the ISO source. Median CPU time per
`ReadProgram` fell from 1.687 to 1.255 ms with conversion enabled and
an empty table, and from 3.474 to 3.380 ms with `z` mapped to `y`.
These measurements cover parsing alone.

All 48 cases of `--measure-reader-chains` allocated 96 fewer bytes
on the first and subsequent reads. Each consultation saved 96 bytes
except initial Greymere loads, which saved 192 across two files.
Eight alternating pairs of `--measure-startup Engine 1 32 128` runs
per configuration saved another 192 bytes on first construction
with tiering on or off. Warm allocations stayed at 351,432 and
290,600 bytes respectively.

### Reserving symbol tables for replacement validation

The validator of a one-fact replacement started with 464 atoms and
526 functors in Modern and 365 atoms and 405 functors in Strict ISO.
It now reserves space before interning the visible signatures. Modern
uses the engine's initial reservation. Strict ISO requests 416 entries
per dictionary and 512 per list. The tables stay private and grow as
needed. In this version the reservation was independent of the host's
vocabulary. The later change described under
[Sizing validation tables for installed predicates](#sizing-validation-tables-for-installed-predicates)
adjusts the reservation for larger programs.

On 2026-12-20, eight alternating pairs of Release `--measure-reload-gc`
runs compared `bc67c2c` with this change on an Apple M4 Max running
macOS Arm64 and .NET 10.0.16 with tiered compilation disabled. Each
build measured 320 fresh-engine reloads and 320 reused-engine reloads
per workload in Modern. The table shows median managed bytes per
reload, before → after. Median first-load and construction allocations
were unchanged.

| Program | Fresh engine | Reused engine |
| --- | ---: | ---: |
| Pricing rules | 327,512 → 278,368 | 320,864 → 271,720 |
| Text grammar | 374,040 → 316,680 | 365,704 → 308,344 |
| Natural language | 475,760 → 418,400 | 460,848 → 403,488 |
| Greymere | 1,980,296 → 1,922,936 | 1,921,576 → 1,864,216 |
| ISO conformance | 1,176,920 → 1,119,560 | 1,123,520 → 1,066,160 |

A separate probe tried rejected and valid replacements with up to
4,096 additional predicates. Successful reloads saved at least 49,144
bytes in Modern and 26,600 in Strict ISO. After rejection the live
symbol counts and code length were unchanged. The managed and NativeAOT
runs agreed on diagnostics and query results.

Timing varied with host load. For example, the median fresh Greymere
reload took 6.02 ms before and 6.96 ms after. A second comparison on
reused engines alternated the builds within each of eight processes
for 24 paired batches of three reloads per workload. Median CPU time
per reload varied from 3.0% lower for pricing rules to 2.4% higher
for natural language. The measurements show a consistent allocation
saving and no clear change in speed.

### Copying module declarations during reload

A module now creates default reader settings only on first use.
Seeding the module or copying an existing reader no longer builds
a default operator table just to replace it. The validator still
takes private copies of configured operators, conversions and flags.
The compiler reserves space for the 54 predefined metapredicates and
sizes its other dictionaries from the declarations being copied.

On 2026-12-20, a Release probe compared the preceding symbol reservation
with these changes on an Apple M4 Max running macOS Arm64 and .NET 10.0.16.
Over 32 copies after five warmups, creating a compiler module table
allocated 6,376 bytes, down from 11,696. Copying a table backed by the
ISO corpus's runtime catalog fell from 51,976 to 40,296 bytes. Greymere
fell from 97,472 to 51,376. These figures exclude creating the destination
catalog, which fell from 11,384 to 536 bytes. Accessing a previously
unused reader still pays for its default settings.

Eight alternating pairs of `--measure-reload-gc` runs with tiering off
measured 320 fresh and 320 reused Modern engine reloads per workload per
build. The table shows median managed bytes per reload, before → after.

| Program | Fresh engine | Reused engine |
| --- | ---: | ---: |
| Pricing rules | 278,368 → 238,632 | 271,720 → 231,984 |
| Text grammar | 316,680 → 294,152 | 308,344 → 285,816 |
| Natural language | 418,400 → 395,872 | 403,488 → 380,960 |
| Greymere | 1,922,936 → 1,865,992 | 1,864,216 → 1,807,272 |
| ISO conformance | 1,119,560 → 1,097,032 | 1,066,160 → 1,043,632 |

First loads saved 10,848 bytes for pricing rules and 21,696 for
Greymere. The other three were unchanged. In eight alternating pairs
of `--measure-startup Engine 1 32 128` runs per configuration, median
warm construction fell from 290,600 to 274,432 bytes with tiering off
and from 351,432 to 334,848 with tiering on.

Host load was high. Reused-engine median reload times ranged from
9.3% lower for the ISO corpus to 4.9% higher for text grammar. Across
fresh Greymere cycles, generation-two collections rose from 40 to 48.
The allocation savings were consistent across pairs. These runs do
not establish a speedup or a reduction in collection frequency.

### Sharing predicate declarations during validation

The validator keeps one private copy of matching properties for
consecutive predicates in a module. Checking an existing definition
or listing exported names can use the dictionary keys and shared
properties directly. Returning mutable predicate metadata requires a
separate object for each name and arity. The live catalog stays independent.

On 2026-12-20, a Release probe compared `1887c95` with this change on an Apple M4 Max running macOS Arm64 and
.NET 10.0.16 with tiered compilation disabled. Copying a module table
with 2,304 predicates fell from 237,912 to 97,880 managed bytes per
copy over 32 trials after five warmups.

A separate probe loaded two named texts into one engine. The first
contained a fixed fact and a variable number of distinct unary predicates
with one fact each. The second contained one fact. Four pairs of processes
alternated build order. Each measured 12 replacements after four warmups
for each size and operation. The table shows median managed bytes on the
calling thread in Modern, before → after.

| Additional predicates | Replace the one-fact text | Replace the larger text |
| ---: | ---: | ---: |
| 0 | 178,408 → 166,248 | 178,424 → 166,264 |
| 256 | 204,800 → 176,256 | 619,360 → 590,816 |
| 2,048 | 833,320 → 690,088 | 4,202,320 → 4,059,088 |
| 8,192 | 3,335,968 → 2,799,520 | 14,258,576 → 13,722,128 |

At 8,192 additional predicates, Strict ISO also saved 536,448 bytes
per replacement. Rejecting a malformed grammar rule in the small text
saved the same amount in both modes. The probe checked the old answers
after rejection and the first and last predicates in the larger text.

The savings depend on declaration order and access. In a separate
8,192-predicate module, alternating the export flag on every predicate
left copy allocation unchanged. With all flags alike, copying fell from
834,128 to 309,904 bytes. Immediately requesting all mutable definitions
brought the total to 834,152 on both builds. Looking up individual
definitions before enumeration can also allocate separate copies.

Eight alternating pairs of `--measure-reload-gc` runs measured 320
fresh and 320 reused Modern engine reloads per workload per build.
Median savings ranged from 11,968 bytes for natural language to 14,160
for Greymere. Startup allocations were unchanged with tiering on and off.

Timing varied under high host load. In six processes alternating builds
for 16 paired full replacements of the largest text each, median Modern
elapsed time rose from 33.24 to 39.94 ms while CPU time fell from 21.64
to 19.71 ms. Strict ISO elapsed time fell from 41.36 to 35.24 ms.
These runs leave the effect on speed uncertain.

### Sizing validation tables for installed predicates

Reloading a one-fact file still copies the signatures of the rest of
the program. With 8,192 extra unary predicates, inserting signatures
allocated 2.30 MB in Modern and 2.35 MB in Strict ISO after the initial
reservation. The validator now counts defined entry points and distinct
builtins before reserving space. It keeps the reverse lookup lists on
their usual doubling sequence. Strict ISO keeps its smaller minimum until
the estimate exceeds 512 signatures.

On 2026-12-20, four alternating pairs of Release runs compared this
change with `1887c95` plus the preceding module metadata changes on an
Apple M4 Max running macOS Arm64 and .NET 10.0.16 with tiering off.
Each engine loaded `large.pl` with facts `sample_1(v_1).` through
`sample_N(v_N).` and `anchor(ok).`, then `tiny.pl` with `pick(ok).`
The probe replaced each named text using `ConsultText` and checked the
answers. The table gives median managed bytes per reload, before → after,
over 12 measurements after four warmups per build and pair.

| Mode | Extra predicates | One fact | Full file |
| --- | ---: | ---: | ---: |
| Modern | 256 | 176,296 → 176,296 | 590,848 → 590,848 |
| Modern | 2,048 | 690,128 → 427,568 | 4,059,120 → 3,724,320 |
| Modern | 8,192 | 2,799,560 → 1,371,008 | 13,722,160 → 12,882,304 |
| Strict ISO | 256 | 197,552 → 166,792 | 557,984 → 527,224 |
| Strict ISO | 2,048 | 711,384 → 418,064 | 4,080,376 → 3,714,816 |
| Strict ISO | 8,192 | 2,820,816 → 1,361,504 | 13,743,416 → 12,872,800 |

Eight alternating pairs of `--measure-reload-gc` runs showed no change
in median construction, first load or reload allocations for the five
standard workloads. Each build measured 320 fresh and 320 reused engine
reloads per workload.

A separate sweep measured the third reload at 57 sizes from zero to
16,384 extra predicates in each mode. Of the 228 small and full reloads,
194 allocated less and 34 were unchanged. In a separate rollback check,
managed and NativeAOT runs agreed on the diagnostic, symbol counts, code
length and answers across 60 rejected replacements and retries.

The live atom count limits the estimate when several arities share a
name. Extra host names can loosen that limit. With 8,192 host-defined
predicates sharing 512 names, the Modern validator's small reload cost
659,936 bytes. Interning 65,536 unused functors with distinct names
raised it to 1,020,352 bytes, still below the previous 1,363,256 bytes.
With one name per predicate, those unused functors made no difference.

For 8,192 extra predicates, 12 processes each alternated the builds
for 16 paired reloads after four warmups. Median CPU time for one fact
fell from 1.35 to 1.20 ms in Modern and from 1.31 to 1.15 ms in Strict
ISO. Full replacements took more CPU time in the same comparison,
12.75 to 13.47 ms and 12.85 to 13.06 ms respectively. Five pairs of
separate processes measuring 40 full reloads each after ten warmups
gave the opposite result, 14.30 to 13.36 ms and 14.06 to 13.36 ms.
The effect on full replacement speed remains uncertain.

### Sharing predicate names across arities during reload

A validator can have thousands of functors but only a few hundred
predicate names. The previous reservation used the live atom count
as a cap, so unrelated names interned by a host could erase the savings
from shared names. For small replacements the validator now estimates
the number of names used by builtins and defined predicates with a
fixed 1 KiB buffer. It allows space for new names in the replacement.
The estimate affects only the initial atom capacity. The validator
still copies every visible arity.

On 2026-12-20, we compared this change with `2629e6f` in Release on
an Apple M4 Max with macOS Arm64 and .NET 10.0.16, tiering off.
The host interned 65,536 unused functors with distinct names, then
installed 8,192 predicate signatures. With 16 arities per name these
were 512 names, each taking one through 16 arguments. A reused engine
loaded `anchor(x).` and `pick(X) :- anchor(X).` in separate named
texts and reloaded the second with `ConsultText`.

Six processes alternated builds for 16 paired batches of three reloads
after four warmup batches. These are medians per reload, before → after.

| Mode | Arities per name | Managed bytes | CPU time (ms) |
| --- | ---: | ---: | ---: |
| Modern | 1 | 1,020,184 → 1,020,184 | 3.12 → 2.49 |
| Modern | 16 | 1,020,184 → 645,304 | 2.98 → 2.37 |
| Strict ISO | 1 | 1,010,680 → 1,010,680 | 3.08 → 2.48 |
| Strict ISO | 16 | 1,010,680 → 630,648 | 3.14 → 2.44 |

The same pass records the highest builtin functor ID. Skipping builtin
lookups above it helped even when each predicate had a distinct name.
The host was busy during these runs. Without the unused functors,
timings varied across processes. At 16 arities per name, allocations
without those extra functors fell from 659,768 to 645,304 bytes in
Modern and from 650,264 to 630,648 in Strict ISO. Grouping the
signatures by arity instead of by name gave the same allocation results.

A second probe loaded 8,192 facts from source with 16 arities per
name, a different first argument atom in each fact and `x` in the
remaining positions. Four alternating pairs measured the third reload
of a separate one-fact file. Median allocations fell from 1,370,840
to 995,960 bytes in Modern and from 1,361,336 to 981,304 in Strict ISO.
Replacing the entire large file bypassed the estimate. The median
difference there was under 50 bytes in both modes.

With two arities and a shared argument atom, one Strict ISO comparison
showed a 2,976-byte increase. Four more pairs with 12 warmups and
40 measured reloads each gave the same median in every process,
1,149,024 bytes.

Eight alternating pairs of `--measure-reload-gc` runs showed unchanged
median construction, first load and reload allocations across the five
standard workloads. Each build measured 320 fresh and 320 reused engine
reloads per workload.

### Skipping gaps in the predicate table during reload

A host can intern many functors without defining predicates for them.
The validator previously checked every functor ID while copying the
visible signatures. It now searches for the next entry other than the
undefined sentinel and merges the resulting IDs with the distinct
builtin IDs in ascending order. At this stage the validator still
scanned the entire entry table separately to count definitions.

On 2026-12-20, six processes alternated Release builds for 16 paired
batches of three reloads after four warmup batches. The baseline was
`2629e6f` with the preceding shared-name optimization. Both builds ran
on an Apple M4 Max with macOS Arm64 and .NET 10.0.16, tiering off.
Each engine loaded `anchor(x).` and `pick(X) :- anchor(X).` in separate
named texts, then reloaded the second using `ConsultText`. The table
shows median CPU time per reload in milliseconds, before → after.

| Additional host symbols | Modern | Strict ISO |
| --- | ---: | ---: |
| None | 0.510 → 0.510 | 0.486 → 0.474 |
| 65,536 unused IDs after the loaded predicates | 1.017 → 0.527 | 0.980 → 0.478 |
| 65,536 unused IDs before the loaded predicates | 1.031 → 0.533 | 1.011 → 0.511 |
| Same gap followed by a host builtin | 1.028 → 0.534 | 1.024 → 0.507 |
| Same gap followed by 8,192 unary definitions | 1.174 → 1.109 | 1.141 → 1.078 |
| 8,192 adjacent unary definitions | 1.056 → 1.051 | 1.015 → 1.007 |
| Eight unused IDs before each of 8,192 unary definitions | 1.241 → 1.248 | 1.229 → 1.215 |

The largest gains came from skipping a single long gap. Results for
many short gaps varied by process. Median managed allocations were
unchanged in all seven cases and in the five standard workloads across
eight alternating pairs of `--measure-reload-gc` runs.

A separate probe compared 514,458 starting positions against a scalar
scan, including removed definitions and compiled targets. Managed and
NativeAOT runs also agreed on rejection, rollback and successful retry
with 511, 512, 513 and 1,024 distinct builtins in both modes.

### Counting definitions during name estimation

The validator used to count defined entries, optionally walk the
definitions to estimate shared names, then walk them again to copy
signatures. This version chose the sizing pass using the live atom and
functor counts and the replacement length. When a name estimate could
help, that pass returned both the exact definition count and the name
estimate. Otherwise a single count sufficed. Copying still required a
separate walk of the entry table.

On 2026-12-20, Release runs compared this change with `2629e6f` plus
the preceding shared-name and gap-skipping changes on an Apple M4 Max
with macOS Arm64 and .NET 10.0.16, tiering off. A probe isolated the
sizing calculation on reused Modern engines with a one-rule replacement.
Three alternating pairs measured 11 batches per process after three
warmup batches. These are median CPU microseconds per calculation.

| Extra symbols before the loaded predicates | Before | After |
| --- | ---: | ---: |
| 8,192 adjacent unary definitions | 26.17 | 21.71 |
| Eight unused IDs before each of 8,192 unary definitions | 154.90 | 142.23 |
| 65,536 unused IDs followed by 8,192 unary definitions | 50.90 | 29.37 |
| 524,288 unused IDs followed by 8,192 unary definitions | 213.47 | 76.70 |
| 524,288 unused IDs alone | 147.23 | 52.90 |

The probe returned identical capacity estimates for both builds.
The largest gains came from avoiding a separate count across long
gaps. With many unused IDs but few definitions, the upper bound can
also trigger a name estimate that the exact count would have ruled out.

Six processes alternated builds for 16 paired batches of three complete
reloads after four warmup batches. With 524,288 unused IDs followed by
8,192 unary definitions, median CPU time per reload fell from 3.11 to
2.97 ms in Modern and from 3.03 to 2.88 ms in Strict ISO. With eight
unused IDs between definitions, the Strict ISO median rose from 3.50
to 3.69 ms. Repeating only that case in six processes gave 3.41 to
3.36 ms of CPU time, while elapsed time rose from 3.84 to 4.09 ms.
The host was heavily loaded and results varied across processes. These
runs do not establish a general speedup for complete reloads.

Four alternating pairs of `--measure-reload-gc` runs measured 160
fresh and 160 reused engine reloads per workload per build. Median
allocations for construction, first load and reload stayed unchanged
across the five standard workloads.

### Reusing ranges of defined predicates during reload

Replacement validation now records consecutive defined functor IDs as
ranges during sizing. It reuses those ranges for name estimation and
signature copying. The first 64 ranges fit on the stack. The bundled
libraries occupy five ranges in Modern and 61 in Strict ISO.

On 2026-12-20, Release runs compared this change with `2560976` on an
Apple M4 Max with macOS Arm64 and .NET 10.0.16, tiering off. A probe
measured sizing and summed the IDs in copy order on reused Modern
engines. This isolates the walks and excludes symbol registration.
Capacity estimates and ID sums matched. Three alternating pairs of
processes each ran three warmup batches and 11 measured batches.
The table shows median CPU microseconds per operation.

| Layout of 8,192 extra unary definitions | Before | After |
| --- | ---: | ---: |
| Adjacent IDs | 23.13 | 18.06 |
| Eight unused IDs before each definition | 168.20 | 95.50 |
| 65,536 unused IDs before the group | 29.63 | 22.05 |
| 524,288 unused IDs before the group | 90.37 | 50.77 |

For complete one-rule reloads, six processes alternated builds for
16 paired batches of three reloads after four warmup batches. With
524,288 unused IDs followed by 8,192 definitions, median CPU time
fell from 996 to 950 µs in Modern and from 1,001 to 962 µs in Strict
ISO. With the same gap and no extra definitions, both modes used
about 7% less CPU. With eight unused IDs between definitions, the
differences were small and varied in direction across processes.

Four alternating pairs of `--measure-reload-gc` runs measured 160
fresh and 160 reused engine reloads per workload per build. Median
allocations stayed unchanged across the five standard workloads.
Fresh engine reloads of the pricing and text grammar samples initially
took 8% and 6% longer. A repeat alternating builds within each of ten
processes, with 80 measured pairs after 12 warmups, found less than
0.3% difference in median elapsed and CPU times for both samples.

Fragmentation has a first-use allocation cost. In separate processes,
after three small reloads, increasing the Modern program to 64 ranges
added no allocation. At 65 ranges the first reload allocated 2,272
extra bytes. Adding 8,192 isolated definitions cost about 251 KiB
extra in Modern and 256 KiB in Strict ISO on the first reload. The
median of the next 11 reloads matched the baseline in both modes.
Adding 8,192 adjacent definitions incurred no extra allocation.

### Reducing first-reload allocations for isolated definitions

An isolated functor ID now takes one integer in the validation buffer.
Longer runs still take two. When the next run cannot fit, the validator
leaves the first runs on the stack and rents space only for the rest.
The stack budget stays at 512 bytes. Growth of the pooled array still
happens in steps, so the savings depend on the layout.

On 2026-12-20, Release builds compared this change with `3dc306b` on
an Apple M4 Max with macOS Arm64 and .NET 10.0.16, tiering off.
Each process loaded `anchor(x).` and a separate one-rule file
`pick(X) :- anchor(X).`, then reloaded the rule three times. The probe
added unary definitions with eight unused IDs before each one and
measured current-thread allocations during the next `ConsultText`.
The table shows median bytes for that first reload across five pairs
of processes, alternating build order.

| Mode | Isolated definitions | Before | After | Saved |
| --- | ---: | ---: | ---: | ---: |
| Modern | 5,000 | 729,336 | 664,448 | 64,888 |
| Strict ISO | 5,000 | 719,832 | 654,944 | 64,888 |
| Modern | 8,192 | 1,282,720 | 1,086,736 | 195,984 |
| Strict ISO | 8,192 | 1,273,216 | 1,077,232 | 195,984 |

With 8,192 isolated definitions, the difference between the first
reload and the median of the next 11 fell from 262,536 to 66,552 bytes
in both modes. Subsequent median allocations matched the baseline.
With 8,192 adjacent definitions, both builds allocated the same amount
on the first and subsequent reloads.

Four alternating pairs of `--measure-reload-gc` runs showed unchanged
median allocations on all five standard workloads, with 160 fresh and
160 reused engine reloads per workload per build. Six processes also
alternated builds for 16 paired batches of three complete rule reloads
after four warmup batches. With 8,192 isolated definitions, median CPU
time fell 3% in Modern and rose 1% in Strict ISO.

A separate comparison used `887079d`, before the validator began
reusing ranges. With 524,288 unused IDs before 8,192 adjacent definitions,
Modern used less CPU in all six processes, with the median falling
from 3.19 to 2.95 ms. The Strict ISO median fell from 2.96 to 2.93 ms
with mixed results across processes. The host was heavily loaded.

Two apparent slowdowns against `3dc306b` were smaller on repeat.
Pricing reloads initially took 8–12% longer. Alternating builds within
six processes for 80 pairs after 12 warmups narrowed that to 0.5% on
fresh engines and 1.2% on reused engines. With 8,192 definitions sharing
512 names, median CPU time initially rose 10% in Modern and 6% in
Strict ISO. Repeating that workload alone in six processes gave a 1.7%
decrease in both modes. These timings do not establish a general speedup.

### Keeping filled blocks during reload validation

Growing the range buffer used to rent a larger array, copy all earlier
entries and return the smaller array. Validation now keeps filled blocks
and reads their used portions in order. The stack buffer grew from 128
to 144 integers, and an inline list holds up to 27 array references and
their lengths. The first rental holds 16 integers. Each subsequent
request doubles in size. With 8,192 isolated definitions, validation
rented nine blocks of 16 through 4,096 words instead of seven arrays
of 128 through 8,192 words.

On 2026-12-20, Release builds compared this change with `108454b` on
an Apple M4 Max with macOS Arm64 and .NET 10.0.16, tiering off.
Five alternating pairs of processes repeated the preceding one-rule
experiment with eight unused IDs before each extra unary definition.
The table shows median current-thread bytes allocated during the first
reload after adding the definitions.

| Mode | Isolated definitions | Before | After | Saved |
| --- | ---: | ---: | ---: | ---: |
| Modern | 5,000 | 664,576 | 632,304 | 32,272 |
| Strict ISO | 5,000 | 655,072 | 622,800 | 32,272 |
| Modern | 8,192 | 1,086,864 | 1,054,592 | 32,272 |
| Strict ISO | 8,192 | 1,077,360 | 1,045,088 | 32,272 |

The difference between the first reload and the median of the next
11 fell from 66,552 to 34,280 bytes in both modes. Warm allocations
matched the baseline. With 8,192 adjacent definitions, first and
subsequent reloads allocated the same amount in both builds.

Four alternating pairs of `--measure-reload-gc` runs also showed
unchanged median allocations across the five standard workloads,
with 160 fresh and 160 reused engine reloads per workload per build.

A Modern probe isolated sizing and summed the IDs in copy order.
Five alternating process pairs ran 11 measured batches after three
warmups. Capacity estimates and ID sums matched. For 8,192 isolated
definitions, median CPU time fell from 88.7 to 78.3 µs with eight
unused IDs between definitions and from 116.3 to 108.9 µs with
one to 16 unused IDs chosen with seed 2171. With adjacent definitions
the median rose from 16.6 to 18.5 µs.

For complete one-rule reloads, six processes alternated builds for
16 paired batches of three reloads after four warmups. With eight
unused IDs between definitions, median CPU time fell 0.2% in Modern
and rose 0.8% in Strict ISO. A repeat with 40 paired batches after
six warmups showed decreases of 0.7% and 0.8% respectively. With
irregular gaps the repeat showed decreases of 1.4% and 0.1%.
The results varied across processes. The reliable improvement here
was the reduction in first-reload allocations.

### Reducing stack use during signature copying

The range snapshot previously stored a reference and a length for each
of 27 possible pooled blocks. Only the last block needs a full length.
A bit per preceding block records whether it has one unused word. Tests
cover full blocks, short blocks and both alternating patterns.

On 2026-12-20, Release builds compared this representation with the
preceding segmented version on top of `108454b` on an Apple M4 Max,
macOS Arm64 and .NET 10.0.16. Running `--measure-consult` with
`DOTNET_TieredCompilation=0` and
`DOTNET_JitDisasm='*CopyValidationSignatures*'` shows the
optimized method's stack reservation. The fixed frame fell from 608
to 416 bytes. Both builds also reserved 576 bytes for the initial
144 words. The total for this method fell from 1,184 to 992 bytes,
a reduction of 192 bytes (16%). These figures exclude callees and
depend on the architecture and JIT.

Five alternating pairs repeated the preceding allocation experiment.
The first reload still allocated 34,280 bytes more than the median
of the next 11 with 5,000 or 8,192 isolated definitions in both modes.
With 8,192 adjacent definitions there was no first-use difference.
Four alternating pairs of `--measure-reload-gc` runs also showed
unchanged median allocations across all five standard workloads.

Six processes alternated builds for 16 paired batches of three complete
reloads after four warmups. With 8,192 isolated definitions separated by
eight unused IDs, median CPU time rose 1.1% in Modern and fell 0.2% in
Strict ISO. Repeating with 40 paired batches after six warmups gave
decreases of 0.3% and 0.4% respectively. Timing varied across processes.
The measured benefit is the smaller stack frame.

## Local before/after evidence

Measured on 2026-11-01, Apple M4 Max, macOS Arm64, .NET SDK 10.0.403 / runtime 10.0.14,
BenchmarkDotNet 0.15.8 ShortRun. The baseline was release commit `5913d62` in a separate worktree
with only the new measurement fixtures and symbol-count instrumentation added. Candidate runs
used another worktree to avoid unrelated scratch projects during BenchmarkDotNet discovery.

| Workload | Before mean | After mean | Before allocation | After allocation |
|---|---:|---:|---:|---:|
| Compare integers | 13.24 ns | 2.97 ns | 136 B | 0 B |
| Compare atoms | 15.41 ns | 3.52 ns | 136 B | 0 B |
| Compare finite compounds | 37.74 ns | 20.76 ns | 304 B | 0 B |
| Compare cycles | 39.97 ns | 24.08 ns | 304 B | 0 B |
| Typed host call, two integers | 29.12 ns | 23.32 ns | 208 B | 0 B |
| Sort 1,024 integers | 495.17 us | 312.12 us | 1,607.17 KB | 50.61 KB |
| Keysort 1,024 integer keys | 457.35 us | 326.65 us | 1,469.21 KB | 48.52 KB |
| Sort 1,024 compound keys | 759.06 us | 583.45 us | 2,888.94 KB | 50.61 KB |
| Keysort 1,024 compound keys | 702.17 us | 589.26 us | 2,639.09 KB | 48.52 KB |

The 4,096-clause bound lookup measurements use the last integer key and an absent integer key.
Every entry below measured zero warmed allocation:

| Backend | Before hit | After hit | Before miss | After miss |
|---|---:|---:|---:|---:|
| Bytecode | 1,812.38 ns | 33.62 ns | 1,714.28 ns | 35.18 ns |
| Generated C# | 505,930 ns | 43.81 ns | 459,158 ns | 35.87 ns |
| Direct IL | 1,792.10 ns | 42.05 ns | 1,757.66 ns | 34.87 ns |

Full scans of 4,096 clauses measured 70.95 us on bytecode, 656.86 us on generated C#, and
421.96 us on direct IL. These scans still expose compiled dispatch overhead. Indexing does not
remove the need to visit all solutions. Large compiled-table baselines had substantial timing
variance; the exact speedup factor is not a regression threshold.

A later baseline recheck measured naive reverse at 20.35 us, countdown at 542.23 us, and the
20-fact backtracking workload at 550.9 ns, versus candidate means of 20.75 us, 546.57 us,
and 565.2 ns. All remained allocation-free. These small timing differences do not establish a
core-engine speedup; they include possible reset/index bookkeeping costs and host variation.

### Initial clause-record collection measurements

In the initial comparison, before code/constant reuse, each of ten rounds minted 1,000 new values, with full GC and live-fact lookup measurements
between rounds. After 10,000 assert/retract pairs, both versions still had one live clause:

| Dynamic workload, final round | Before | After |
|---|---:|---:|
| Linked clause records | 10,001 | 1 |
| Retained managed bytes | 18,343,952 | 2,738,704 |
| Process working-set bytes | 69,386,240 | 58,720,256 |
| Average live-fact lookup including reset | 64,511 ns | 174 ns |
| Bytecode words | 96,484 | 96,484 |

The code stream started at 26,484 words. Its equal growth in both versions is the remaining
append-only limitation at that stage. The subsequent code-reclamation measurements below address
private dynamic emission while preserving pinned addresses.
The profile returns to the host between batches. An indefinitely active old call can still delay
record reclamation.

Numeric/text churn retained another 10,000 interned values in both versions. Candidate retained
managed growth was about 0.78 MiB for floats, 1.96 MiB for big integers, 1.53 MiB for rationals,
and 1.23 MiB for text. These totals include table capacity and runtime effects; they are not
per-value size contracts. The float table began with one constant and ended with 10,001 values;
the text table grew from 605 to 10,605 entries. Big-integer and rational tables grew from zero
to 10,000 entries. This is observable lifetime behavior, not a claim of bounded memory.

## Private dynamic code and constant reuse

A subsequent comparison used commit `2b84f7a` (record collection already enabled) as its baseline.
Both versions ran the extended profile, with only a constant-count getter added to the baseline
for instrumentation. Each experiment ran 30 batches of 1,000 unique fixnums over a bounded
predicate set. All three candidate `--verify-storage` runs passed.

| Workload after 30,000 assertions | Baseline code words | Candidate code words | Baseline constant slots | Candidate constant slots |
|---|---:|---:|---:|---:|
| Facts | 236,484 | 26,484 | 30,197 | 197 |
| Rules with conditional bodies | 896,519 | 26,519 | 60,199 | 199 |
| Facts with retained reader, released at round 16 | 236,484 | 26,484 | 30,197 | 197 |

Fact churn retained 3,349,832 managed bytes on the baseline and 2,309,888 on the candidate.
Conditional-rule churn retained 6,732,344 versus 2,410,384 bytes. After warmup, candidate code
and constant high-water marks and array capacities stayed fixed; process/GC/JIT measurements have
additional variation. Assertion still allocates syntax and detached clause objects: the final
fact batch allocated 1,920,000 bytes before and 1,952,000 after, including ownership metadata.
Reclamation reduces retained memory rather than eliminating compilation allocation.

The held-reader run deliberately allowed storage to grow while its old generation was protected.
After release, the candidate returned to its original code/constant append positions and stayed
there. Its arrays retained the peak capacity reached while the reader was active. Memory is bounded
by peak live/protected allocations and fragmentation, rather than by total historical assertions,
for this private dynamic storage and bounded workload. An indefinitely retained generation can
still require unbounded retention.

The separate `--verify-memory` experiments each ran 100,000 unique assertions in 100 batches.
Both passed the 64 KiB tolerance after ten warmup batches. Fact churn ranged from 2,299,672 to
2,310,560 managed bytes (10,888 bytes of variation); rule churn ranged from 2,332,600 to
2,335,312 (2,712 bytes). Code/constant append positions and capacities also stayed fixed. These
checks isolate engine retention from the OS-process sampling and per-round logging in the
full CSV profile.

A core ShortRun comparison against the same baseline remained allocation-free on all six cases.
Naive reverse measured 20.91 us before and 21.20 us after; countdown 565.99 us and 575.52 us;
the 20-fact scan 558.9 ns and 560.5 ns; typed host calls 24.47 ns and 22.64 ns. These indicative
timings do not establish a core speedup or a tight regression threshold.

## Limits and interpretation

ShortRun has one launch and three measured iterations. Treat its timing as indicative evidence;
do not use these means as tight regression thresholds. Recheck with repeated, interleaved baseline
and candidate runs before attributing small timing differences to a change.

Atomic comparison and warmed finite/cyclic compound comparison avoid traversal-scratch allocation.
Arbitrary-precision numeric comparison can still allocate intermediate big-integer products.
Sorting continues to allocate its element and result buffers. Index buckets add installation-time
memory proportional to the clause count in exchange for faster bound selection; scanning all
solutions still requires work proportional to the number of clauses.

Dynamic collection releases dead clause records and detached terms only after the oldest retained
top-level call no longer protects them. Private dynamic bytecode/constants are reused at that same
barrier. Static code, public/custom compilation results, host goals, compiled blocks and interned
text/numeric values retain their existing program lifetime. Long-running hosts processing unbounded
input therefore need [bounded engine lifetimes](../dotnet-integration.md#engine-lifetime-and-memory).

## Validation

On the final implementation including code/constant reuse, `just check` passed: CSharpier checked 358 files, the strict docs
build passed, the solution built with zero warnings/errors, and 3,621 tests passed with 285
opt-in skips. The default gate does not execute NativeAOT tests.

After building `src/DotProlog.Build.Tasks` in Release, these additional commands passed on
macOS Arm64, with zero skips:

```sh
MSBUILDDISABLENODEREUSE=1 DOTPROLOG_RUN_AOT_TESTS=1 dotnet test --project tests/Integration -c Release -- --filter-class Integration.Tests.NativeAotAcceptanceTests
MSBUILDDISABLENODEREUSE=1 DOTPROLOG_RUN_AOT_TESTS=1 dotnet test --project tests/Integration -c Release -- --filter-class Integration.Tests.DirectIlCompilerTests
```

The first ran four native acceptance tests, including StrictIso and Modern generated/consulted
execution, runtime updates, and the 763-case independent ISO corpus. The second published and ran
direct IL without its source or managed assemblies. The acceptance sample additionally exercises
five batches of 128 unique assert/retract pairs, verifies stable code/constant storage and a saved
host-compiled goal, and exercises stable compound-key sorting, cyclic comparison, and span-based
host calls. Publish checks reject product trim/AOT warnings.

These results verify the current host. Other operating systems and the broader opt-in SDK,
package-release, SWI differential and external compiled-conformance matrices were not rerun here.
