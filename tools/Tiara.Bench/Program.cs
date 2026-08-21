using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Tiara.App;
using Tiara.Core;

namespace Tiara.Bench;

/// <summary>
/// Step 21's committed benchmark harness: Stopwatch-based measurements of the game's
/// hot paths. Run it as
/// <c>dotnet run -c Release --project tools/Tiara.Bench/Tiara.Bench.csproj [-- filter]</c>
/// where <c>filter</c> is a case-insensitive substring of a bench group
/// (dict / find / tryswap / hint / tileat / render / anim); no filter runs everything.
/// Core benches run inline; the WPF benches run on a dedicated STA thread with a live
/// dispatcher and an off-screen shown window (so WPF animation clocks really tick).
/// </summary>
internal static class Program
{
    private static readonly string RepoRoot = FindRepoRoot();

    /// <summary>Seed shared by every bench so numbers are comparable across runs.</summary>
    private const int Seed = 20260817;

    /// <summary>Accumulates trivial results so no measured call is dead code.</summary>
    private static long _observed;

    [STAThread]
    private static int Main(string[] args)
    {
        var filter = args.FirstOrDefault() ?? string.Empty;
        Console.WriteLine($"Tiara.Bench — {RuntimeInformation.OSDescription} / {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"Repo root: {RepoRoot}");
        Console.WriteLine($"Word lists: game={CountLines("words-game.txt")} 10k={CountLines("words-10k.txt")} full={CountLines("words-full.txt")}");
        Console.WriteLine();

        if (Matches(filter, "dict"))
            BenchDictionaryBuild();
        if (Matches(filter, "find"))
            BenchWordFinderSwaps();
        if (Matches(filter, "tryswap"))
            BenchTrySwapCascade();
        if (Matches(filter, "hint"))
            BenchFindAnyValidSwap();
        if (Matches(filter, "smartdrop"))
            BenchSmartDrop();

        if (Matches(filter, "tileat") || Matches(filter, "render") || Matches(filter, "anim"))
            RunWpfBenches(filter);

        return 0;
    }

    private static bool Matches(string filter, string name) =>
        string.IsNullOrEmpty(filter) || name.Contains(filter, StringComparison.OrdinalIgnoreCase);

    private static string CountLines(string file)
    {
        var path = Path.Combine(RepoRoot, "data", file);
        long lines = 0;
        using (var reader = new StreamReader(path))
        {
            while (reader.ReadLine() is not null)
                lines++;
        }

        return $"{lines:N0}";
    }

    // ---- DictionaryService build ----------------------------------------------

    /// <summary>
    /// DictionaryService construction (file read + normalization + trie build) for the
    /// shipped game, 10k and full lists. One warmup build, then measured builds.
    /// </summary>
    private static void BenchDictionaryBuild()
    {
        Header("DictionaryService build");
        foreach (var file in new[] { "words-game.txt", "words-10k.txt", "words-full.txt" })
        {
            var path = Path.Combine(RepoRoot, "data", file);
            var warm = new DictionaryService(path); // warmup (JIT, file cache, GC arena)
            var times = new List<double>();
            const int iterations = 3;
            for (var i = 0; i < iterations; i++)
            {
                var sw = Stopwatch.StartNew();
                var dict = new DictionaryService(path);
                sw.Stop();
                if (dict.Count != warm.Count)
                    throw new InvalidOperationException("word count drifted between builds");
                times.Add(sw.Elapsed.TotalMilliseconds);
            }

            Console.WriteLine($"  {file,-16} words {warm.Count,8:N0}  maxDepth {warm.Trie.MaxDepth,2}  {Stats.Describe(times)}");
        }
    }

    // ---- WordFinder: all 112 adjacent-swap searches ------------------------------

    /// <summary>
    /// The engine's dead-board/hint hot loop: every orthogonally adjacent pair on a
    /// seeded board, each swapped, searched through both cells, and reverted —
    /// exactly what <c>GameEngine.HasAnyValidSwap</c>/<c>FindAnyValidSwap</c> do per
    /// pair. Two shapes: the default 8×8 board against the shipped game and full
    /// lists, and a 20×20 board against a short-word list (the game list cut to ≤ 5
    /// letters — a maxDepth-bound trie, where start bounding pays on big boards).
    /// One warmup batch, then measured batches.
    /// </summary>
    private static void BenchWordFinderSwaps()
    {
        Header("WordFinder — all adjacent-swap searches");
        foreach (var file in new[] { "words-game.txt", "words-full.txt" })
        {
            var finder = new WordFinder(new DictionaryService(Path.Combine(RepoRoot, "data", file)).Trie);
            var cfg = GameConfig.Default with { BoardSize = 8, MinWordLength = 5, Seed = Seed };
            var board = new BoardGenerator().Generate(cfg, new StandardRandom(Seed));
            var pairs = AdjacentPairs(board.Size);
            if (pairs.Count != 112)
                throw new InvalidOperationException($"expected 112 adjacent pairs, got {pairs.Count}");

            SearchBatch(finder, board, pairs, cfg.MinWordLength); // warmup
            var times = new List<double>();
            const int iterations = 5;
            for (var i = 0; i < iterations; i++)
                times.Add(SearchBatch(finder, board, pairs, cfg.MinWordLength));

            Console.WriteLine($"  8x8  {file,-16} {Stats.Describe(times)} per 112-swap batch");
        }

        // The maxDepth-bound shape: short words only, on the biggest legal board —
        // far starts are provably unreachable and get skipped before any trie walking.
        var shortTrie = Trie.Build(
            File.ReadLines(Path.Combine(RepoRoot, "data", "words-game.txt")).Where(w => w.Length is >= 3 and <= 5));
        var shortFinder = new WordFinder(shortTrie);
        var bigCfg = GameConfig.Default with { BoardSize = 20, MinWordLength = 3, Seed = Seed };
        var bigBoard = new BoardGenerator().Generate(bigCfg, new StandardRandom(Seed));
        var bigPairs = AdjacentPairs(bigBoard.Size);
        if (bigPairs.Count != 760)
            throw new InvalidOperationException($"expected 760 adjacent pairs, got {bigPairs.Count}");

        SearchBatch(shortFinder, bigBoard, bigPairs, bigCfg.MinWordLength); // warmup
        var bigTimes = new List<double>();
        for (var i = 0; i < 5; i++)
            bigTimes.Add(SearchBatch(shortFinder, bigBoard, bigPairs, bigCfg.MinWordLength));
        Console.WriteLine($"  20x20 short (≤5)   words {shortTrie.Count,6:N0}  maxDepth {shortTrie.MaxDepth}  {Stats.Describe(bigTimes)} per 760-swap batch");
    }

    private static double SearchBatch(WordFinder finder, Board board, List<((int Row, int Col) A, (int Row, int Col) B)> pairs, int minLength)
    {
        var words = 0;
        var sw = Stopwatch.StartNew();
        foreach (var (a, b) in pairs)
        {
            board.Swap(a, b);
            words += finder.FindWords(board, new[] { a, b }, minLength).Count;
            board.RevertSwap(a, b);
        }

        sw.Stop();
        _observed += words;
        return sw.Elapsed.TotalMilliseconds;
    }

    private static List<((int Row, int Col) A, (int Row, int Col) B)> AdjacentPairs(int size)
    {
        var pairs = new List<((int, int), (int, int))>();
        for (var row = 0; row < size; row++)
        {
            for (var col = 0; col < size; col++)
            {
                if (col + 1 < size)
                    pairs.Add(((row, col), (row, col + 1)));
                if (row + 1 < size)
                    pairs.Add(((row, col), (row + 1, col)));
            }
        }

        return pairs;
    }

    // ---- Full TrySwap incl. cascade ----------------------------------------------

    /// <summary>
    /// The whole move pipeline — anchor search, removal, gravity, spawn, mutation,
    /// combo waves — as ms per move over a seeded soak (dead boards shuffled).
    /// </summary>
    private static void BenchTrySwapCascade()
    {
        Header("GameEngine.TrySwap incl. cascade (game dict, 8x8 default config)");
        var cfg = GameConfig.Default with { Seed = Seed };
        var engine = ComposeEngine(cfg, "words-game.txt");

        PlayMoves(engine, 10); // warmup
        const int moves = 300;
        var (times, words, waves) = PlayMoves(engine, moves);
        Console.WriteLine($"  {Stats.Describe(times)} per move over {moves} moves ({words} words, {waves} combo waves)");
    }

    private static (List<double> Times, int Words, int Waves) PlayMoves(GameEngine engine, int count)
    {
        var times = new List<double>(count);
        var words = 0;
        var waves = 0;
        for (var i = 0; i < count; i++)
        {
            var sw = Stopwatch.StartNew();
            var events = engine.FindAnyValidSwap() is { } swap
                ? engine.TrySwap(swap.A, swap.B)
                : engine.Shuffle();
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
            foreach (var evt in events)
            {
                if (evt is MoveFinished { Result: var result })
                {
                    words += result.WordsFormed;
                    waves += result.ComboDepth;
                }
            }
        }

        return (times, words, waves);
    }

    // ---- FindAnyValidSwap ---------------------------------------------------------

    /// <summary>The Hint command / dead-board check: 100 calls on a live mid-game board.</summary>
    private static void BenchFindAnyValidSwap()
    {
        Header("GameEngine.FindAnyValidSwap (game dict, 8x8 default config)");
        var cfg = GameConfig.Default with { Seed = Seed };
        var engine = ComposeEngine(cfg, "words-game.txt");
        PlayMoves(engine, 50); // warmup + a mid-game board

        engine.FindAnyValidSwap(); // JIT warmup
        var times = new List<double>();
        const int iterations = 100;
        for (var i = 0; i < iterations; i++)
        {
            var sw = Stopwatch.StartNew();
            engine.FindAnyValidSwap();
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }

        Console.WriteLine($"  {Stats.Describe(times)} per call");
    }

    // ---- Smart drop planner (Step 26) ---------------------------------------------

    /// <summary>
    /// The smart-drop budgets from docs/SMART-DROP.md §8: a 7×7 refill at the
    /// 6-letter benchmark must stay ≤ 100 ms, hunting 15-letter words ≤ 1 s; the
    /// 4×4 case reports quality (longest word after a luck-1 refill, plus how often
    /// the refill hosts a 6+ word) next to its time.
    /// </summary>
    private static void BenchSmartDrop()
    {
        Header("SmartDropPlanner (game dict)");
        var trie = new DictionaryService(Path.Combine(RepoRoot, "data", "words-game.txt")).Trie;
        var planner = new SmartDropPlanner(trie);
        _observed += trie.Count;

        BenchSpawnCase(planner, trie, size: 7, maxWordLength: 6, runs: 30, expectMs: 100, label: "7x7, 6-letter benchmark");
        BenchSpawnCase(planner, trie, size: 7, maxWordLength: 15, runs: 20, expectMs: 1000, label: "7x7, 15-letter hunt");
        BenchSpawnCase(planner, trie, size: 4, maxWordLength: 15, runs: 40, expectMs: 1000, label: "4x4, 15-letter hunt");
        BenchSeeding(planner, trie);
    }

    private static void BenchSpawnCase(
        SmartDropPlanner planner, Trie trie, int size, int maxWordLength, int runs, double expectMs, string label)
    {
        var bag = new LetterBag(GameConfig.Default.Letters);
        var times = new List<double>(runs);
        var longest = 0;
        var sixPlus = 0;
        var seed = Seed;

        for (var i = 0; i < runs + 3; i++) // 3 warmups
        {
            var board = PunchBenchHoles(size, bag, seed++);
            var ctx = new DropContext(new StandardRandom(seed++), 1.0, 5, true, null, bag, maxWordLength);
            var sw = Stopwatch.StartNew();
            var plan = planner.PlanSpawn(board, ctx);
            sw.Stop();

            var id = board.NextTileId;
            foreach (var planned in plan)
                board[planned.Row, planned.Col] = new Tile(id++, planned.Letter);

            var quality = LongestWordOn(board, trie);
            if (i >= 3)
            {
                times.Add(sw.Elapsed.TotalMilliseconds);
                longest = Math.Max(longest, quality);
                if (quality >= 6)
                    sixPlus++;
            }
        }

        Console.WriteLine(
            $"  {label,-26} {Stats.Describe(times)}  | longest {longest}, 6+ in {sixPlus}/{runs} refills (budget {expectMs:F0} ms)");
    }

    private static void BenchSeeding(SmartDropPlanner planner, Trie trie)
    {
        var bag = new LetterBag(GameConfig.Default.Letters);
        var times = new List<double>();
        var longest = 0;

        for (var i = 0; i < 12 + 2; i++) // 2 warmups
        {
            var ctx = new DropContext(new StandardRandom(Seed + i), 1.0, 5, true, null, bag);
            var sw = Stopwatch.StartNew();
            var grid = planner.PlanBoardLetters(8, ctx);
            sw.Stop();

            var board = new Board(8);
            var id = 0;
            for (var row = 0; row < 8; row++)
            {
                for (var col = 0; col < 8; col++)
                    board[row, col] = new Tile(id++, grid[row, col]);
            }

            board.NextTileId = id;
            if (i >= 2)
            {
                times.Add(sw.Elapsed.TotalMilliseconds);
                longest = Math.Max(longest, LongestWordOn(board, trie));
            }
        }

        Console.WriteLine($"  8x8 seeding, luck 1          {Stats.Describe(times)}  | longest {longest}");
    }

    /// <summary>A realistic mid-game shape: 8 holes punched as column-top clusters on a bag-filled board.</summary>
    private static Board PunchBenchHoles(int size, LetterBag bag, int seed)
    {
        var rng = new StandardRandom(seed);
        var board = new Board(size);
        var id = 0;
        for (var row = 0; row < size; row++)
        {
            for (var col = 0; col < size; col++)
                board[row, col] = new Tile(id++, bag.Draw(rng));
        }

        board.NextTileId = id;
        foreach (var (col, depth) in new[] { (size / 2, 3), (size / 2 + 1, 2), (size / 2 + 2, 2), (size / 2 + 3, 1) })
        {
            for (var row = 0; row < Math.Min(depth, size); row++)
                board[row, Math.Min(col, size - 1)] = null;
        }

        return board;
    }

    /// <summary>Longest trail-rule word on the board — the bench's quality oracle.</summary>
    private static int LongestWordOn(Board board, Trie trie)
    {
        var best = 0;
        var visited = new bool[board.Size, board.Size];
        var letters = new char[board.Size * board.Size];

        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
            {
                if (board[row, col] is not { } tile || !trie.TryWalk(trie.Root, tile.Letter, out var start))
                    continue;

                visited[row, col] = true;
                letters[0] = char.ToLowerInvariant(tile.Letter);
                best = Math.Max(best, Solve(board, trie, row, col, start!, 1, letters, visited));
                visited[row, col] = false;
            }
        }

        _observed += best;
        return best;
    }

