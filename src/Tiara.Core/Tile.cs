namespace Tiara.Core;

/// <summary>
/// A board tile: stable <see cref="Id"/> plus current <see cref="Letter"/>.
/// Immutable — swaps and falls move tiles, they never mutate them, so the UI can
/// track one visual per id across animations. A letter changes only by replacing
/// the whole record (e.g. on shuffle), keeping the same id.
/// </summary>
public sealed record Tile(int Id, char Letter);
