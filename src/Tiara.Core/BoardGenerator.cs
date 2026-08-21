namespace Tiara.Core;

/// <summary>
/// Fills boards by sampling letters from the weighted <see cref="GameConfig.Letters"/>
/// alphabet, and shuffles existing boards while preserving their letter multiset.
/// Deterministic given the injected <see cref="IRandom"/>.
/// </summary>
public sealed class BoardGenerator
{
    /// <summary>
    /// Creates a fully populated <paramref name="cfg"/>.BoardSize board: tile ids
    /// 0..N²-1 in row-major order and <see cref="Board.NextTileId"/> = N².
    /// Throws <see cref="ConfigException"/> when the config is invalid.
    /// </summary>
    public Board Generate(GameConfig cfg, IRandom rng)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(rng);
        cfg.Validate();

        // Every character occurrence in cfg.Letters is one weight slot, so a uniform
        // roll over the string picks letter i with probability count_i / total —
        // exactly the weighted distribution the config describes.
        var letters = cfg.Letters;
        var board = new Board(cfg.BoardSize);
        var id = 0;
        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
                board[row, col] = new Tile(id++, letters[rng.Next(letters.Length)]);
        }

        board.NextTileId = id;
        return board;
    }

    /// <summary>
    /// The luck-biased variant (Step 26): letters come from the smart-drop planner's
    /// seeded layout (template words laid along rule-legal paths, n-gram filler
    /// elsewhere) instead of the plain weighted roll. The id contract is identical to
    /// <see cref="Generate"/> — row-major 0..N²-1 — so both engines treat the two
    /// generators interchangeably. Path rules are the caller's game rules, so seeded
    /// words are findable under the mode being played.
    /// </summary>
    public Board GenerateSeeded(
        GameConfig cfg, IRandom rng, SmartDropPlanner planner, double luck,
        bool allowDiagonals, int? maxBends)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(planner);
        cfg.Validate();

        var ctx = new DropContext(rng, luck, cfg.MinWordLength, allowDiagonals, maxBends, new LetterBag(cfg.Letters));
        var letters = planner.PlanBoardLetters(cfg.BoardSize, ctx);

        var board = new Board(cfg.BoardSize);
        var id = 0;
        for (var row = 0; row < board.Size; row++)
        {
            for (var col = 0; col < board.Size; col++)
                board[row, col] = new Tile(id++, letters[row, col]);
        }

        board.NextTileId = id;
        return board;
    }

    /// <summary>
    /// Reassigns the letters of all non-empty cells randomly (Fisher–Yates over the
    /// current letter list), keeping every tile's id and position and the board's
    /// letter multiset; empty cells stay empty. Used by the UI Shuffle button.
    /// </summary>
    public void Shuffle(Board board, IRandom rng)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(rng);

        var cells = board.Cells.ToList();
        var letters = cells.Select(c => c.Tile.Letter).ToArray();

        for (var i = letters.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (letters[i], letters[j]) = (letters[j], letters[i]);
        }

        for (var i = 0; i < cells.Count; i++)
            board[cells[i].Row, cells[i].Col] = cells[i].Tile with { Letter = letters[i] };
    }
}