    private static int Solve(
        Board board, Trie trie, int row, int col, TrieNode node, int depth, char[] letters, bool[,] visited)
    {
        var best = node.IsWord && depth >= 5 ? depth : 0;
        if (depth >= trie.MaxDepth)
            return best;

        for (var dr = -1; dr <= 1; dr++)
        {
            for (var dc = -1; dc <= 1; dc++)
            {
                if (dr == 0 && dc == 0)
                    continue;

                var (r, c) = (row + dr, col + dc);
                if (r < 0 || r >= board.Size || c < 0 || c >= board.Size || visited[r, c])
                    continue;

                if (board[r, c] is not { } tile || !trie.TryWalk(node, tile.Letter, out var next))
                    continue;

                visited[r, c] = true;
                letters[depth] = char.ToLowerInvariant(tile.Letter);
                best = Math.Max(best, Solve(board, trie, r, c, next!, depth + 1, letters, visited));
                visited[r, c] = false;
            }
        }

        return best;
    }

    // ---- WPF benches ----------------------------------------------------------------

    /// <summary>
    /// Runs the WPF benches on a dedicated STA thread: a
    /// <see cref="DispatcherSynchronizationContext"/> is installed so async
    /// continuations land on the dispatcher, an off-screen window is shown (so WPF
    /// animation clocks tick), and the dispatcher pumps until the bench body finishes.
    /// </summary>
    private static void RunWpfBenches(string filter)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            try
            {
                var body = RunWpfBenchesAsync(filter);
                body.ContinueWith(
                    t =>
                    {
                        if (t.IsFaulted)
                            failure = t.Exception;
                        dispatcher.BeginInvokeShutdown(DispatcherPriority.SystemIdle);
                    },
                    TaskScheduler.FromCurrentSynchronizationContext());
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                failure ??= ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw failure;
    }

