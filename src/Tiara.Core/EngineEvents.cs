namespace Tiara.Core;

/// <summary>
/// Marker interface implemented by every engine event, so consumers (the UI, tests)
/// can hold a move's log as <c>IReadOnlyList&lt;IEngineEvent&gt;</c> and switch on the
/// concrete record types. This is a typed refinement of the plan's
/// <c>IReadOnlyList&lt;object&gt;</c> — any <see cref="IEngineEvent"/> list is also a
/// valid object list, just safer to consume.
/// </summary>
public interface IEngineEvent
{
}

/// <summary>A board coordinate (row 0 = top, col 0 = left) carried by the swap events.</summary>
/// <remarks>
/// A <c>readonly record struct</c> so event payloads stay allocation-free and compare
/// by value; the implicit conversion lets tuple-style positions be passed straight in.
/// </remarks>
public readonly record struct TilePos(int Row, int Col)
{
    /// <summary>Converts a tuple position into a <see cref="TilePos"/>.</summary>
    public static implicit operator TilePos((int Row, int Col) pos) => new(pos.Row, pos.Col);
}

/// <summary>
/// The engine applied the swap: the tiles of <see cref="A"/> and <see cref="B"/>
/// exchanged cells. The UI plays the slide animation; a later
/// <see cref="SwapReverted"/> in the same log means no word survived.
/// </summary>
public sealed record SwapApplied(TilePos A, TilePos B) : IEngineEvent;

/// <summary>
/// The swap formed no word and was undone: the tiles are back at <see cref="A"/>
/// and <see cref="B"/> (their pre-move cells). The UI plays the reverse slide.
/// </summary>
public sealed record SwapReverted(TilePos A, TilePos B) : IEngineEvent;

/// <summary>
/// A cascade wave begins. <see cref="Index"/> 0 is the initial wave of the move;
/// 1+ are combo waves formed by tiles that fell or spawned in the previous wave.
/// </summary>
public sealed record WaveStarted(int Index) : IEngineEvent;

/// <summary>
/// Every tile of all words found in this wave left the board (overlapping words
/// union into one removal set — a tile belongs to at most one removal). The board
/// cells are already null when this event is emitted; the UI fades the tiles out.
/// </summary>
public sealed record TilesRemoved(IReadOnlyList<RemovedTile> Tiles) : IEngineEvent;

/// <summary>
/// One removed tile: which tile (stable id), which word cleared it (the first
/// found word containing the cell, when words overlapped) and where it sat.
/// </summary>
public sealed record RemovedTile(int TileId, string Word, TilePos Pos);

/// <summary>
/// Gravity settled: every fall of this wave (always downward, same column).
/// Emitted every wave even when no tile fell, so each wave has the same shape:
/// <see cref="WaveStarted"/>, <see cref="TilesRemoved"/>, <see cref="TilesFell"/>,
/// <see cref="TilesSpawned"/>. Tiles keep their ids, so the UI animates the same
/// visual from <see cref="FallMove.FromRow"/> to <see cref="FallMove.ToRow"/>.
/// </summary>
public sealed record TilesFell(IReadOnlyList<FallMove> Moves) : IEngineEvent;

/// <summary>One tile fall within a column: from row <see cref="FromRow"/> to row <see cref="ToRow"/>.</summary>
public sealed record FallMove(int TileId, int FromRow, int ToRow, int Col);

/// <summary>
/// New tiles took the empty top cells. <see cref="SpawnedTile.Row"/> is the final
/// row — the UI animates each tile dropping in from above the board. Fresh ids come
/// from <see cref="Board.NextTileId"/>, so they have never been used before.
/// </summary>
public sealed record TilesSpawned(IReadOnlyList<SpawnedTile> Tiles) : IEngineEvent;

/// <summary>One spawned tile with its fresh id, letter and final cell.</summary>
public sealed record SpawnedTile(int TileId, char Letter, int Row, int Col);

/// <summary>
/// Step 18's board aging: right after a wave's <see cref="TilesSpawned"/>, one tile
/// whose letter occurred more than twice on the board changed to a different letter
/// of the configured alphabet — same <see cref="TileMutated.TileId"/>, same
/// <see cref="TileMutated.Pos"/>, exactly like a shuffle's in-place re-lettering, so
/// the UI animates the change on the existing visual (letter flourish plus a soft
/// flash). The mutated cell is part of the next wave's anchors: an aging board can
/// assemble new words, feeding the (capped) cascade. Absent from a wave when no
/// letter occurred more than twice, or when the alphabet offers no different letter
/// (a single-letter alphabet never mutates) — the move itself never fails over it.
/// </summary>
public sealed record TileMutated(int TileId, char OldLetter, char NewLetter, TilePos Pos) : IEngineEvent;

/// <summary>
/// Word-trail mode (branch <c>word-trail</c>): the submitted trail spells a valid
/// dictionary word within the configured bend limit — the UI can celebrate (word
/// popup) before the removal wave that follows. The path is the trace the player
/// drew, in drawing order.
/// </summary>
public sealed record WordApplied(string Word, IReadOnlyList<TilePos> Path) : IEngineEvent;

/// <summary>
/// Word-trail mode: the submitted trail is not a valid word (or breaks a path rule).
/// The board is untouched; the UI shakes/fades the trail. <see cref="Letters"/> is the
/// traced letter sequence (upper-case, one per path cell) — it is usually not a word.
/// </summary>
public sealed record WordRejected(string Letters, IReadOnlyList<TilePos> Path) : IEngineEvent;

/// <summary>
/// Always the last event of a move (swap or shuffle): the move's summary. The UI
/// stops animating and updates its score display from <see cref="MoveResult.Score"/>
/// (the engine's cumulative score after the move).
/// </summary>
public sealed record MoveFinished(MoveResult Result) : IEngineEvent;

/// <summary>
/// A move's outcome. <see cref="ComboDepth"/> counts the combo waves beyond the
/// first (0 = single-wave move) and is capped at
/// <see cref="GameConfig.MaxComboWaves"/> — the engine stops starting waves there,
/// so even a board that would cascade forever ends with a normal MoveFinished.
/// <see cref="Score"/> is the engine's cumulative score after the move — unchanged
/// for a failed swap.
/// </summary>
public sealed record MoveResult(bool Success, int WordsFormed, int ComboDepth, int Score);
