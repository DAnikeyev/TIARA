using Tiara.Core;

namespace Tiara.Tests;

public class BoardGeneratorTests
{
    private readonly BoardGenerator _generator = new();

    [Fact]
    public void Generate_SameSeed_ProducesIdenticalBoards()
    {
        var cfg = GameConfig.Default;

        var first = _generator.Generate(cfg, new StandardRandom(1234));
        var second = _generator.Generate(cfg, new StandardRandom(1234));

        Assert.True(first.EqualsContent(second));
    }

    [Fact]
    public void Generate_DifferentSeeds_ProduceDifferentBoards()
    {
        // 20×20 = 400 draws per board; an accidental collision is essentially impossible.
        var cfg = GameConfig.Default with { BoardSize = 20 };

        var first = _generator.Generate(cfg, new StandardRandom(1));
        var second = _generator.Generate(cfg, new StandardRandom(2));

        Assert.False(first.EqualsContent(second));
    }

    [Fact]
    public void Generate_AllLettersComeFromConfiguredAlphabet()
    {
        var cfg = GameConfig.Default;
        var board = _generator.Generate(cfg, new StandardRandom(7));

        var alphabet = cfg.Letters.ToHashSet();
        Assert.Equal(cfg.BoardSize * cfg.BoardSize, board.Cells.Count());
        Assert.All(board.Cells, cell => Assert.Contains(cell.Tile.Letter, alphabet));
    }

    [Fact]
    public void Generate_WeightedAlphabet_ContainsBothLetters()
    {
        // "AAB": A is twice as likely as B; on a 20×20 board both occur.
        var cfg = GameConfig.Default with { BoardSize = 20, Letters = "AAB" };
        var board = _generator.Generate(cfg, new StandardRandom(42));

        var letters = board.Cells.Select(c => c.Tile.Letter).ToHashSet();

        Assert.Contains('A', letters);
        Assert.Contains('B', letters);
    }

    [Fact]
    public void Generate_AssignsSequentialIdsAndSetsNextTileId()
    {
        var cfg = GameConfig.Default;
        var board = _generator.Generate(cfg, new StandardRandom(9));

        var expectedIds = Enumerable.Range(0, cfg.BoardSize * cfg.BoardSize).ToHashSet();

        Assert.Equal(expectedIds, board.Cells.Select(c => c.Tile.Id).ToHashSet());
        Assert.Equal(cfg.BoardSize * cfg.BoardSize, board.NextTileId);
        Assert.All(board.Cells, c => Assert.Equal(c.Row * board.Size + c.Col, c.Tile.Id));
    }

    [Fact]
    public void Generate_InvalidConfig_ThrowsConfigException()
    {
        var cfg = GameConfig.Default with { BoardSize = 99 };

        Assert.Throws<ConfigException>(() => _generator.Generate(cfg, new StandardRandom(1)));
    }

    [Fact]
    public void Shuffle_PreservesLetterMultisetAndTileIds()
    {
        var board = _generator.Generate(GameConfig.Default, new StandardRandom(5));
        var lettersBefore = board.Cells.Select(c => c.Tile.Letter).OrderBy(l => l).ToList();

        _generator.Shuffle(board, new StandardRandom(5));

        // Ids stay at their cells; the letters are a permutation of the originals.
        Assert.All(board.Cells, c => Assert.Equal(c.Row * board.Size + c.Col, c.Tile.Id));
        Assert.Equal(lettersBefore, board.Cells.Select(c => c.Tile.Letter).OrderBy(l => l).ToList());
    }

    [Fact]
    public void Shuffle_IsDeterministicGivenSeed()
    {
        var cfg = GameConfig.Default;
        var first = _generator.Generate(cfg, new StandardRandom(5));
        var second = _generator.Generate(cfg, new StandardRandom(5));

        _generator.Shuffle(first, new StandardRandom(77));
        _generator.Shuffle(second, new StandardRandom(77));

        Assert.True(first.EqualsContent(second));
    }

    [Fact]
    public void Shuffle_LeavesEmptyCellsEmpty()
    {
        var board = new Board(3);
        board[0, 0] = new Tile(0, 'A');
        board[1, 1] = new Tile(1, 'B');
        board[2, 2] = new Tile(2, 'C');

        _generator.Shuffle(board, new StandardRandom(3));

        Assert.Equal(3, board.Cells.Count());
        Assert.Null(board[0, 1]);
        Assert.Null(board[1, 0]);
        // Each cell keeps its original tile id; only letters may move around.
        Assert.Equal(0, board[0, 0]!.Id);
        Assert.Equal(1, board[1, 1]!.Id);
        Assert.Equal(2, board[2, 2]!.Id);
        Assert.Equal(new[] { 'A', 'B', 'C' }, board.Cells.Select(c => c.Tile.Letter).OrderBy(l => l));
    }
}