    private static async Task RunWpfBenchesAsync(string filter)
    {
        using var bench = new WpfBench(RepoRoot, Seed);
        if (Matches(filter, "tileat"))
            await bench.BenchTileAtAsync();
        if (Matches(filter, "render"))
            bench.BenchRenderBoard();
        if (Matches(filter, "anim"))
            await bench.BenchAnimatedMoveAsync();
    }

    private static void Header(string title) => Console.WriteLine($"== {title}");

    private static GameEngine ComposeEngine(GameConfig cfg, string wordList)
    {
        var finder = new WordFinder(new DictionaryService(Path.Combine(RepoRoot, "data", wordList)).Trie);
        return new GameEngine(cfg, finder, new StandardRandom(cfg.Seed ?? Seed));
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Tiara.sln")))
                return dir.FullName;
        }

        throw new InvalidOperationException($"Could not find the repo root above '{AppContext.BaseDirectory}'.");
    }
}

/// <summary>min / median / max of sampled milliseconds.</summary>
internal static class Stats
{
    public static string Describe(List<double> ms)
    {
        var sorted = ms.OrderBy(x => x).ToList();
        return $"min {sorted[0],8:F2} ms | median {Median(sorted),8:F2} ms | max {sorted[^1],8:F2} ms";
    }

    public static double Median(List<double> sorted) => sorted.Count % 2 == 1
        ? sorted[sorted.Count / 2]
        : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
}

/// <summary>The WPF-side benches: one off-screen shown window owning a BoardControl.</summary>
internal sealed class WpfBench : IDisposable
{
    private readonly string _repoRoot;
    private readonly int _seed;
    private readonly Window _window;
    private readonly BoardControl _board = new();

    public WpfBench(string repoRoot, int seed)
    {
        _repoRoot = repoRoot;
        _seed = seed;
        _window = new Window
        {
            Content = _board,
            Title = "Tiara.Bench (off-screen)",
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -3000, // off-screen but shown, so WPF animation clocks tick
            Top = 100,
            Width = 1200,
            Height = 1400,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        _window.Show();
    }

    /// <summary>
    /// BoardControl.TileAt — the AnimationPlayer's per-swap lookup — measured at rest
    /// and during a live playback. One sweep = TileAt over every cell of the board.
    /// The mid-playback loop interleaves sweeps with dispatcher pumping
    /// (<see cref="PumpWhile"/>) so the animation genuinely advances.
    /// </summary>
    public async Task BenchTileAtAsync()
    {
        Console.WriteLine("== BoardControl.TileAt (all-cell sweep)");
        foreach (var size in new[] { 8, 20 })
        {
            var engine = Compose(size);
            _board.RenderBoard(engine.Board);

            Sweep(size); // warmup
            var times = new List<double>();
            const int iterations = 200;
            for (var i = 0; i < iterations; i++)
                times.Add(Sweep(size));
            times.Sort();
            var perSweep = times[iterations / 2];
            var perLookupUs = perSweep * 1000.0 / (size * size);
            Console.WriteLine($"  N={size,2} at rest      median {perSweep,8:F3} ms/sweep ({perLookupUs,7:F2} us/lookup)  [{iterations} sweeps]");

            var playback = NextPlayback(engine);
            var sw = Stopwatch.StartNew();
            long sweeps = 0;
            await PumpWhile(playback, () =>
            {
                sweeps++;
                Sweep(size);
            });
            sw.Stop();
            Console.WriteLine($"  N={size,2} mid-playback {sweeps * size * size / Math.Max(sw.Elapsed.TotalSeconds, 0.001),8:N0} lookups/s over {sw.Elapsed.TotalMilliseconds,6:F0} ms of playback");
        }
    }

    private double Sweep(int size)
    {
        var sw = Stopwatch.StartNew();
        for (var row = 0; row < size; row++)
        {
            for (var col = 0; col < size; col++)
                _board.TileAt(row, col);
        }

        sw.Stop();
        return sw.Elapsed.TotalMilliseconds;
    }

    /// <summary>RenderBoard — the wholesale re-render (restart/shuffle/settings) — N=8 and N=20.</summary>
    public void BenchRenderBoard()
    {
        Console.WriteLine("== BoardControl.RenderBoard");
        foreach (var size in new[] { 8, 20 })
        {
            var engine = Compose(size);
            _board.RenderBoard(engine.Board);

            var times = new List<double>();
            const int iterations = 50;
            for (var i = 0; i < iterations; i++)
            {
                var sw = Stopwatch.StartNew();
                _board.RenderBoard(engine.Board);
                sw.Stop();
                times.Add(sw.Elapsed.TotalMilliseconds);
            }

            Console.WriteLine($"  N={size,2} {Stats.Describe(times)} per render ({iterations} iterations)");
        }
    }

    /// <summary>One full animated move at the default timings, wall-clock, on a shown window.</summary>
    public async Task BenchAnimatedMoveAsync()
    {
        Console.WriteLine("== One animated move wall-clock (default timings)");
        var engine = Compose(8);
        _board.RenderBoard(engine.Board);
        await PumpWhile(Task.CompletedTask, () => { }); // let the first render/layout settle
        await Task.Delay(100);

        var times = new List<double>();
        const int moves = 10;
        for (var i = 0; i < moves; i++)
        {
            var playback = NextPlayback(engine);
            var sw = Stopwatch.StartNew();
            await playback;
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
            await Task.Delay(50); // let popups retire between moves
        }

        Console.WriteLine($"  {Stats.Describe(times)} per animated move ({moves} moves)");
    }

    /// <summary>Starts the playback of the next real move (default timings) and returns the in-flight task.</summary>
    private Task NextPlayback(GameEngine engine)
    {
        var events = engine.FindAnyValidSwap() is { } swap
            ? engine.TrySwap(swap.A, swap.B)
            : engine.Shuffle();
        return _board.Player.PlayAsync(events);
    }

    /// <summary>
    /// Pumps the dispatcher while <paramref name="task"/> is in flight, running
    /// <paramref name="step"/> once per dispatcher pass at Background priority — the
    /// step shares the thread with the animation ticks (everything above Background
    /// priority, including Render, is processed first each pass).
    /// </summary>
    private static async Task PumpWhile(Task task, Action step)
    {
        while (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!task.IsCompleted)
                    step();
                frame.Continue = false;
            }));
            Dispatcher.PushFrame(frame);
        }

        await task; // propagate a playback failure, if any
    }

    private GameEngine Compose(int size)
    {
        var cfg = GameConfig.Default with { BoardSize = size, Seed = _seed };
        var finder = new WordFinder(new DictionaryService(Path.Combine(_repoRoot, "data", "words-game.txt")).Trie);
        return new GameEngine(cfg, finder, new StandardRandom(_seed));
    }

    public void Dispose() => _window.Close();
}
